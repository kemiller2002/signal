/// The administrator page's view: what `web/admin/index.html` binds, as
/// Limen's flat named values. Every flag that enables an action comes from
/// `AdminApp.capabilities`; the page decides nothing (ADM-035). No personal
/// data is shown: administrators appear by account number, groups and
/// contributions by opaque ids and hashes (ADM-001).
///
/// Pure.
module Echelon.Signal.Admin.AdminView

open System
open System.Globalization
open Echelon.Signal.Engine.View
open Echelon.Signal.Engine.Import
open Echelon.Signal.Admin.Access
open Echelon.Signal.Admin.AdminApp
open Echelon.Signal.Admin.Routes

let private text (value: string) = Value(Text value)
let private flag (value: bool) = Value(Flag value)
let private number (value: int) = Value(Number(float value))

let private screen (model: Model) =
    match model.ConfigurationProblem, model.Deployment, model.Principal, model.Dataset with
    | _ when AdminRouteView.isPublic model -> "public"
    | Some _, _, _, _ -> "misconfigured"
    | None, None, _, _ -> "loading"
    | None, Some config, _, _ when config.Profiles.IsEmpty -> "unconfigured"
    | None, Some _, None, _ -> "signIn"
    | None, Some _, Some _, None -> "datasets"
    | None, Some _, Some _, Some _ -> "dataset"

let private credentialText (state: Credential.CredentialState) =
    match state with
    | Credential.CredentialValidReadWrite -> "Signed in; changes can be saved."
    | Credential.CredentialValidReadOnly reason -> $"Signed in, read-only: {reason}."
    | Credential.CredentialUnverifiable reason -> $"Your access cannot be confirmed now: {reason}."
    | Credential.CredentialMissing -> "Not signed in."
    | Credential.CredentialExpired -> "Your sign-in expired. Sign in again."
    | Credential.CredentialRejected -> "GitHub refused your sign-in. Sign in again."
    | Credential.PermissionInsufficient reason -> $"Your account cannot use this data: {reason}."
    | Credential.ProviderIdentityMismatch _ -> "The configured repository is now a different repository; an administrator must confirm it."

let private score =
    function
    | Analysis.Value v -> v.ToString("0.0", CultureInfo.InvariantCulture)
    | Analysis.Unavailable why -> Visualization.unavailableText why

let private groupItem (model: Model) (group: GroupSummary) =
    [ "key", Text group.Key
      "survey", Text $"{group.SurveyIdentifier} {group.TemplateVersion}"
      "mode", Text(if group.Mode = IdentifiedGroup then "Identified" else "Anonymous")
      "progress", Text $"{group.Accepted} of {group.Expected}"
      "phase", Text(AdminState.phaseName group.Phase)
      // The phase's chip tone (SIG-VIS-PENDING-001), from the phase itself.
      "phaseTone", Text(StateTones.toneId (StateTones.ofPhase group.Phase))
      "phaseLabel", Text(StateTones.phaseLabel group.Phase)
      "status", Text(GroupLifecycle.statusName group.Status)
      "href", Text(href (Group group.Key))
      "resultsHref", Text(href (Results(group.Key, defaultResults)))
      "selected", Flag(groupKey model = Some group.Key) ]

/// A status as the filter writes it: "ClosedIncomplete" is "closed-incomplete".
let statusValue (status: GroupLifecycle.Status) =
    GroupLifecycle.statusName status
    |> Seq.mapi (fun i c -> if i > 0 && Char.IsUpper c then $"-{Char.ToLowerInvariant c}" else string (Char.ToLowerInvariant c))
    |> String.concat ""

/// Whether a group passes the list's typed filters (SIG-LINK-008).
let private matches (filter: GroupFilter) (group: GroupSummary) =
    (filter.Status.IsEmpty || List.contains (statusValue group.Status) filter.Status)
    && (filter.Mode.IsEmpty || List.contains (if group.Mode = IdentifiedGroup then "identified" else "anonymous") filter.Mode)
    && (filter.Survey |> Option.forall ((=) group.SurveyIdentifier))

