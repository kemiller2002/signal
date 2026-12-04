/// The administrator shell's projections (SIG-ECHELON-APP-002 (b), review of
/// signal#136): unresolved work is one item per obligation per group, each
/// naming its group and a path through the console that resolves it; the
/// group filters read as the phase chips do; the destructive dataset
/// lifecycle targets are marked; the Retention panel never stands empty.
module Echelon.Signal.Tests.ShellProjectionTests

open System
open Xunit
open Echelon.Signal.Engine
open Echelon.Signal.Admin
open Echelon.Signal.Tests.AdminPageTests

[<Fact>]
let ``two groups with the same obligation are two items, each naming its group`` () =
    let items = ObligationView.obligationsOf [ "g-one", 1, 0; "g-two", 1, 0; "g-three", 0, 0 ]
    Assert.Equal<(string * AdminState.Obligation) list>(
        [ "g-one", AdminState.ReconcileUnknownWrite 1; "g-two", AdminState.ReconcileUnknownWrite 1 ],
        items
    )

[<Fact>]
let ``a group with both obligations has both, and a clean dataset has none`` () =
    Assert.Equal<(string * AdminState.Obligation) list>(
        [ "g", AdminState.ReconcileUnknownWrite 2; "g", AdminState.RepairCorruptRecords 3 ],
        ObligationView.obligationsOf [ "g", 2, 3 ]
    )
    Assert.Empty(ObligationView.obligationsOf [ "g", 0, 0 ])

[<Fact>]
let ``each obligation links where it is resolved, and says what resolves it`` () =
    let link, label, resolution = ObligationView.obligationPath "g-one" (AdminState.ReconcileUnknownWrite 1)
    Assert.Equal(Routes.href (Routes.Imports("g-one", [])), link)
    Assert.Equal("Open the group's imported surveys", label)
    // Batches are identified by the exact set of links they carry: only the
    // same links, imported again, resume one (signal#136 review round 2).
    Assert.Equal(ObligationView.resumeImport, resolution)
    Assert.Equal(
        "Import exactly the same completed-survey links again to resume: Signal finishes what was interrupted, skips what it already decided and never counts a link twice. Resume before finalizing the group: finalizing does not wait for it.",
        resolution
    )
    // Finalizing does not wait for it: an unknown chunk is never stored
    // (signal#136 re-review), so the resolution never claims it blocks.
    Assert.DoesNotContain("cannot be finalized", resolution)

    let link, label, resolution = ObligationView.obligationPath "g-one" (AdminState.RepairCorruptRecords 2)
    Assert.Equal(Routes.href Routes.Storage, link)
    Assert.Equal("Open Storage", label)
    Assert.Contains("cannot be finalized", resolution)

    let link, _, resolution = ObligationView.obligationPath "g-one" AdminState.RebuildDerivedProjection
    Assert.Equal(Routes.href Routes.Storage, link)
    Assert.Contains("rebuilding the contribution index", resolution)

    // Two groups' identical obligations lead to their own groups.
    let one, _, _ = ObligationView.obligationPath "g-one" (AdminState.ReconcileUnknownWrite 1)
    let two, _, _ = ObligationView.obligationPath "g-two" (AdminState.ReconcileUnknownWrite 1)
    Assert.NotEqual<string>(one, two)
    Assert.Contains("g-two", two)

[<Fact>]
let ``a group that no longer accepts imports does not say an unfinished import resumes by importing again (WI-0137)`` () =
    let unfinished = AdminState.ReconcileUnknownWrite 2
    let successor = (UrlState.OpaqueId.ofBytes (Array.create UrlState.IdLength 7uy)).Value
    let collecting, _, _, collectingResolution = ObligationView.obligationIn GroupLifecycle.Collecting "g" unfinished
    Assert.Equal(AdminState.describeObligation unfinished, collecting)
    Assert.Equal(ObligationView.resumeImport, collectingResolution)

    // Closed: imports are refused until the group is reopened.
    let closed, _, _, closedResolution = ObligationView.obligationIn GroupLifecycle.ClosedIncomplete "g" unfinished
    Assert.Equal("2 import(s) did not finish or could not be confirmed: reopen the group, then import the same links again.", closed)
    Assert.StartsWith("Reopen the group, then import exactly the same completed-survey links again", closedResolution)

    // Finalized, sealed or superseded: imports are refused for good, so nothing resumes.
    for status in [ GroupLifecycle.Finalized; GroupLifecycle.FinalizedIncomplete; GroupLifecycle.Sealed; GroupLifecycle.Superseded successor ] do
        let text, _, _, resolution = ObligationView.obligationIn status "g" unfinished
        Assert.Equal("2 import(s) did not finish or could not be confirmed, and this group no longer accepts imports, so they cannot be resumed.", text)
        Assert.Equal("This group no longer accepts imports, so what was interrupted cannot be resumed here. Links that were not counted stay uncounted; the results stand on what was stored.", resolution)
        Assert.DoesNotContain("import the same links again", text)
        Assert.DoesNotContain("Import exactly", resolution)
        Assert.Equal(ObligationView.resumeImportRefused, ObligationView.resumeImportFor (Some status))

    // Other obligations are not reworded.
    let _, _, _, repair = ObligationView.obligationIn GroupLifecycle.Sealed "g" (AdminState.RepairCorruptRecords 1)
    Assert.Contains("cannot be finalized", repair)

