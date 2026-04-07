open System
open System.IO
open Fake.Core
open Fake.IO
open Fake.Core.TargetOperators
open Fake.IO.Globbing.Operators


/// make FAKE targets work in a standalone script without needing to be run via `fake run`
let initializeContext (args: string[]) =
    let execContext =
        Context.FakeExecutionContext.Create false "build.fs" (args |> Array.toList)
    Context.setExecutionContext (Context.RuntimeContext.Fake execContext)

let startupArgs =
    Array.empty<string>

initializeContext startupArgs

// ----------------------- Configuration and paths --------------------------------
// --------------------------------------------------------------------------------

type BuildPaths =
    { RepoRoot: string
      LecturesDir: string
      SamplesDir: string
      FigSrcDir: string
      AssetsDir: string
      TemplateDir: string
      PptFigSrcDir: string
      PptAssetsDir: string
      OutDir: string
      TempDir: string
      PictureDir: string
      Template: string }

let createTempDir () =
    let p = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName())
    Directory.CreateDirectory(p) |> ignore
    p

let paths =
    let repoRoot = Path.Combine(__SOURCE_DIRECTORY__, "..")
    let lecturesDir = Path.Combine(repoRoot, "lectures")
    let samplesDir = Path.Combine(lecturesDir, "samples")
    let figSrcDir = Path.Combine(repoRoot, "figsrc")
    let assetsDir = Path.Combine(repoRoot, "assets")
    let templateDir = Path.Combine(repoRoot, "template") 
    let pptFigSrcDir = Path.Combine(repoRoot, "pptsrc")
    let pptAssetsDir = Path.Combine(repoRoot, "assets", "ppt")
    let outDir = Path.Combine(repoRoot, "out")
    let pictureDir = @"C:\Users\admin\OneDrive - Imperial College London\Pictures\pics-autumn23"
    let template = Path.Combine(templateDir, "reference.pptx")

    { RepoRoot = repoRoot
      LecturesDir = lecturesDir
      SamplesDir = samplesDir
      FigSrcDir = figSrcDir
      AssetsDir = assetsDir
      TemplateDir = templateDir
      PptFigSrcDir = pptFigSrcDir
      PptAssetsDir = pptAssetsDir
      OutDir = outDir
      TempDir = createTempDir ()
      PictureDir = pictureDir
      Template = template }

let toolPaths = TransformSlides.discoverToolPaths ()

let pptFigurePaths: TransformSlides.PptFigurePaths =
    { TempDir = paths.TempDir
      FigDir = paths.PptFigSrcDir
      PptAssetsDir = paths.PptAssetsDir }

let mermaidPaths: TransformSlides.MermaidPaths =
    { FigSrcDir = paths.FigSrcDir
      AssetsDir = paths.AssetsDir }

let presentationPaths: TransformSlides.PresentationPaths =
    { TempDir = paths.TempDir
      PictureDir = paths.PictureDir
      AssetsDir = paths.AssetsDir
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
        "Rebuild"
        "Default"
    ]

let projectSourceFiles =
    !! "src/**/*.fs"
    ++ "src/**/*.fsproj"
    |> Seq.map Path.GetFullPath
    |> Seq.distinct
    |> Seq.toArray






//------------------------------------------------------------------------------
// ------------ Check prerequisites and ensure directories exist ---------------
// -----------------------------------------------------------------------------

let ensureDir (p: string) =
    Directory.CreateDirectory(p) |> ignore

let checkBinariesExist (toolPaths: TransformSlides.ToolPaths) =
    if not <| File.Exists toolPaths.MmdcCmd then
        printfn $"Mermaid-Cli mmdc not found at: {toolPaths.MmdcCmd}"
        failwithf "Please install Mermaid-Cli globally using npm: npm install -g @mermaid-js/mermaid-cli"

    if not <| File.Exists toolPaths.PandocExe then
        printfn $"Pandoc not found at: {toolPaths.PandocExe}"
        failwithf "Please install Pandoc: https://pandoc.org/installing.html"

    if toolPaths.PdfcropCmd = "" then
        failwith "pdfcrop.exe not found. Please install MiKTeX and ensure pdfcrop is available."


let setupDirs (paths: BuildPaths) =
    [
        paths.LecturesDir
        paths.FigSrcDir 
        paths.AssetsDir
        paths.PptAssetsDir
        paths.TempDir
        paths.PptFigSrcDir
        paths.TemplateDir
        paths.OutDir
        paths.SamplesDir
    ] |> List.iter (fun d -> 
        if not <| Directory.Exists d then 
            printfn "Ensuring directory exists: %s" d
            Directory.CreateDirectory d |> ignore)

let checkTemplateExists (paths: BuildPaths) =
    if not <| File.Exists paths.Template then
        failwithf "Reference PPTX template not found at: %s" paths.Template

let setupAndCheck (paths: BuildPaths) (toolPaths: TransformSlides.ToolPaths) =
    setupDirs paths
    checkBinariesExist toolPaths
    checkTemplateExists paths

let resolveTargetName (args: string[]) =
    let rec findRequested index =
        if index >= args.Length then
            None
        else
            let arg = args.[index]
            if String.Equals(arg, "--target", StringComparison.OrdinalIgnoreCase)
               || String.Equals(arg, "-t", StringComparison.OrdinalIgnoreCase) then
                if index + 1 < args.Length then Some args.[index + 1] else None
            elif arg.StartsWith("-") then
                findRequested (index + 1)
            else
                Some arg

    match findRequested 0 with
    | None -> Ok "Default"
    | Some requested ->
        match knownTargets |> List.tryFind (fun target -> String.Equals(target, requested, StringComparison.OrdinalIgnoreCase)) with
        | Some target -> Ok target
        | None ->
            Error (
                sprintf
                    "Unknown target '%s'. Available targets: %s"
                    requested
                    (knownTargets |> String.concat ", ")
            )





Target.create "Clean" (fun _ ->
    Shell.cleanDirs [ paths.OutDir; paths.TempDir ]
)

Target.create "CleanCache" (fun _ ->
    !! "assetsDir/**/generated"
    |> Seq.iter (fun dir -> 
        printfn "%s" dir)
)

Target.create "Setup" (fun _ ->
    setupAndCheck paths toolPaths
)

Target.create "BuildFiguresFromPptx" (fun _ ->
    TransformSlides.pptxFigureBuild toolPaths pptFigurePaths projectSourceFiles
)

Target.create "BuildMermaidSVGs" (fun _ ->
    TransformSlides.generateMermaidSVGs toolPaths mermaidPaths projectSourceFiles
)

Target.create "BuildPresentations" (fun _ ->
    TransformSlides.createPresentationFiles toolPaths presentationPaths projectSourceFiles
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

[<EntryPoint>]
let main args =
    try
        match resolveTargetName args with
        | Ok targetName ->
            Target.runOrDefault targetName
            0
        | Error message ->
            eprintfn "%s" message
            1
    with
    | ex ->
        eprintfn "Build failed: %s" ex.Message
        1