/// The dataset's unresolved work, one item per obligation per group: two
/// groups with the same obligation are two items, each naming its group
/// (never merged, which would undercount).
let obligationsOf (groups: (string * int * int) list) =
    groups
    |> List.collect (fun (key, unreconciled, problems) ->
        [ if unreconciled > 0 then key, AdminState.ReconcileUnknownWrite unreconciled
          if problems > 0 then key, AdminState.RepairCorruptRecords problems ])

let private obligations (dataset: DatasetSummary) =
    dataset.Groups |> List.map (fun g -> g.Key, g.UnreconciledBatches, g.Problems.Length) |> obligationsOf

/// How an interrupted import is resumed. Batches are identified by the exact
/// set of links they carry, so only the same links, imported again, resume
/// one; the engine skips what it already decided and counts nothing twice.
/// Finalizing does not reliably wait for it: a chunk whose outcome is unknown
/// is never stored, so an import of 25 links or fewer leaves either its whole
/// batch or nothing in the store, and `unfinishedBatches` finds nothing
/// (signal#136 re-review).
let resumeImport =
    "Import exactly the same completed-survey links again to resume: Signal finishes what was interrupted, skips what it already decided and never counts a link twice. Resume before finalizing the group: finalizing does not wait for it."

/// The same, for a closed group: it refuses imports until it is reopened.
let resumeImportClosed =
    "Reopen the group, then import exactly the same completed-survey links again to resume: a closed group refuses imports. Signal finishes what was interrupted, skips what it already decided and never counts a link twice."

/// The same, for a finalized, sealed or superseded group: it refuses imports,
/// so nothing can resume what was interrupted.
let resumeImportRefused =
    "This group no longer accepts imports, so what was interrupted cannot be resumed here. Links that were not counted stay uncounted; the results stand on what was stored."

/// Which of the three applies to a group in this state (none open: the first).
let resumeImportFor (status: GroupLifecycle.Status option) =
    match status with
    | None
    | Some GroupLifecycle.Collecting -> resumeImport
    | Some GroupLifecycle.ClosedIncomplete -> resumeImportClosed
    | Some _ -> resumeImportRefused

/// Says truthfully how far the overview's unresolved work reaches: record
/// problems and the batches the store holds that did not finish are read
/// whenever a dataset is opened or refreshed (WI-0126); an import whose
/// outcome stayed unknown was never stored, so it is counted only by the page
/// that made it, until that page is refreshed or reopened.
let noUnresolvedWork =
    "No unresolved work found. Imports that stopped part-way are read from what was stored. An import whose outcome Signal could not confirm, and that was never stored, is listed only until the page is refreshed or reopened."

/// Why newer responses are not in what the page shows (ARX-009). Waiting for
/// more responses is not the only reason: when the record that releases them
/// was not saved, they are due and waiting only for it (WI-0146), and saying
/// "until at least N have arrived" would be false.
let withheldNotice (group: GroupSummary) =
    let shown = group.Accepted - group.Withheld

    if group.ReleaseDue then
        $"Results show {shown} responses. {group.Withheld} newer response(s) can be shown, but the record of which results may be shown has not been saved. It is saved when someone who can import refreshes this dataset."
    else
        $"Results show {shown} responses. {group.Withheld} newer response(s) are held back until at least {group.MinimumReportable} have arrived since the last update, so no single response can be worked out by comparison."

/// Where the person goes to resolve an obligation, and what resolves it: a
/// path through the console, never an action the console does not have.
let obligationPath (group: string) (obligation: AdminState.Obligation) =
    match obligation with
    | AdminState.ReconcileUnknownWrite _ ->
        href (Imports(group, [])),
        "Open the group's imported surveys",
        resumeImport
    | AdminState.RebuildDerivedProjection ->
        href Storage, "Open Storage", "Resolved by rebuilding the contribution index in Storage."
    | AdminState.RepairCorruptRecords _ ->
        href Storage,
        "Open Storage",
        "Resolved when the records are repaired in the store; until then they are never counted and the group cannot be finalized. Storage shows the store's verification."
    | _ -> href Overview, "Open the overview", "Resolved outside the group's pages."

