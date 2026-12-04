/// The administrator page's dataset and group work (opening a dataset with
/// its template catalog, creating, opening, importing into and moving groups
/// on), as async work the wire starts. Every group resolves its template
/// through the dataset's catalog (WI-0073).
module Echelon.Signal.Application.AdminGroupWork

open System
open Echelon.Signal.Engine
open Echelon.Signal.Admin
open Echelon.Signal.Application.AdminWork

let private engine msg = ToEngine msg

/// Records the releases the groups are owed (WI-0146), one after another on
/// this thread (see `loadGroups`); a failure leaves its group as read and says
/// why, once the dataset is shown.
let private catchUpReleases (actor: Store.Actor) (now: DateTimeOffset) (groups: (GroupStore.OpenedGroup * int) list) =
    let rec each acc failures remaining =
        async {
            match remaining with
            | [] -> return List.rev acc, List.rev failures
            | (group, unreconciled) :: rest ->
                match! Releases.catchUp actor now group with
                | Ok caught -> return! each ((caught, unreconciled) :: acc) failures rest
                | Error failure -> return! each ((group, unreconciled) :: acc) (engine (releaseStopped failure) :: failures) rest
        }

    each [] [] groups

/// Opens a dataset, its template catalog and its groups.
let openDataset (env: Env) (previous: TemplateCatalog.Loaded) (backend: Store.Backend) (config: Deployment.DeploymentConfig) (actor: Store.Actor) (pinned: string option) (datasetId: string) (now: DateTimeOffset) =
    async {
        match! Store.openDataset backend config actor pinned env.ApplicationVersion datasetId now with
        | Error failure -> return [ engine (openFailure failure) ]
        | Ok opened ->
            let! loaded = TemplateCatalog.load env.Catalog now opened
            // A catalog that cannot be read keeps the copies verified at the
            // last good read, and says why (ADM-055).
            let catalog =
                match loaded with
                | Ok catalog -> catalog
                | Error failure -> TemplateCatalog.unreadable env.Catalog previous failure
            let catalogFailure = match loaded with Error failure -> [ engine (groupFailure failure) ] | Ok _ -> []

            let! snapshots = ReportWork.load now opened

            match! loadGroups env (TemplateCatalog.resolver catalog) opened with
            | Ok groups ->
                // A refresh also records a release an earlier import could not (WI-0146).
                let! groups, releaseFailures = catchUpReleases actor now groups
                return DatasetReady(opened, groups, catalog) :: catalogFailure @ snapshots @ releaseFailures
            | Error failure -> return [ DatasetReady(opened, [], catalog); engine (groupFailure failure) ] @ catalogFailure @ snapshots
    }

/// Creates a group from a template the catalog offers.
let create (env: Env) (catalog: TemplateCatalog.Loaded) (actor: Store.Actor) (opened: Store.Opened) (templateHash: string) mode expected minimum (now: DateTimeOffset) =
    async {
        match catalog.Offered |> List.tryFind (fun e -> e.Hash = templateHash), UrlState.OpaqueId.ofBytes (env.RandomBytes UrlState.IdLength) with
        | Some entry, Some group ->
            let config: GroupRecord.GroupConfig =
                { Group = group
                  Mode = mode
                  ExpectedCount = expected
                  SurveyIdentifier = entry.SurveyIdentifier
                  TemplateVersion = entry.Version
                  TemplateHash = entry.Hash
                  MinimumReportableCount = minimum
                  Retention = GroupRecord.NoneAfterImport
                  Revision = 1 }

            match! GroupStore.create actor config now opened with
            | Error failure -> return [ engine (groupFailure failure) ]
            | Ok() ->
                match! GroupStore.openGroup (TemplateCatalog.resolver catalog) group now opened with
                | Ok created -> return [ GroupReady(created, None, 0) ]
                // Created, then not read back: one notice keeps both facts, and
                // it confirms the creation (SIG-VIS-PENDING-001, -002).
                | Error failure ->
                    // Offline stays offline: the notice says the group exists, and
                    // the console is still marked as not reaching the store (WI-0116).
                    let why, offline =
                        match groupFailure failure with
                        | AdminApp.Failed problem -> problem.Message, None
                        | AdminApp.WentOffline reason -> reason, Some reason
                        | _ -> "it could not be read", None

                    return
                        [ engine (
                              AdminApp.GroupCreatedUnread(
                                  notice "SIGNAL.GROUP.CREATED_NOT_READ" $"The group {GroupRecord.groupKey group} was created, but it could not be read back: {why} Refresh to open it." false,
                                  offline
                              )
                          ) ]
        | _ -> return [ engine (AdminApp.Failed(notice "SIGNAL.ADMIN.TEMPLATE_UNAVAILABLE" "Choose a template from the catalog." false)) ]
    }

