module BuildArgsTests

open BuildArgs
open Expecto

[<Tests>]
let resolveTargetNameTests =
    testList "BuildArgs.resolveTargetName" [
        testCase "bare invocation defaults to Watch" <| fun _ ->
            // `dotnet run` and `lemia.exe` with no args land here; the new author-friendly
            // default is Watch (initial build, then watch loop).
            Expect.equal (resolveTargetName [||]) (Ok "Watch") "no args → Watch"

        testCase "--nowatch reverts default to Default (one-shot build then exit)" <| fun _ ->
            Expect.equal (resolveTargetName [| "--nowatch" |]) (Ok "Default") "--nowatch → Default"

        testCase "explicit --target Watch is honoured" <| fun _ ->
            Expect.equal (resolveTargetName [| "--target"; "Watch" |]) (Ok "Watch") "--target Watch"

        testCase "explicit --target Default is honoured even without --nowatch" <| fun _ ->
            Expect.equal (resolveTargetName [| "--target"; "Default" |]) (Ok "Default") "--target Default"

        testCase "--target trumps --nowatch when both are present" <| fun _ ->
            // The default-target switch only matters when no explicit target is given;
            // an explicit `--target Watch` still wins over `--nowatch`.
            Expect.equal (resolveTargetName [| "--nowatch"; "--target"; "Watch" |]) (Ok "Watch") "--target Watch wins"

        testCase "positional FAKE target name still resolves" <| fun _ ->
            Expect.equal (resolveTargetName [| "BuildPresentations" |]) (Ok "BuildPresentations") "positional target"

        testCase "--lecture <path> consumes its value and falls through to default" <| fun _ ->
            // Flag-only invocations (no positional command, no --target) should still see
            // the Watch default. Verifies the value-bearing options don't accidentally
            // get treated as positional FAKE targets.
            Expect.equal (resolveTargetName [| "--lecture"; "samples/foo.md" |]) (Ok "Watch") "--lecture path → Watch"

        testCase "--lecture <path> --nowatch resolves to Default" <| fun _ ->
            Expect.equal (resolveTargetName [| "--lecture"; "samples/foo.md"; "--nowatch" |]) (Ok "Default") "--lecture + --nowatch → Default"

        testCase "unknown target returns Error" <| fun _ ->
            match resolveTargetName [| "NotARealTarget" |] with
            | Error _ -> ()
            | Ok t -> failtestf "expected Error for unknown target, got Ok %s" t

        testCase "case-insensitive target matching" <| fun _ ->
            // Lemia normalises target names case-insensitively so `dotnet run -- watch`
            // also works.
            Expect.equal (resolveTargetName [| "watch" |]) (Ok "Watch") "lowercase watch → Watch"
            Expect.equal (resolveTargetName [| "DEFAULT" |]) (Ok "Default") "uppercase DEFAULT → Default"
    ]

[<Tests>]
let isFakeInvocationTests =
    testList "BuildArgs.isFakeInvocation" [
        testCase "no args routes to FAKE (main path)" <| fun _ ->
            Expect.isTrue (isFakeInvocation [||]) "[] → FAKE"

        testCase "flag-only args route to FAKE" <| fun _ ->
            // Without this rule, `dotnet run -- --noopen` would fall through to the
            // standaloneMain path and ignore the new Watch default.
            Expect.isTrue (isFakeInvocation [| "--noopen" |]) "--noopen alone → FAKE"
            Expect.isTrue (isFakeInvocation [| "--nowatch" |]) "--nowatch alone → FAKE"
            Expect.isTrue (isFakeInvocation [| "--lecture"; "samples/foo.md" |]) "--lecture path → FAKE"

        testCase "standalone subcommands route to standalone" <| fun _ ->
            // `lemia.exe build` etc. must keep working.
            Expect.isFalse (isFakeInvocation [| "build" |]) "build → standalone"
            Expect.isFalse (isFakeInvocation [| "extractarchive"; "--src"; "x.pptx" |]) "extractarchive → standalone"

        testCase "standalone-only flags route to standalone" <| fun _ ->
            Expect.isFalse (isFakeInvocation [| "--workspace"; "/some/path" |]) "--workspace → standalone"
            Expect.isFalse (isFakeInvocation [| "--src"; "x.pptx" |]) "--src → standalone"

        testCase "explicit --target routes to FAKE" <| fun _ ->
            Expect.isTrue (isFakeInvocation [| "--target"; "Test" |]) "--target Test → FAKE"

        testCase "positional FAKE target name routes to FAKE" <| fun _ ->
            Expect.isTrue (isFakeInvocation [| "BuildPresentations" |]) "BuildPresentations → FAKE"
    ]