/// An obligation as the overview shows it for a group in a given state
/// (WI-0137): its sentence, where it is resolved, and what resolves it. Only
/// a collecting group accepts imports, so for any other the unfinished import
/// is not said to resume by importing again: a closed group says to reopen it
/// first, and a finalized, sealed or superseded one says it cannot be resumed.
let obligationIn (status: GroupLifecycle.Status) (group: string) (obligation: AdminState.Obligation) =
    let link, label, resolution = obligationPath group obligation
    let text = AdminState.describeObligation obligation

    match obligation, status with
    | AdminState.ReconcileUnknownWrite batches, GroupLifecycle.ClosedIncomplete ->
        $"{batches} import(s) did not finish or could not be confirmed: reopen the group, then import the same links again.", link, label, resumeImportClosed
    | AdminState.ReconcileUnknownWrite batches, status when not (GroupLifecycle.acceptsContributions status) ->
        $"{batches} import(s) did not finish or could not be confirmed, and this group no longer accepts imports, so they cannot be resumed.", link, label, resumeImportRefused
    | _ -> text, link, label, resolution

let private glyph =
    function
    | "circle" -> "●"
    | "square" -> "■"
    | "triangle" -> "▲"
    | "diamond" -> "◆"
    | "star" -> "★"
    | "plus" -> "✚"
    | _ -> "○"

/// A chart's marks; `keyOf` gives the key each mark's category is reached by
/// (a section's id for its name).
let private marks (keyOf: string -> string) (chosen: string option) (compiled: Visualization.Compiled) =
    compiled.Marks
    |> List.map (fun m ->
        [ "key", Text(keyOf m.Category)
          // The one the person drilled into, for the section picker.
          "selected", Flag(chosen = Some(keyOf m.Category))
          "category", Text m.Category
          "value", Text m.Text
          "position", Number(defaultArg m.Position 0.0)
          "unavailable", Flag(not m.Available)
          "pattern", Text m.Pattern
          "symbol", Text(glyph m.Symbol)
          "colour", Text m.Colour ])

let private warningText =
    function
    | Visualization.TruncatedAxis -> "The axis does not start at zero."
    | Visualization.TooManyCategories n -> $"{n} categories: a table may read better."
    | Visualization.MissingValues n -> $"{n} value(s) cannot be shown and are marked, not drawn as zero."
    | Visualization.TotalWithheldForSuppression -> "The total is withheld so suppressed values cannot be inferred."

