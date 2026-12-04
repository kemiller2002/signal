/// A page load after a first one, on the same browser and store.
module Echelon.Signal.Tests.PageReload

open System
open Echelon.Signal.Tests.AdminPageTests

/// The same browser and store, signed in again in a fresh page load (a reload or a new tab).
let signedInAgain (browser: Browser) (github: Arca.InMemoryStore) =
    let page = Page(browser, github, fun () -> true)
    page.Send(initialize "" "")
    page.Event("signIn")
    let state = Uri(browser.Left[browser.Left.Count - 1]).Query.TrimStart('?').Split('&') |> Array.find (fun p -> p.StartsWith "state=") |> fun p -> p.Substring 6
    let reloaded = Page(browser, github, fun () -> true)
    reloaded.Send(initialize $"?code=good-code&state={state}" "")
    reloaded
