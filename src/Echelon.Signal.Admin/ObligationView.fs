/// Unresolved work and what is withheld, as the overview and group pages word
/// it: the obligations, how each is resolved for a group in its state
/// (WI-0137), and why newer responses are held back (WI-0146).
///
/// Pure.
module Echelon.Signal.Admin.ObligationView

open Echelon.Signal.Admin.AdminTypes
open Echelon.Signal.Admin.Routes

/// The dataset's unresolved work, one item per obligation per group: two
/// groups with the same obligation are two items, each naming its group
/// (never merged, which would undercount).
let obligationsOf (groups: (string * int * int) list) =
    groups
    |> List.collect (fun (key, unreconciled, problems) ->
        [ if unreconciled > 0 then key, AdminState.ReconcileUnknownWrite unreconciled
          if problems > 0 then key, AdminState.RepairCorruptRecords problems ])

let obligations (dataset: DatasetSummary) =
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