/// The open group's charts (ADM-015..017, ADM-019): section means, and the
/// distribution of a section the person drilled into.
let private charts (model: Model) (group: GroupSummary option) =
    let e =
        match model.Place.View with
        | Ok(Results(_, view)) -> view
        | _ -> defaultResults

    // Each section by its name from the template (its id is how the page
    // reaches it); a name two sections share is told apart by its id.
    let names =
        group
        |> Option.map (fun g ->
            let titled = g.Sections |> List.map (fun (id, _) -> id, AdminTypes.sectionTitle g id)
            let shared title = (titled |> List.filter (snd >> (=) title)).Length > 1
            titled |> List.map (fun (id, title) -> id, (if shared title then $"{title} ({id})" else title)))
        |> Option.defaultValue []

    let nameOf id = names |> List.tryFind (fst >> (=) id) |> Option.map snd |> Option.defaultValue id
    let idOf name = names |> List.tryFind (snd >> (=) name) |> Option.map fst |> Option.defaultValue name

    let sectionChart =
        group
        |> Option.map (fun g ->
            let spec =
                { Visualization.defaultSpec Visualization.Bar "Section means" with
                    Sort = if (e.Sort = ByValue) then Visualization.ByValueDescending else Visualization.ByOrder }

            let data =
                g.Sections
                |> List.mapi (fun i (id, score) ->
                    ({ Category = nameOf id
                       // The engine's reason when there is no score (signal#142 review).
                       Value = score
                       Order = i }: Visualization.Datum))

            Visualization.compile spec data)

    let distribution =
        match group, e.Section with
        | Some g, Some section ->
            match g.Distributions.TryFind section with
            | Some(Ok bins) ->
                let total = bins |> List.sumBy (fun (_, _, n) -> n)

                let spec =
                    { Visualization.defaultSpec Visualization.Histogram $"Distribution of {nameOf section}" with
                        Dimension = Visualization.Binned
                        Sort = Visualization.ByOrder
                        Unit = if (e.Display = Percentages) then Visualization.Percent0To1 else Visualization.Count
                        Scale = { Minimum = 0.0; Maximum = (if (e.Display = Percentages) then 1.0 else float (max 1 total)) } }

                let data =
                    bins
                    |> List.mapi (fun i (lower, upper, n) ->
                        ({ Category = $"{lower:F0}-{upper:F0}"
                           Value = Analysis.Value(if (e.Display = Percentages) then (if total = 0 then 0.0 else float n / float total) else float n)
                           Order = i }: Visualization.Datum))

                Some(Visualization.compile spec data)
            | Some(Error reason) -> Some(Error [ Visualization.IllegalShape("Histogram", $"%A{reason}") ])
            | None -> None
        | _ -> None

    let items (keyOf: string -> string) (compiled: Result<Visualization.Compiled, Visualization.Refusal list> option) =
        match compiled with
        | Some(Ok c) -> Items(marks keyOf e.Section c), Value(Text c.Description), Value(Text(c.Warnings |> List.map warningText |> String.concat " "))
        | Some(Error refusals) -> Items [], Value(Text $"This chart cannot be drawn: %A{refusals.Head}"), Value(Text "")
        | None -> Items [], Value(Text ""), Value(Text "")

    let sectionItems, sectionDescription, sectionWarnings = items idOf sectionChart
    let distributionItems, distributionDescription, _ = items id distribution

    [ "chart", sectionItems
      "chartDescription", sectionDescription
      "chartWarnings", sectionWarnings
      "hasDistribution", Value(Flag distribution.IsSome)
      "distribution", distributionItems
      "distributionDescription", distributionDescription
      "exploreByValue", Value(Flag (e.Sort = ByValue))
      "explorePercent", Value(Flag (e.Display = Percentages))
      "exploreSection", Value(Text(e.Section |> Option.defaultValue ""))
      // The section drilled into, by name, for the distribution's heading.
      "exploreSectionName", Value(Text(e.Section |> Option.map nameOf |> Option.defaultValue "")) ]

/// The last batch's items by the view ADM-008 names.
let private importViews: (string * (string -> bool)) list =
    [ "importPending", (fun code -> code = "pending")
      "importAccepted", (fun code -> code = "accepted")
      "importDuplicate", (fun code -> code = "duplicate" || code = "rejected:duplicate-instance")
      "importRejected", (fun code -> code.StartsWith "rejected:" && code <> "rejected:duplicate-instance")
      "importReconciliation", (fun code -> code = "reconciliation-required")
      "importBlockedTemplate", (fun code -> code = "blocked:missing-template")
      "importBlockedEncoding", (fun code -> code.StartsWith "blocked:unsupported-encoding") ]

