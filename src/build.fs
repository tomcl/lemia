module Build

open System
open System.IO
open Fake.Core
open Fake.IO
open Fake.Core.TargetOperators
open Fake.IO.Globbing.Operators
open BuildTypes
open TransformAssetShared
open TransformSlideHelpers
open Utilities



/// make FAKE targets work in a standalone executable without needing to be run via `fake run`.
let initializeContext (args: string[]) =
    let execContext =
        Context.FakeExecutionContext.Create false "build.fs" (args |> Array.toList)
    Context.setExecutionContext (Context.RuntimeContext.Fake execContext)

// ----------------------- Configuration and paths --------------------------------
// --------------------------------------------------------------------------------

type BuildPaths =
    { RepoRoot: string
      LecturesDir: string
      SamplesDir: string
      AssetsDir: string
      AssetCacheDir: string
      TemplateDir: string
      OutDir: string
      TempDir: string
      PictureDir: string
      Template: string }

let createTempDir () =
    let p = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName())
    Directory.CreateDirectory p |> ignore
    p

let paths =
    let repoRoot = Path.Combine(__SOURCE_DIRECTORY__, "..")
    let lecturesDir = Path.Combine(repoRoot, "lectures")
    let samplesDir = Path.Combine(lecturesDir, "samples")
    let assetsDir = Path.Combine(repoRoot, "assets")
    let assetCacheDir = Path.Combine(repoRoot, "assetCache")
    let templateDir = Path.Combine(repoRoot, "template") 
    let outDir = Path.Combine(repoRoot, "out")
    let pictureDir = Path.Combine(repoRoot, "treeDir")
    let template = Path.Combine(templateDir, "reference.pptx")

    { RepoRoot = repoRoot
      LecturesDir = lecturesDir
      SamplesDir = samplesDir
      AssetsDir = assetsDir
      AssetCacheDir = assetCacheDir
      TemplateDir = templateDir
      OutDir = outDir
      TempDir = createTempDir ()
      PictureDir = pictureDir
      Template = template }

let toolPaths = TransformSlides.discoverToolPaths ()

let pptFigurePaths: PptFigurePaths =
    { PptxTempDir = paths.TempDir
      PptxLecturesDir = paths.LecturesDir
      PptxAssetsDir = paths.AssetsDir }

let mermaidPaths: MermaidPaths =
    { MermaidTempDir = paths.TempDir
      MermaidLecturesDir = paths.LecturesDir
      MermaidAssetsDir = paths.AssetsDir }

let imagePaths: NamedImagePaths =
    { LecturesDir = paths.LecturesDir
      AssetsDir = paths.AssetsDir }

let presentationPaths: PresentationPaths =
    { RepoRoot = paths.RepoRoot
      TempDir = paths.TempDir
      PictureDir = paths.PictureDir
      AssetsDir = paths.AssetsDir
      AssetCacheDir = paths.AssetCacheDir
      LecturesDir = paths.LecturesDir
      OutDir = paths.OutDir
      ReferenceTemplate = paths.Template }

let knownTargets =
    [
        "Clean"
        "CleanCache"
        "Setup"
        "BuildFiguresFromPptx"
        "BuildMermaidSVGs"
        "BuildPresentations"
        "CompareMarkdown"
        "Rebuild"
        "Default"
    ]

let projectSourceFiles =
    !! "src/**/*.fs"
    ++ "src/**/*.fsproj"
    |> Seq.map Path.GetFullPath
    |> Seq.distinct
    |> Seq.toArray

let private assetBuildDependencies =
    Seq.empty<string>

let private mermaidBuildDependencies (toolPaths: ToolPaths) =
    seq {
        toolPaths.MmdcCmd
    }






//------------------------------------------------------------------------------
// ------------ Check prerequisites and ensure directories exist ---------------
// -----------------------------------------------------------------------------

let ensureDir (p: string) =
    Directory.CreateDirectory p |> ignore