/// Rereads a group.
let reopen (catalog: TemplateCatalog.Loaded) (actor: Store.Actor) (group: GroupStore.OpenedGroup) (now: DateTimeOffset) =
    async {
        match! GroupStore.openGroup (TemplateCatalog.resolver catalog) group.Config.Group now group.Dataset with
        | Ok fresh ->
            // Rereading also records a release an earlier import could not (WI-0146).
            let! caught = Releases.catchUp actor now fresh
            let current, failures =
                match caught with
                | Ok recorded -> recorded, []
                | Error failure -> fresh, [ engine (releaseStopped failure) ]

            let! unreconciled = GroupAdmin.unreconciledCount now current
            return GroupReady(current, None, unreconciled) :: failures
        | Error failure -> return [ engine (groupFailure failure) ]
    }

/// Imports artifacts, records a release if the new state may be shown
/// (ARX-009), and rereads the group so the page shows what is stored.
let import (catalog: TemplateCatalog.Loaded) (actor: Store.Actor) (group: GroupStore.OpenedGroup) origin texts (now: DateTimeOffset) =
    let resolve = TemplateCatalog.resolver catalog

    async {
        match! GroupStore.importBatch actor resolve origin texts now group with
        | Error failure -> return [ engine (groupFailure failure) ]
        | Ok imported ->
            let unreconciled = if imported.Summary.Status = Intake.NeedsReconciliation then 1 else 0
            let stopped = imported.StoppedBecause |> Option.map (importStopped >> engine) |> Option.toList
            let! released = Releases.record actor now imported.Group
            let! fresh = GroupStore.openGroup resolve group.Config.Group now group.Dataset
            // The release record follows a saved import: its own failure says so
            // (releaseStopped), and a failed reread is a read (groupFailure).
            let failures =
                [ released |> Result.mapError releaseStopped |> Result.map ignore
                  fresh |> Result.mapError groupFailure |> Result.map ignore ]
                |> List.choose (function Error message -> Some(engine message) | Ok() -> None)
            let current = fresh |> Result.defaultValue imported.Group
            // The import's own outcome is said last, so it is the notice shown.
            return GroupReady(current, Some imported, unreconciled) :: failures @ stopped
    }

/// Moves a group through its lifecycle, telling other tabs storage changed.
let transition (env: Env) (actor: Store.Actor) (group: GroupStore.OpenedGroup) (name: string) (now: DateTimeOffset) =
    async {
        match! GroupAdmin.transition actor name now group with
        | Ok next ->
            let! _ = env.Bridge.Call(Bridge.Announce(Credential.announcement group.Dataset.DatasetId Credential.StorageChangedElsewhere))
            let! unreconciled = GroupAdmin.unreconciledCount now next
            return [ GroupReady(next, None, unreconciled) ]
        | Error failure -> return [ engine (groupFailure failure) ]
    }

/// Issues respondent links for an open group (VER-003): fresh random
/// instance ids, the group's template and terms, made absolute against the
/// console's own address. Nothing is stored.
let invite (env: Env) (group: GroupStore.OpenedGroup) (count: int) (terms: GenericEnvelope.Terms) (consoleUrl: string) (now: DateTimeOffset) =
    async {
        let key = GroupRecord.groupKey group.Config.Group

        if not (GroupLifecycle.acceptsContributions group.Lifecycle.Status) then
            return [ engine (AdminApp.Failed(notice "SIGNAL.INVITE.GROUP_CLOSED" "This group no longer accepts responses, so it cannot invite anyone." false)) ]
        else
            let instances = List.init count (fun _ -> (UrlState.OpaqueId.ofBytes (env.RandomBytes UrlState.IdLength)).Value)

            match Invitations.links group.Definition terms (DateOnly.FromDateTime now.UtcDateTime) instances with
            | Error problem -> return [ engine (AdminApp.Failed(notice "SIGNAL.INVITE.INVALID" problem false)) ]
            | Ok links ->
                let absolute (link: string) = Uri(Uri(consoleUrl), link).AbsoluteUri
                return [ engine (AdminApp.InvitationsIssued(key, links |> List.map absolute)) ]
    }