/// The page's view.
let project (model: Model) : View =
    let can = capabilities model
    let enabled capability = flag (can.Contains capability)
    let dataset = model.Dataset

    let selected =
        match groupKey model, dataset with
        | Some key, Some d -> d.Groups |> List.tryFind (fun g -> g.Key = key)
        | _ -> None

    let offline, staleSince =
        match model.Connectivity with
        | Credential.Degraded(_, last) -> true, last |> Option.map (fun at -> at.ToString("yyyy-MM-dd HH:mm 'UTC'", CultureInfo.InvariantCulture)) |> Option.defaultValue "never"
        | Credential.Online -> false, ""

    let current = screen model
    let activity = model.Activity
    let control = ActivityView.control activity

    [ "screen", text current
      "screenLoading", flag (current = "loading")
      "screenMisconfigured", flag (current = "misconfigured")
      "screenUnconfigured", flag (current = "unconfigured")
      "screenSignIn", flag (current = "signIn")
      "screenDatasets", flag (current = "datasets")
      "screenDataset", flag (current = "dataset")
      "screenPublic", flag (current = "public")
      "configurationProblem", text (defaultArg model.ConfigurationProblem "")
      "signInBusy", flag (model.SignIn = Credential.SigningIn)
      // The sign-in button while the provider's round trip or the exchange runs.
      "signInAriaBusy", text (if model.SignIn = Credential.SigningIn then "true" else "false")
      "signInLabel", text (if model.SignIn = Credential.SigningIn then "Signing in" else "Sign in")
      "retentionPage", flag (model.Retention = Credential.ThisPage)
      "retentionTab", flag (model.Retention = Credential.ThisTab)
      "retentionDisclosure", text (Credential.disclosure model.Retention)
      "principal", text (model.Principal |> Option.map (fun p -> p.PrincipalId) |> Option.defaultValue "")
      yield! ActivityView.project model
      yield! control "refresh" Operations.Operation.Refresh "Refresh"
      // Status bar: credential, connectivity and staleness (ADM-033, ADM-056, ADM-070).
      "credential", text (dataset |> Option.map (fun d -> credentialText d.Credential) |> Option.defaultValue "")
      "credentialState", text (dataset |> Option.map (fun d -> Credential.stateCode d.Credential) |> Option.defaultValue "")
      "readOnly", flag (not (can.Contains AdminState.CanWriteStore) && dataset.IsSome)
      "readOnlyReasons", text (dataset |> Option.map (fun d -> String.concat " " d.ReadOnlyReasons) |> Option.defaultValue "")
      "offline", flag offline
      "lastVerified", text staleSince
      "verification", text (dataset |> Option.map _.Verification |> Option.defaultValue "")
      // Notices: a sentence, with the stable code as technical detail (ADM-031).
      "hasNotice", flag model.Notice.IsSome
      "notice", text (model.Notice |> Option.map _.Message |> Option.defaultValue "")
      "noticeCode", text (model.Notice |> Option.map _.Code |> Option.defaultValue "")
      "noticeInfrastructure", flag (model.Notice |> Option.exists _.Infrastructure)
      "datasets",
      Items(
          model.Deployment
          |> Option.map (fun c ->
              c.Datasets
              |> List.map (fun d -> [ "id", Text d.Id; "label", Text d.Label ] @ ActivityView.fieldsWith activity "open" (Operations.Operation.OpenDataset d.Id) d.Label $"Opening {d.Label}"))
          |> Option.defaultValue []
      )
      "datasetLabel", text (dataset |> Option.map _.Label |> Option.defaultValue "")
      // Overview: obligations first (ADM-031).
      "obligations",
      Items(
          dataset
          |> Option.map (
              obligations
              >> List.map (fun (group, o) ->
                  let status = dataset |> Option.bind (fun d -> d.Groups |> List.tryFind (fun g -> g.Key = group)) |> Option.map _.Status |> Option.defaultValue GroupLifecycle.Collecting
                  let text, link, label, resolution = obligationIn status group o
                  [ "key", Text $"{AdminState.obligationCode o}:{group}"
                    "code", Text(AdminState.obligationCode o)
                    "text", Text text
                    "group", Text group
                    "href", Text link
                    "linkLabel", Text label
                    "resolution", Text resolution ])
          )
          |> Option.defaultValue []
      )
      "resumeImport", text (resumeImportFor (selected |> Option.map _.Status))
      "noUnresolvedWork", text noUnresolvedWork
      // Whether the dataset, once read, has unresolved work: the overview's
      // attention cue, and its plain "nothing unresolved" line, come from the
      // same list, never from a guess (SIG-ECHELON-APP-002).
      "hasObligations", flag (dataset |> Option.map (obligations >> List.isEmpty >> not) |> Option.defaultValue false)
      "noObligations", flag (dataset |> Option.map (obligations >> List.isEmpty) |> Option.defaultValue false)
      "groupsWaiting", number (dataset |> Option.map (fun d -> d.Groups |> List.filter (fun g -> g.Phase = AdminState.GroupReady || g.Phase = AdminState.GroupPartial) |> List.length) |> Option.defaultValue 0)
      "groupsComplete", number (dataset |> Option.map (fun d -> d.Groups |> List.filter (fun g -> g.Phase = AdminState.GroupComplete) |> List.length) |> Option.defaultValue 0)
      // Groups (ADM-007, ADM-032).
      "groups",
      Items(
          let filter = match model.Place.View with Ok(Groups f) -> f | _ -> noFilter
          dataset |> Option.map (fun d -> d.Groups |> List.filter (matches filter) |> List.map (groupItem model)) |> Option.defaultValue []
      )
      "canCreateGroup", enabled AdminState.CanCreateGroup
      "catalog", Items(model.Catalog |> List.map (fun e -> [ "hash", Text e.Hash; "label", Text $"{e.Title} ({e.SurveyIdentifier} {e.Version})"; "selected", Flag(e.Hash = model.NewGroup.Template) ]))
      "newGroupIdentified", flag (model.NewGroup.Mode = IdentifiedGroup)
      "newGroupExpected", text (string model.NewGroup.Expected)
      "newGroupMinimum", text (string model.NewGroup.Minimum)
      yield! control "createGroup" Operations.Operation.CreateGroup "Create group"
      // The open group (ADM-007, ADM-008, ADM-066).
      "hasGroup", flag selected.IsSome
      "groupKey", text (selected |> Option.map _.Key |> Option.defaultValue "")
      "groupPhase", text (selected |> Option.map (_.Phase >> AdminState.phaseName) |> Option.defaultValue "")
      "groupPhaseLabel", text (selected |> Option.map (_.Phase >> StateTones.phaseLabel) |> Option.defaultValue "")
      "groupPhaseTone", text (selected |> Option.map (_.Phase >> StateTones.ofPhase >> StateTones.toneId) |> Option.defaultValue "")
      "groupProgress", text (selected |> Option.map (fun g -> $"{g.Accepted} of {g.Expected} accepted") |> Option.defaultValue "")
      // ARX-009: newer responses are shown only once they cannot be singled out by difference.
      "hasWithheld", flag (selected |> Option.exists (fun g -> g.Withheld > 0))
      "withheldNotice", text (selected |> Option.map withheldNotice |> Option.defaultValue "")
      "sections", Items(selected |> Option.map (fun g -> g.Sections |> List.map (fun (id, s) -> [ "id", Text id; "score", Text(score s) ])) |> Option.defaultValue [])
      "reportFragment", text (selected |> Option.map _.ReportFragment |> Option.defaultValue "")
      // Analysis (ADM-012, ADM-013) and lineage (ADM-020): calculated, never canonical.
      "analysis",
      Items(
          selected
          |> Option.map (fun g -> g.Analysis |> List.map (fun (section, measure, value) -> [ "key", Text $"{section}/{measure}"; "section", Text section; "measure", Text measure; "value", Text value ]))
          |> Option.defaultValue []
      )
      "lineage", text (selected |> Option.map _.Lineage |> Option.defaultValue "")
      "lateSubmissions",
      text (
          match selected |> Option.bind _.LateSubmissions with
          | Some 0
          | None -> ""
          | Some 1 -> "1 response was submitted after an enforced timer ran out; it is counted, and flagged here."
          | Some n -> $"{n} responses were submitted after an enforced timer ran out; they are counted, and flagged here."
      )
      "hasLateSubmissions", flag (selected |> Option.bind _.LateSubmissions |> Option.exists (fun n -> n > 0))
      yield! charts model selected
      // Invitations (VER-003): links issued for the group in view; nothing is stored.
      "canInvite", enabled AdminState.CanCreateGroup
      "inviteCount", text model.Invite.Count
      "inviteLocale", text model.Invite.Locale
      "inviteExpires", text model.Invite.Expires
      yield! control "invite" Operations.Operation.IssueInvitations "Create links"
      yield!
          (let issued = model.Issued |> Option.filter (fun i -> Some i.Group = (selected |> Option.map _.Key))

           [ "hasInvitations", flag issued.IsSome
             "invitationSummary",
             text (issued |> Option.map (fun i -> $"{i.Links.Length} link(s) issued. Signal keeps no copy: save them now.") |> Option.defaultValue "")
             "invitationLinks",
             Items(issued |> Option.map (fun i -> i.Links |> List.mapi (fun n link -> [ "key", Text(string (n + 1)); "link", Text link ])) |> Option.defaultValue []) ])
      "canImport", enabled AdminState.CanImportBatch
      "importText", text model.ImportText
      "importFile", flag (model.ImportOrigin = ResultRecord.ImportedTextFile)
      yield! control "import" Operations.Operation.ImportArtifacts "Import"
      "batchStatus", text (selected |> Option.bind _.LastBatch |> Option.map (_.Status >> Intake.statusName) |> Option.defaultValue "")
      "batchCounts",
      text (
          selected
          |> Option.bind _.LastBatch
          |> Option.map (fun b -> $"{b.AcceptedCount} accepted, {b.DuplicateCount} duplicate, {b.RejectedCount} rejected, {b.BlockedCount} blocked, {b.ReconciliationRequiredCount} to reconcile, {b.RemainingCount} remaining")
          |> Option.defaultValue ""
      )
      "importItems", Items(selected |> Option.map (fun g -> g.Items |> List.map (fun (hash, code) -> [ "artifact", Text(hash.Substring(0, min 19 hash.Length)); "outcome", Text code ])) |> Option.defaultValue [])
      // ADM-008's separate views of the last batch, by outcome.
      for view, belongs in importViews do
          view, Items(selected |> Option.map (fun g -> g.Items |> List.filter (snd >> belongs) |> List.map (fun (hash, code) -> [ "artifact", Text(hash.Substring(0, min 19 hash.Length)); "outcome", Text code ])) |> Option.defaultValue [])
      "canClose", enabled AdminState.CanCloseGroup
      "canReopen", enabled AdminState.CanReopenGroup
      "canFinalize", enabled AdminState.CanFinalizeGroup
      "canSeal", enabled AdminState.CanSealGroup
      yield! control "close" (Operations.Operation.TransitionGroup "close") "Close incomplete"
      yield! control "reopen" (Operations.Operation.TransitionGroup "reopen") "Reopen"
      yield! control "finalize" (Operations.Operation.TransitionGroup "finalize") "Finalize"
      yield! control "seal" (Operations.Operation.TransitionGroup "seal") "Seal"
      // Administrators (ADM-052): by account number, with what each holds.
      "administrators",
      Items(
          dataset
          |> Option.map (fun d ->
              d.Roster.Members
              |> Map.toList
              |> List.map (fun (id, m) ->
                  [ "id", Text id
                    "capabilities", Text(allCapabilities |> List.filter m.Capabilities.Contains |> List.map capabilityName |> String.concat ", ") ]
                  // A row's button binds within the row (GH-113).
                  @ ActivityView.fields activity "remove" (Operations.Operation.RemoveAdministrator id) "Remove…"))
          |> Option.defaultValue []
      )
      "canManageAdministrators", enabled AdminState.CanManageAdministrators
      // Removal waits for the person to confirm (WI-0124): the account, and
      // what it costs them, named in the confirmation.
      "confirmingRemoveAdministrator",
      flag (
          can.Contains AdminState.CanManageAdministrators
          && model.RemoveConfirm.IsSome
          && dataset |> Option.exists (fun d -> d.Roster.Members.ContainsKey model.RemoveConfirm.Value)
      )
      "removeAdministratorWarning",
      text (
          model.RemoveConfirm
          |> Option.map (fun id -> $"Remove {id}? The account loses every capability it holds here at once. It can be admitted again.")
          |> Option.defaultValue ""
      )
      yield!
          control
              "confirmRemoveAdministrator"
              (Operations.Operation.RemoveAdministrator(defaultArg model.RemoveConfirm ""))
              "Remove administrator"
      "admitAccount", text model.Admit.Account
      yield! control "admit" Operations.Operation.Admit "Admit"
      "canRepairIndex", enabled AdminState.CanRepairIndex
      yield! control "rebuildIndex" Operations.Operation.RebuildIndex "Rebuild the contribution index"
      // The conflict workspace (ADM-062).
      "hasConflict", flag model.Conflict.IsSome
      "conflictFields",
      Items(
          model.Conflict
          |> Option.map (fun c -> c.Differences |> List.map (fun d -> [ "field", Text d.Field; "base", Text d.Base; "current", Text d.Current; "proposed", Text d.Proposed; "conflicting", Flag d.Conflicting ]))
          |> Option.defaultValue []
      )
      "capabilityList", text (can |> Set.toList |> List.map AdminState.capabilityName |> String.concat " ")
      yield! AdminRouteView.project model selected
      yield! RetentionView.project model selected
      yield! AuthoringView.project model
      yield! ReportBuilderView.project model
      yield! AdminReportView.project model selected ]
