module BuildArgs

// Command-line argument parsing for the build CLI: shared between `build.fs` (which wires
// the FAKE pipeline) and the test project (which exercises the dispatch logic without
// pulling in FAKE). Holds the canonical list of FAKE targets, helpers to look options up
// by name/value, and `resolveTargetName` which decides which target a bare invocation
// runs (Watch by default; Default with `--nowatch`).

open Utilities

let knownTargets =
    [
        "ListTargets"
        "Restore"
        "CompileApp"
        "CompileTests"
        "Compile"
        "Test"
        "VerifyFast"
        "Verify"
        "Clean"
        "CleanCache"
        "Setup"
        "BuildFiguresFromPptx"
        "BuildMermaidSVGs"
        "BuildPresentations"
        "Watch"
        "PublishCliApp"
        "Publish"
        "PrepareWorkspaceSkeleton"
        "WriteLaunchers"
        "AssembleDistribution"
        "ZipDistribution"
        "Rebuild"
        "Default"
        "CountLines"
    ]

/// Returns true iff any arg case-insensitively matches one of the supplied names.
let inArgs (optionNames: string list) (args: string[]) =
    args
    |> Array.exists (fun arg -> optionNames |> List.exists (fun name -> equalsIgnoreCase arg name))

/// Returns the value following the first matching option name; throws if the name is
/// the last token (i.e. no value present). Returns `None` if no name matched.
let tryGetArgValue (optionNames: string list) (args: string[]) =
    let rec loop index =
        if index >= args.Length then
            None
        else
            let arg = args.[index]

            if optionNames |> List.exists (fun name -> equalsIgnoreCase arg name) then
                if index + 1 >= args.Length then
                    failwithf "Missing value for option '%s'." arg
                else
                    Some args.[index + 1]
            else
                loop (index + 1)

    loop 0

/// Names of options that take a value-following token. Used by `tryGetPositionalArg`
/// to skip past those tokens when looking for the bare positional argument (the FAKE
/// target name, or a standalone subcommand like `build`).
let private valueOptionNames =
    [ "--workspace"; "--src"; "--dest"; "--treedir"; "-td"; "--target"; "-t"; "--testfilter"; "-tf"; "--lecture"; "-md" ]

/// First non-option positional argument, skipping flags and value-bearing options.
let tryGetPositionalArg (args: string[]) =
    let rec loop index =
        if index >= args.Length then
            None
        else
            let arg = args.[index]

            if valueOptionNames |> List.exists (fun name -> equalsIgnoreCase arg name) then
                if index + 1 < args.Length then loop (index + 2) else None
            elif arg.StartsWith("-", System.StringComparison.Ordinal) then
                loop (index + 1)
            else
                Some arg

    loop 0

/// Resolves which FAKE target to run. Bare invocations (`dotnet run`, `lemia.exe` with no
/// args, or flag-only `lemia.exe --noopen`) default to `Watch`; `--nowatch` switches the
/// default to `Default` (the previous one-shot behaviour). Explicit `--target X` or a
/// positional FAKE-target name overrides the default. Returns `Error` if the requested
/// target name is not recognised.
let resolveTargetName (args: string[]) =
    let rec findRequested index =
        if index >= args.Length then
            None
        else
            let arg = args.[index]
            if equalsIgnoreCase arg "--target"
               || equalsIgnoreCase arg "-t" then
                if index + 1 < args.Length then Some args.[index + 1] else None
            elif equalsIgnoreCase arg "--treedir"
                 || equalsIgnoreCase arg "-td" then
                if index + 1 < args.Length then findRequested (index + 2) else None
            elif equalsIgnoreCase arg "--lecture"
                 || equalsIgnoreCase arg "-md" then
                if index + 1 < args.Length then findRequested (index + 2) else None
            elif equalsIgnoreCase arg "--testfilter"
                 || equalsIgnoreCase arg "-tf" then
                if index + 1 < args.Length then findRequested (index + 2) else None
            elif arg.StartsWith("-") then
                findRequested (index + 1)
            else
                Some arg

    let nowatch = inArgs ["--nowatch"] args
    let defaultTargetName = if nowatch then "Default" else "Watch"

    match findRequested 0 with
    | None -> Ok defaultTargetName
    | Some requested ->
        match knownTargets |> List.tryFind (fun target -> equalsIgnoreCase target requested) with
        | Some target -> Ok target
        | None ->
            Error (
                sprintf
                    "Unknown target '%s'. Available targets: %s"
                    requested
                    (knownTargets |> String.concat ", ")
            )

/// True when the args should be routed to the FAKE pipeline (`main`) rather than to the
/// standalone subcommand handler. `--target X`, a positional FAKE-target name, and bare
/// or flag-only invocations all go to FAKE; standalone-only flags (`--workspace`/`--src`
/// /`--dest`) route to standalone so the standalone CLI keeps working.
let isFakeInvocation (args: string[]) =
    inArgs ["--target"; "-t"] args
    || (match tryGetPositionalArg args with
        | Some arg -> knownTargets |> List.exists (fun target -> equalsIgnoreCase target arg)
        | None -> not (inArgs ["--workspace"; "--src"; "--dest"] args))
