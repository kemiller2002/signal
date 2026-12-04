/// The release an anonymous group is owed (WI-0146, WI-0147): shown with no
/// recorded release, held back for the right reason; recorded when the group
/// is read again if the write after an import failed; and never written where
/// nothing is due or the credential may not write.
module Echelon.Signal.Tests.ReleaseCatchUpTests

open System
open Xunit
open Arca
open Echelon.Signal.Engine
open Echelon.Signal.Engine.Assessment
open Echelon.Signal.Engine.Import
open Echelon.Signal.Admin
open Echelon.Signal.Application
open Echelon.Signal.Tests.DurableFixture
open Echelon.Signal.Tests.AdminPageTests

/// An anonymous group (minimum 2) holding two accepted responses and no recorded
/// release: what is left when the release write after an import failed.
let private unreleased () =
    let github = InMemoryStore()
    let group = setUp github (fun () -> true) AnonymousGroup GroupRecord.NoneAfterImport
    import [ anonymous 1uy Often; anonymous 2uy Never ] group |> ignore
    github, GroupStore.openGroup resolve groupId at group.Dataset |> run |> ok

[<Fact>]
let ``accepted responses with no recorded release are held back, and the summary says why (WI-0147)`` () =
    let _, live = unreleased ()
    Assert.True(live.Released.IsNone)
    Assert.Equal(2, live.Accumulator.Accepted.Count)
    Assert.Equal(2, live.Config.MinimumReportableCount)

    // What the page may show is the empty state, while the live count is two.
    let shown = Releases.shown live
    Assert.Equal(0, shown.Accumulator.Accepted.Count)
    Assert.Equal(2, Releases.withheld live)
    Assert.True(Releases.due live)

    // Through the admin summary: every section says held back, never "none yet" or "withheld for anonymity".
    let summary = GroupAdmin.summary 0 None live
    Assert.Equal((2, 2, true), (summary.Accepted, summary.Withheld, summary.ReleaseDue))
    Assert.NotEmpty(summary.Sections)
    Assert.All(summary.Sections, fun (_, metric) -> Assert.Equal(Analysis.Unavailable Analysis.HeldBack, metric))
    Assert.Equal("Held back until the next release", Visualization.unavailableText Analysis.HeldBack)

    // The notice is true of it: they are not waiting for more responses.
    Assert.Equal(
        "Results show 0 responses. 2 newer response(s) can be shown, but the record of which results may be shown has not been saved. It is saved when someone who can import refreshes this dataset.",
        ObligationView.withheldNotice summary
    )
    Assert.DoesNotContain("until at least", ObligationView.withheldNotice summary)

[<Fact>]
let ``a release still waiting for more responses keeps the waiting notice`` () =
    let github = InMemoryStore()
    let group = setUp github (fun () -> true) AnonymousGroup GroupRecord.NoneAfterImport
    let first = import [ anonymous 1uy Often; anonymous 2uy Never ] group
    Releases.record actor at first.Group |> run |> ok |> ignore
    let more = import [ anonymous 3uy Rarely ] (GroupStore.openGroup resolve groupId at group.Dataset |> run |> ok)
    let live = GroupStore.openGroup resolve groupId at more.Group.Dataset |> run |> ok
    // One newer response, below the minimum of two since the release: held back, nothing owed.
    Assert.False(Releases.due live)
    let summary = GroupAdmin.summary 0 None live
    Assert.Equal((1, false), (summary.Withheld, summary.ReleaseDue))
    Assert.StartsWith("Results show 2 responses. 1 newer response(s) are held back until at least 2 have arrived", ObligationView.withheldNotice summary)

