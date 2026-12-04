/// Review follow-ups to the administrator console: removing an administrator
/// is confirmed first (WI-0124), and a settled outcome belongs to the view and
/// the draft that made it (WI-0132, WI-0134).
module Echelon.Signal.Tests.OperationsScopeTests

open Xunit
open Echelon.Signal.Engine
open Echelon.Signal.Admin
open Echelon.Signal.Tests.AdminPageTests
open Echelon.Signal.Admin.Operations

let private ui name key value = AdminApp.Ui(name, key, value)

let private value (name: string) (model: AdminApp.Model) =
    AdminView.project model |> List.pick (fun (key, v) -> if key = name then Some v else None)

/// A signed-in administrator editing a stored draft of PULSE.
let private onStoredDraft () =
    let _, _, page = signedIn ()
    Echelon.Signal.Tests.AdminLinkTests.changed page "#/assessments"
    page.Event("newDraftSurvey", value = "PULSE")
    page.Event("newDraftTitle", value = "Team pulse")
    page.Event("startDraft")
    page.Event("saveDraft")
    Assert.Equal("SIGNAL.AUTHORING.SAVED", page.Text "noticeCode")
    page

// ---- WI-0124: removing an administrator is confirmed first --------------------------------------

[<Fact>]
let ``removing an administrator asks first, names the account, and only the confirmation removes it`` () =
    let _, _, page = signedIn ()
    page.Event("navigate", key = "administrators")
    page.Event("admitAccount", value = "9919")
    page.Event("admit")
    let ids () = page.Items "administrators" |> List.map (fun item -> item["id"].GetValue<string>())
    Assert.Equal<string list>([ "github:583231"; "github:9919" ], ids ())

    // Remove only asks: the account stays, named in the question.
    page.Event("removeAdministrator", key = "github:9919")
    Assert.Equal<string list>([ "github:583231"; "github:9919" ], ids ())
    Assert.True(page.Flag "confirmingRemoveAdministrator")
    Assert.Contains("github:9919", page.Text "removeAdministratorWarning")

    // Keeping them closes the question and removes nothing.
    page.Event("cancelRemoveAdministrator")
    Assert.False(page.Flag "confirmingRemoveAdministrator")
    Assert.Equal<string list>([ "github:583231"; "github:9919" ], ids ())

    // Confirming without asking removes nothing.
    page.Event("confirmRemoveAdministrator")
    Assert.Equal<string list>([ "github:583231"; "github:9919" ], ids ())

    page.Event("removeAdministrator", key = "github:9919")
    page.Event("confirmRemoveAdministrator")
    Assert.Equal<string list>([ "github:583231" ], ids ())
    Assert.False(page.Flag "confirmingRemoveAdministrator")

[<Fact>]
let ``the removal confirmation stays open and busy while it runs, and moves focus to the heading once answered`` () =
    let _, _, page = signedIn ()
    page.Event("navigate", key = "administrators")
    page.Event("admitAccount", value = "9919")
    page.Event("admit")
    page.Event("removeAdministrator", key = "github:9919")
    let model = page.Model.Value
    let removing, effects = AdminUpdate.update (ui "confirmRemoveAdministrator" None "") model
    Assert.Equal<AdminApp.Effect list>([ AdminApp.ChangeRoster(Access.Remove "github:9919") ], effects)
    Assert.Equal(View.Value(View.Flag true), value "confirmingRemoveAdministrator" removing)
    Assert.Equal(View.Value(View.Text "true"), value "confirmRemoveAdministratorBusy" removing)
    // The way out is closed while it runs.
    let kept, ignored = AdminUpdate.update (ui "cancelRemoveAdministrator" None "") removing
    Assert.Empty(ignored)
    Assert.Equal(View.Value(View.Flag true), value "confirmingRemoveAdministrator" kept)
    let refusal: AdminApp.Notice = { Code = "SIGNAL.ACCESS.LAST_ADMINISTRATOR"; Message = "Refused."; Infrastructure = false }
    let refused, effects = AdminUpdate.update (AdminApp.Failed refusal) removing
    Assert.Equal(View.Value(View.Flag false), value "confirmingRemoveAdministrator" refused)
    Assert.Contains(AdminApp.Focus "administrators-title", effects)

// ---- WI-0132, WI-0134: a settled outcome belongs to the view that made it ------------------------

[<Fact>]
let ``a settled outcome stays on its view while it is refined, and goes when the person moves to another view (WI-0132)`` () =
    let _, _, page = signedIn ()
    page.Event("navigate", key = "administrators")
    page.Event("admitAccount", value = "9919")
    page.Event("admit")
    Assert.Equal("saved", page.Text "persistenceState")
    Assert.True(page.Flag "hasPersistence")

    // Another view, by an event or by a link, Back or Forward: the line does not follow.
    page.Event("navigate", key = "storage")
    Assert.False(page.Flag "hasPersistence", page.ViewText)
    Assert.Equal("", page.Text "persistenceState")

    page.Event("navigate", key = "administrators")
    page.Event("admitAccount", value = "9920")
    page.Event("admit")
    Assert.True(page.Flag "hasPersistence")
    Echelon.Signal.Tests.AdminLinkTests.changed page "#/storage"
    Assert.False(page.Flag "hasPersistence", page.ViewText)

    // Refining the view it was made in (a filter) is not leaving it.
    page.Event("navigate", key = "groups")
    page.Event("newGroupExpected", value = "2")
    page.Event("newGroupMinimum", value = "1")
    page.Event("createGroup")
    // The page's own move to the new group (not the person's) keeps it.
    Assert.Equal("saved", page.Text "persistenceState")
    Assert.True(page.Flag "hasGroup")
    Assert.True(page.Flag "hasPersistence")

[<Fact>]
let ``refining the view a change was made in is not leaving it (WI-0132)`` () =
    let _, _, page = signedIn ()
    page.Event("navigate", key = "groups")
    let model = page.Model.Value
    let settled = { model with Activity = { model.Activity with LastWrite = Some(Operation.CreateGroup, Confirmed) } }
    let refined, _ = AdminUpdate.update (ui "filterMode" (Some "anonymous") "") settled
    Assert.Equal(settled.Activity.LastWrite, refined.Activity.LastWrite)
    let moved, _ = AdminUpdate.update (ui "navigate" (Some "/storage") "") settled
    Assert.Equal(None, moved.Activity.LastWrite)

[<Fact>]
let ``a draft's outcome is that draft's: opening another draft shows none of the first's (WI-0134)`` () =
    let page = onStoredDraft ()
    Assert.True(page.Flag "draftOutcome")
    Assert.Equal("saved", page.Text "persistenceState")

    Echelon.Signal.Tests.AdminLinkTests.changed page "#/assessments"
    page.Event("newDraftSurvey", value = "OTHER")
    page.Event("newDraftTitle", value = "Another pulse")
    page.Event("startDraft")
    Assert.Equal("OTHER", page.Text "draftSurvey")
    Assert.False(page.Flag "draftOutcome", page.ViewText)
    Assert.False(page.Flag "hasPersistence")
    Assert.Equal("", page.Text "persistenceState")

    // Its own change shows there, and returning to the first shows nothing of it.
    page.Event("saveDraft")
    Assert.True(page.Flag "draftOutcome")
    page.Event("navigate", key = "/templates/PULSE/draft")
    Assert.Equal("PULSE", page.Text "draftSurvey")
    Assert.False(page.Flag "draftOutcome", page.ViewText)
