/// What follows an answered operation (SIG-VIS-PENDING-002, -003): a
/// confirmation held open while its change ran closes, and focus goes to what
/// the change produced.
///
/// Pure.
module Echelon.Signal.Admin.AdminSettle

open Echelon.Signal.Admin.AdminTypes
open Echelon.Signal.Admin.AdminApp

/// A confirmation held open while its change ran closes once it is answered.
let closeConfirmation (operation: Operations.Operation) (model: Model) =
    match operation with
    | Operations.Operation.DeleteDraft -> { model with Authoring = { model.Authoring with ConfirmDelete = None } }
    | Operations.Operation.RetireSources -> { model with RetireConfirm = None }
    | Operations.Operation.RemoveAdministrator _ -> { model with RemoveConfirm = None }
    | _ -> model

/// Where focus goes once a change that moves or removes the control it was
/// on has answered: to what the change produced, beside where it was made
/// (SIG-VIS-PENDING-003). A retire that worked lands on the open group's
/// retired results, shown once the store holds its record; otherwise (also
/// a group with nothing to retire) back on the button that starts it. A
/// group or dataset transition lands on the state it changed. A deleted
/// draft or hidden version leaves nothing beside it, so focus goes to the
/// outcome shown beside the actions it was made with (.admin-outcome; the
/// status region #activity, which announces it, sits at the top of the page,
/// out of view on a long one: signal#136 review round 2).
let focusAfter (operation: Operations.Operation) (outcome: Operations.Outcome) (model: Model) =
    let retiredShown =
        match groupKey model, model.Dataset with
        | Some key, Some dataset -> dataset.Groups |> List.exists (fun g -> g.Key = key && g.SourcesRetired.IsSome)
        | _ -> false

    match operation, outcome with
    | Operations.Operation.RetireSources, Operations.Outcome.Confirmed when retiredShown -> [ Focus "sources-retired" ]
    | Operations.Operation.RetireSources, _ -> [ Focus "retire-sources" ]
    | Operations.Operation.TransitionGroup _, _ -> [ Focus "group-phase" ]
    | Operations.Operation.TransitionDataset _, _ -> [ Focus "dataset-lifecycle" ]
    | Operations.Operation.RemoveAdministrator _, _ -> [ Focus "administrators-title" ]
    | Operations.Operation.DeleteDraft, _
    | Operations.Operation.HideVersion _, _ -> [ Focus "outcome" ]
    | _ -> []