[<Fact>]
let ``reading a group again records the release a failed write left owed, once`` () =
    let github, live = unreleased ()
    let caught = Releases.catchUp actor at live |> run |> ok
    Assert.True(caught.Released.IsSome)
    Assert.Equal(2, caught.Released.Value |> fst |> _.Keys.Length)
    Assert.Equal(2, (Releases.shown caught).Accumulator.Accepted.Count)
    Assert.Equal(0, Releases.withheld caught)
    // What the store holds agrees: a fresh read finds the release, and nothing more is owed.
    let reread = GroupStore.openGroup resolve groupId at live.Dataset |> run |> ok
    Assert.True(reread.Released.IsSome)
    Assert.False(Releases.due reread)
    // Again: nothing is written.
    let commits = github.State.History.Length
    Releases.catchUp actor at reread |> run |> ok |> ignore
    Assert.Equal(commits, github.State.History.Length)

[<Fact>]
let ``nothing is recorded where nothing is due, or the credential may not write, or the group takes no more writes`` () =
    // Identified groups and a minimum of one never need a release.
    let identifiedStore = InMemoryStore()
    let identifiedGroup = setUp identifiedStore (fun () -> true) IdentifiedGroup GroupRecord.NoneAfterImport
    import [ identified 1uy Often; identified 2uy Never ] identifiedGroup |> ignore
    let identifiedLive = GroupStore.openGroup resolve groupId at identifiedGroup.Dataset |> run |> ok
    let before = identifiedStore.State.History.Length
    Assert.False(Releases.due identifiedLive)
    Assert.True((Releases.catchUp actor at identifiedLive |> run |> ok).Released.IsNone)
    Assert.Equal(before, identifiedStore.State.History.Length)

    // Below the minimum: nothing may be released yet.
    let github = InMemoryStore()
    let group = setUp github (fun () -> true) AnonymousGroup GroupRecord.NoneAfterImport
    import [ anonymous 1uy Often ] group |> ignore
    let below = GroupStore.openGroup resolve groupId at group.Dataset |> run |> ok
    Assert.False(Releases.due below)

    // A credential that cannot write: the read is left as it was.
    let _, live = unreleased ()
    let readOnly = { live with Dataset = { live.Dataset with Grant = None } }
    let untouched = Releases.catchUp actor at readOnly |> run |> ok
    Assert.True(untouched.Released.IsNone)
    Assert.True(Releases.due untouched)

    // Someone who may not import does not record one.
    let analyst = { actor with Principal = { actor.Principal with PrincipalId = "github:424242" } }
    Assert.True((Releases.catchUp analyst at live |> run |> ok).Released.IsNone)

    // A sealed group takes no more writes.
    let sealed' = { live with Lifecycle = { live.Lifecycle with Status = GroupLifecycle.Sealed } }
    Assert.True((Releases.catchUp actor at sealed' |> run |> ok).Released.IsNone)

[<Fact>]
let ``a release whose write failed after an import is recorded when the dataset is refreshed, and the results show (WI-0146)`` () =
    let browser, github, page = signedIn ()
    page.Event("navigate", key = "groups")
    page.Event("newGroupExpected", value = "10")
    page.Event("newGroupMinimum", value = "2")
    page.Event("createGroup")
    let key = page.Text "groupKey"
    let id = (UrlState.OpaqueId.ofBytes (Convert.FromHexString key)).Value
    // The import lands; the connection drops before its release is recorded.
    page.AfterCommits(1, (fun () -> page.GoOffline()))
    page.Event("importText", value = String.concat "\n" [ link 1uy id; link 2uy id ])
    page.Event("import")

    // A fresh page load finds the responses accepted and held back, and
    // records what they were owed as it opens the dataset.
    let fresh = PageReload.signedInAgain browser github
    fresh.Event("navigate", key = $"/groups/{key}")
    Assert.Equal("2 of 10 accepted", fresh.Text "groupProgress")
    Assert.False(fresh.Flag "hasWithheld", fresh.ViewText)
    Assert.NotEqual<string list>([ "" ], fresh.Items "sections" |> List.map (fun item -> item["score"].GetValue<string>()) |> List.distinct)
