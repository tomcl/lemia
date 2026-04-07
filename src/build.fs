open System
open System.IO
open Fake.Core
open Fake.IO
open Fake.Core.TargetOperators
open Fake.IO.Globbing.Operators
open Preprocess
open TransformSlides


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


/// The reference PPTX template should be located at "template/reference.pptx" relative to the repo root. 
/// This is used as the basis for all generated presentations, ensuring consistent styling and formatting.
let template = Path.Combine(templateDir, "reference.pptx")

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

let checkBinariesExist() =
    if not <| File.Exists mmdcCmd then
        printfn $"Mermaid-Cli mmdc not found at: {mmdcCmd}"
        failwithf "Please install Mermaid-Cli globally using npm: npm install -g @mermaid-js/mermaid-cli"

    if not <| File.Exists pandocExe then
        printfn $"Pandoc not found at: {pandocExe}"
        failwithf "Please install Pandoc: https://pandoc.org/installing.html"

    if pdfcropCmd = "" then
        failwith "pdfcrop.exe not found. Please install MiKTeX and ensure pdfcrop is available."


let setupDirs() =
    [
        lecturesDir
        figSrcDir 
        assetsDir
        pptAssetsDir
        tempDir
        pptFigSrcDir
        templateDir
        outDir
        samplesDir
    ] |> List.iter (fun d -> 
        if not <| Directory.Exists d then 
            printfn "Ensuring directory exists: %s" d
            Directory.CreateDirectory d |> ignore)

let checkTemplateExists() =
    if not <| File.Exists template then
        failwithf "Reference PPTX template not found at: %s" template

let setupAndCheck() =
    setupDirs()
    checkBinariesExist()
    checkTemplateExists()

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
    Shell.cleanDirs [ outDir; tempDir ]
)

Target.create "CleanCache" (fun _ ->
    !! "assetsDir/**/generated"
    |> Seq.iter (fun dir -> 
        printfn "%s" dir)
)

Target.create "Setup" (fun _ ->
    setupAndCheck()
)

Target.create "BuildFiguresFromPptx" (fun _ ->
    pptxFigureBuild projectSourceFiles pptFigSrcDir pptAssetsDir
)

Target.create "BuildMermaidSVGs" (fun _ ->
    generateMermaidSVGs figSrcDir assetsDir projectSourceFiles
)

Target.create "BuildPresentations" (fun _ ->
    createPresentationFiles pictureDir assetsDir lecturesDir outDir template projectSourceFiles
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