let checkBinariesExist (toolPaths: ToolPaths) =
    if not <| File.Exists toolPaths.MmdcCmd then
        printfn $"Mermaid-Cli mmdc not found at: {toolPaths.MmdcCmd}"
        failwithf "Please install Mermaid-Cli globally using npm: npm install -g @mermaid-js/mermaid-cli"

    if not <| File.Exists toolPaths.PandocExe then
        printfn $"Pandoc not found at: {toolPaths.PandocExe}"
        failwithf "Please install Pandoc: https://pandoc.org/installing.html"

let checkPowerPointExists () =
    if not <| PptFigureRendering.isPowerPointAvailable () then
        printfn "Microsoft PowerPoint was not found."
        failwith "Please install Microsoft PowerPoint."


let setupDirs (paths: BuildPaths) =
    [
        paths.LecturesDir
        paths.AssetsDir
        paths.AssetCacheDir
        paths.TempDir
        paths.TemplateDir
        paths.OutDir
        paths.SamplesDir
        Path.Combine(paths.RepoRoot, "treeDir")
    ] |> List.iter (fun d -> 
        if not <| Directory.Exists d then 
            printfn "Ensuring directory exists: %s" d
            Directory.CreateDirectory d |> ignore)

let checkTemplateExists (paths: BuildPaths) =
    if not <| File.Exists paths.Template then
        failwithf "Reference PPTX template not found at: %s" paths.Template

let setupAndCheck (paths: BuildPaths) (toolPaths: ToolPaths) =
    setupDirs paths
    checkBinariesExist toolPaths
    checkPowerPointExists ()
    checkTemplateExists paths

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
            elif arg.StartsWith("-") then
                findRequested (index + 1)
            else
                Some arg

    match findRequested 0 with
    | None -> Ok "Default"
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

let inArgs (optionNames: string list) (args: string[])  =
    args
    |> Array.exists (fun arg -> optionNames |> List.exists (fun name -> equalsIgnoreCase arg name))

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

let shouldShowBacktrace (args: string[]) = inArgs ["--backtrace"; "-b" ] args

let shouldSaveTempMD (args: string[]) = inArgs ["--savetmp"; "-st"] args


let shouldDebugMeta (args: string[]) = inArgs ["--debugmeta"; "-dm"] args      

let shouldLog (args: string[]) = inArgs ["--log"; "-l"] args

let tryGetCompareSource (args: string[]) = tryGetArgValue ["--source"; "-s"] args

let resolveMarkdownSource (paths: BuildPaths) (requested: string) =
    let withMarkdownExtension (path: string) =
        if endsWithIgnoreCase ".md" path then [ path ] else [ path; path + ".md" ]

    let candidates =
        [ requested
          Path.Combine(paths.RepoRoot, requested)
          Path.Combine(paths.LecturesDir, requested) ]
        |> List.collect withMarkdownExtension
        |> List.map Path.GetFullPath
        |> List.distinct

    match candidates |> List.tryFind File.Exists with
    | Some path -> path
    | None ->
        failwithf "Markdown source not found for comparison: %s" requested

let shouldDisplayHelp (args: string[]) = inArgs ["--help"; "-h"] args

let displayHelp() =
    printfn "Usage: build.exe [options] [target]"
    printfn "Targets:"
    knownTargets |> List.iter (fun target -> printfn "  %s" target)
    printfn "Options:"
    printfn "  --target, -t <target>   Specify the target to run (default: Default)"
    printfn "  --backtrace, -b         Show full backtrace on errors"
    printfn "  --log, -l               Print full processing log output"
    printfn "  --source, -s <path>     Markdown source path for CompareMarkdown"
    printfn "  --treedir, -td <path>   Override the tree picture directory for all presentations"
    printfn "  --savetmp, -st          Save temporary markdown files for debugging"
    printfn "  --debugmeta, -dm        Print readable per-slide metadata for slides that have metadata"
    printfn "  --help, -h              Display this help message"
    printfn ""
    printfn "Markdown vertical spacing: use standalone @@f or @@f* markers, e.g. @@0.5 or @@1.5*"
    printfn ""
    printfn "%s" Preprocess.metaDataSyntax