[<Fact>]
let ``the group filters read as the phase chips do`` () =
    Assert.Equal<string list>(
        [ "Collecting"; "Closed (incomplete)"; "Finalized"; "Finalized (incomplete)"; "Sealed"; "Superseded" ],
        Routes.statusValues |> List.map StateTones.filterLabel
    )
    Assert.Equal<string list>([ "Anonymous"; "Identified" ], Routes.modeValues |> List.map StateTones.filterLabel)

[<Fact>]
let ``retiring and deleting the dataset from active state are the destructive targets`` () =
    let all =
        [ Retention.Active; Retention.Archived; Retention.RetainedForAudit; Retention.Superseded; Retention.Retired
          Retention.DeletedFromActiveState; Retention.ProviderDeletionRequested; Retention.ProviderDeletionVerified; Retention.ProviderDeletionNotProvable ]
    Assert.Equal<Retention.State list>([ Retention.Retired; Retention.DeletedFromActiveState ], all |> List.filter RetentionScreen.isDestructive)

[<Fact>]
let ``the Retention panel says why nothing can be retired, and nothing when it can be`` () =
    Assert.Equal<string option>(Some "Accepted results can be retired once the group is finalized or sealed.", RetentionScreen.retentionNote GroupLifecycle.Collecting false false)
    Assert.Equal<string option>(Some "Accepted results can be retired once the group is finalized or sealed.", RetentionScreen.retentionNote GroupLifecycle.ClosedIncomplete false false)
    Assert.Equal<string option>(Some "Retiring accepted results needs a writable store and the ManageStorage grant.", RetentionScreen.retentionNote GroupLifecycle.Finalized false false)
    Assert.Equal<string option>(None, RetentionScreen.retentionNote GroupLifecycle.Finalized false true)
    Assert.Equal<string option>(None, RetentionScreen.retentionNote GroupLifecycle.Sealed true false)

[<Fact>]
let ``an import whose outcome stays unknown is unresolved work naming its group, its link and how to resume`` () =
    let _, _, page = signedIn ()
    page.Event("navigate", key = "/groups")
    page.Event("newGroupExpected", value = "2")
    page.Event("newGroupMinimum", value = "1")
    page.Event("createGroup")
    let key = page.Text "groupKey"
    let id = (Echelon.Signal.Engine.UrlState.OpaqueId.ofBytes (Convert.FromHexString key)).Value
    Assert.True(page.Flag "noObligations", page.ViewText)
    Assert.Equal(ObligationView.noUnresolvedWork, page.Text "noUnresolvedWork")
    Assert.Equal(
        "No unresolved work found. Imports that stopped part-way are read from what was stored. An import whose outcome Signal could not confirm, and that was never stored, is listed only until the page is refreshed or reopened.",
        page.Text "noUnresolvedWork"
    )

    // The import's commit is sent but the provider never says whether it
    // landed: the batch needs reconciliation.
    page.CommitsStayUnknown(true)
    page.Event("importText", value = String.concat "\n" [ link 1uy id; link 2uy id ])
    page.Event("import")

    Assert.True(page.Flag "hasObligations", page.ViewText)
    Assert.False(page.Flag "noObligations")
    let item = page.Items "obligations" |> List.exactlyOne
    let field (name: string) = item[name].GetValue<string>()
    Assert.Equal("ReconcileUnknownWrite", field "code")
    // What it says is true: no Refresh reconciles it; importing the same
    // links again is the one resolution (signal#136 re-review).
    Assert.Equal("1 import(s) did not finish or could not be confirmed: import the same links again (items blocked by a missing template or an unsupported encoding only once it can be read).", field "text")
    Assert.Equal(key, field "group")
    Assert.Equal(Routes.href (Routes.Imports(key, [])), field "href")
    Assert.Equal("Open the group's imported surveys", field "linkLabel")
    Assert.Equal(ObligationView.resumeImport, field "resolution")
    // The Imported surveys tab says the same, where the import is.
    Assert.Equal(ObligationView.resumeImport, page.Text "resumeImport")
    // The notice says how to resume, not the provider's general "it is
    // checked before anything is sent again" (signal#136 re-review).
    Assert.Equal("SIGNAL.STORAGE.OUTCOME_UNKNOWN", page.Text "noticeCode")
    Assert.Equal(Echelon.Signal.Application.AdminWork.importOutcomeUnknown, page.Text "notice")
    Assert.StartsWith("The provider did not say whether the import was saved. Import exactly the same completed-survey links again to resume", page.Text "notice")
    Assert.DoesNotContain("checked before anything is sent again", page.Text "notice")

