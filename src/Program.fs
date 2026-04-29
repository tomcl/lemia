module Program

// Tiny entry point: forwards command-line args to `Build.dispatchMain`, which resolves the
// requested FAKE target (defaulting to `Default`) and runs it. All real argument parsing
// and pipeline wiring lives in `Build`.

[<EntryPoint>]
let main args =
    Build.dispatchMain args