let rec unwrapException (ex: exn) =
    match ex with
    | :? Reflection.TargetInvocationException as targetInvocation when not (isNull targetInvocation.InnerException) ->
        unwrapException targetInvocation.InnerException
    | :? AggregateException as aggregate when aggregate.InnerExceptions.Count = 1 ->
        unwrapException aggregate.InnerExceptions.[0]
    | _ ->
        ex

let printBuildFailure showBacktrace (ex: exn) =
    if showBacktrace then
        let rootCause = unwrapException ex
        eprintfn "Build failed with backtrace:\n%s" (rootCause.ToString())
    else
        eprintfn "Build failed: %s" ex.Message

let configureTargets outputTempMd debugMeta logEnabled treeDirOverride compareSource =
    Target.create "Clean" (fun _ ->
        Shell.cleanDirs [ paths.OutDir; paths.TempDir ]
    )

    Target.create "CleanCache" (fun _ ->
        Shell.cleanDir paths.AssetCacheDir
    )

    Target.create "Setup" (fun _ ->
        setupAndCheck paths toolPaths
    )

    Target.create "BuildFiguresFromPptx" (fun _ ->
        TransformAssetsPpt.pptxFigureBuild pptFigurePaths logEnabled assetBuildDependencies
    )

    Target.create "BuildMermaidSVGs" (fun _ ->
        TransformAssetsImages.generateImageAssets imagePaths logEnabled assetBuildDependencies
        TransformAssetsMermaid.generateMermaidSVGs toolPaths mermaidPaths logEnabled (mermaidBuildDependencies toolPaths)
    )

    Target.create "BuildPresentations" (fun _ ->
        let rebuilt =
            TransformSlides.createPresentationFiles toolPaths presentationPaths projectSourceFiles outputTempMd debugMeta logEnabled treeDirOverride

        match rebuilt with
        | [| presentation |] ->
            log logEnabled $"Opening rebuilt presentation in PowerPoint: {presentation}"
            PptFigureRendering.openPresentation presentation
        | _ ->
            ()
    )

    Target.create "CompareMarkdown" (fun _ ->
        setupDirs paths

        let requested =
            compareSource
            |> Option.defaultWith (fun () -> failwith "CompareMarkdown requires --source/-s <markdown path>.")

        let mdPath = resolveMarkdownSource paths requested
        let relMd = Path.GetRelativePath(paths.LecturesDir, mdPath)
        let outputDir = Path.Combine(paths.OutDir, "compare", getRelativeDerivedDirectoryPath relMd)
        let mermaidAssetPaths: Preprocess.MermaidAssetPaths =
            { AssetDir = assetDirFor paths.AssetsDir paths.LecturesDir mdPath
              SharedAssetDir = Some (sharedAssetDirFor paths.AssetsDir paths.LecturesDir mdPath)
              AssetCacheDir = Path.Combine(paths.AssetCacheDir, "mermaid") }

        let comparison = Preprocess.compareMarkdownPasses run toolPaths.MmdcCmd mermaidAssetPaths mdPath outputDir
        printfn "%s" comparison.Summary
    )

    Target.create "Rebuild" ignore
    Target.create "Default" ignore

    "Setup" ==>
        "BuildFiguresFromPptx" ==>
        "BuildMermaidSVGs" ==>
        "BuildPresentations" ==>
        "Default"
        |> ignore

    "Clean" ==> "Rebuild" |> ignore
    "Default" ==> "Rebuild" |> ignore

let main args =
    initializeContext args

    let showBacktrace = shouldShowBacktrace args
    let outputTemp = shouldSaveTempMD args
    let debugMeta = shouldDebugMeta args
    let logEnabled = shouldLog args
    let treeDirOverride = tryGetArgValue ["--treedir"; "-td"] args
    let compareSource = tryGetCompareSource args
    let help = shouldDisplayHelp args

    if help then
        displayHelp()
        0
    else
        try
            match resolveTargetName args with
            | Ok targetName ->
                configureTargets outputTemp debugMeta logEnabled treeDirOverride compareSource
                Target.runOrDefaultWithArguments targetName
                0
            | Error message ->
                eprintfn "%s" message
                1
        with
        | ex ->
            printBuildFailure showBacktrace ex
            1