[<Fact>]
let ``an import that stopped part-way before the page opened is unresolved work once the dataset is opened or refreshed (WI-0126)`` () =
    let browser, github, page = signedIn ()
    page.Event("navigate", key = "groups")
    page.Event("newGroupExpected", value = "50")
    page.Event("newGroupMinimum", value = "1")
    page.Event("createGroup")
    let key = page.Text "groupKey"
    let id = (Echelon.Signal.Engine.UrlState.OpaqueId.ofBytes (Convert.FromHexString key)).Value
    // One chunk lands, then the connection drops: the stored batch is unfinished.
    page.AfterCommits(1, (fun () -> page.GoOffline()))
    page.Event("importText", value = String.concat "\n" [ for seed in 1uy .. 40uy -> link seed id ])
    page.Event("import")

    // A fresh page load knows only what the store holds.
    let fresh = PageReload.signedInAgain browser github
    let listed (p: Page) =
        p.Items "obligations" |> List.map (fun item -> item["group"].GetValue<string>(), item["code"].GetValue<string>())

    Assert.Equal<(string * string) list>([ key, "ReconcileUnknownWrite" ], listed fresh)
    Assert.True(fresh.Flag "hasObligations", fresh.ViewText)
    // A refresh reads them again; it does not lose them.
    fresh.Event("refresh")
    Assert.Equal<(string * string) list>([ key, "ReconcileUnknownWrite" ], listed fresh)

[<Fact>]
let ``an unfinished import is described by what resolves it, on the overview and in finalize's refusal`` () =
    let said = AdminState.describeObligation (AdminState.ReconcileUnknownWrite 2)
    Assert.Equal("2 import(s) did not finish or could not be confirmed: import the same links again (items blocked by a missing template or an unsupported encoding only once it can be read).", said)
    Assert.DoesNotContain("before anything is sent again", said)
    // Re-importing resumes blocked items only once their template or encoding
    // can be read (signal#136 follow-up).
    Assert.Contains("missing template or an unsupported encoding only once it can be read", said)
    // Finalize's refusal (BLOCKED_BY_OBLIGATIONS) names stored part-way and
    // blocked batches with the same sentence.
    Assert.Equal<AdminState.Obligation list>(
        [ AdminState.ReconcileUnknownWrite 3 ],
        AdminState.ofGroup [ GroupLifecycle.ReconcileUnknownImport 3 ]
    )

[<Fact>]
let ``the release record's unknown outcome says nothing about the import's`` () =
    Assert.Equal(
        "The provider did not say whether the record of which results may be shown was saved. Refresh to see what the store holds: if the record is missing, a refresh by someone who can import saves it again.",
        Echelon.Signal.Application.AdminWork.releaseOutcomeUnknown
    )
    // Nothing about the import's own outcome; only how to show newer results
    // if the record did not land: a refresh saves it again (WI-0146).
    Assert.DoesNotContain("whether the import was saved", Echelon.Signal.Application.AdminWork.releaseOutcomeUnknown)
    Assert.DoesNotContain("import the same links again", Echelon.Signal.Application.AdminWork.releaseOutcomeUnknown)
