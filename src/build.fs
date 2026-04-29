module Build

// FAKE build target definitions: `Setup` (tool/path checks), `BuildFiguresFromPptx`
// (PowerPoint COM figure export, Windows-only), `BuildMermaidSVGs`, `BuildPresentations`,
// `Default` (the full chain), `Rebuild`, `Clean`, `CleanCache`. The `Default` target
// chains Setup → Figures → Mermaid → Presentations. Also parses CLI flags (`--log`,
// `--savetmp`, `--debugmeta`, `--backtrace`). Invoked by `Program.main`.

open System
open System.IO
open System.IO.Compression
open Fake.Core
open Fake.IO
open Fake.Core.TargetOperators
open Fake.IO.Globbing.Operators
open AppTypes
open SlideAssetsShared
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
      ProjectFile: string
      LecturesDir: string
      SamplesDir: string
      TreeSamplesDir: string
      AssetsDir: string
      AssetCacheDir: string
      TemplateDir: string
      OutDir: string
      DistDir: string
      PublishDir: string
      PackageDir: string
      PackageAppDir: string
      PackageWorkspaceDir: string
      PackageLauncherPath: string
      PackageReadmePath: string
      DistributionZipPath: string
      TempDir: string
      PictureDir: string
      Template: string }

type StandalonePaths =
    { AppRoot: string
      WorkspaceRoot: string
      LecturesDir: string
      AssetsDir: string
      AssetCacheDir: string
      OutDir: string
      TempDir: string
      PictureDir: string
      Template: string }

let createTempDir () =
    let p = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName())
    Directory.CreateDirectory p |> ignore
    p

let private appName = "lemia"
let private packageFolderName = appName
let private launcherFileName = "Run-lemia.bat"
let private appExeName = appName + ".exe"

let private resolveStandaloneTemplatePath (appRoot: string) (workspaceRoot: string) =
    let bundledTemplate = Path.Combine(appRoot, "template", "reference.pptx")
    let workspaceTemplate = Path.Combine(workspaceRoot, "template", "reference.pptx")

    if File.Exists bundledTemplate then
        bundledTemplate
    else
        workspaceTemplate

let private resolveStandalonePaths (workspaceRoot: string) =
    let appRoot = AppContext.BaseDirectory |> Path.GetFullPath
    let workspaceRoot = Path.GetFullPath workspaceRoot

    { AppRoot = appRoot
      WorkspaceRoot = workspaceRoot
      LecturesDir = Path.Combine(workspaceRoot, "lectures")
      AssetsDir = Path.Combine(workspaceRoot, "assets")
      AssetCacheDir = Path.Combine(workspaceRoot, "assetCache")
      OutDir = Path.Combine(workspaceRoot, "out")
      TempDir = Path.Combine(workspaceRoot, "temp")
      PictureDir = Path.Combine(workspaceRoot, "treeDir")
      Template = resolveStandaloneTemplatePath appRoot workspaceRoot }

let paths =
    let repoRoot = Path.Combine(__SOURCE_DIRECTORY__, "..")
    let projectFile = Path.Combine(repoRoot, "build.fsproj")
    let lecturesDir = Path.Combine(repoRoot, "lectures")
    let samplesDir = Path.Combine(lecturesDir, "samples")
    let treeSamplesDir = Path.Combine(repoRoot, "treeSamples")
    let assetsDir = Path.Combine(repoRoot, "assets")
    let assetCacheDir = Path.Combine(repoRoot, "assetCache")
    let templateDir = Path.Combine(repoRoot, "template") 
    let outDir = Path.Combine(repoRoot, "out")
    let distDir = Path.Combine(repoRoot, "dist")
    let publishDir = Path.Combine(distDir, "publish")
    let packageDir = Path.Combine(distDir, packageFolderName)
    let packageAppDir = Path.Combine(packageDir, "app")
    let packageWorkspaceDir = Path.Combine(packageDir, "workspace")
    let packageLauncherPath = Path.Combine(packageDir, launcherFileName)
    let packageReadmePath = Path.Combine(packageDir, "README.txt")
    let distributionZipPath = Path.Combine(distDir, appName + "-win-x64.zip")
    let pictureDir = Path.Combine(repoRoot, "treeDir")
    let template = Path.Combine(templateDir, "reference.pptx")

    { RepoRoot = repoRoot
      ProjectFile = projectFile
      LecturesDir = lecturesDir
      SamplesDir = samplesDir
      TreeSamplesDir = treeSamplesDir
      AssetsDir = assetsDir
      AssetCacheDir = assetCacheDir
      TemplateDir = templateDir
      OutDir = outDir
      DistDir = distDir
      PublishDir = publishDir
      PackageDir = packageDir
      PackageAppDir = packageAppDir
      PackageWorkspaceDir = packageWorkspaceDir
      PackageLauncherPath = packageLauncherPath
      PackageReadmePath = packageReadmePath
      DistributionZipPath = distributionZipPath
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

let private pandocInstallHint () =
    match currentPlatform with
    | Windows -> "Please install Pandoc from https://pandoc.org/installing.html (Windows .msi installer)."
    | MacOS -> "Please install Pandoc with: brew install pandoc"
    | Linux -> "Please install Pandoc via your package manager (e.g. apt install pandoc) or from https://pandoc.org/installing.html"

let private mermaidInstallHint () =
    match currentPlatform with
    | Windows ->
        let npmCmd = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "npm", "npm.cmd")
        if File.Exists npmCmd then "Mermaid CLI is not installed. Run: npm install -g @mermaid-js/mermaid-cli"
        else "Node.js is not installed. Install Node.js from https://nodejs.org, then run: npm install -g @mermaid-js/mermaid-cli"
    | MacOS ->
        "Mermaid CLI is not installed. Run: brew install mermaid-cli  (or: npm install -g @mermaid-js/mermaid-cli)"
    | Linux ->
        "Mermaid CLI is not installed. Run: npm install -g @mermaid-js/mermaid-cli  (Node.js required first)"

let checkBinariesExist (toolPaths: ToolPaths) =
    if not <| File.Exists toolPaths.MmdcCmd then
        printfn $"Mermaid-Cli mmdc not found at: {toolPaths.MmdcCmd}"
        failwith (mermaidInstallHint ())

    if not <| File.Exists toolPaths.PandocExe then
        printfn $"Pandoc not found at: {toolPaths.PandocExe}"
        failwith (pandocInstallHint ())

/// PowerPoint figure export is Windows-only (drives PowerPoint via COM). On other
/// platforms this is a no-op and BuildFiguresFromPptx becomes informational.
let checkPowerPointExists () =
    if not (isWindowsPlatform ()) then
        ()
    elif not <| PptFigureRendering.isPowerPointAvailable () then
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

let private copyDirectoryContentsRecursive (sourceDir: string) (destDir: string) =
    ensureDir destDir

    Directory.GetFiles(sourceDir, "*", SearchOption.AllDirectories)
    |> Array.iter (fun sourcePath ->
        let relativePath = Path.GetRelativePath(sourceDir, sourcePath)
        let destPath = Path.Combine(destDir, relativePath)
        ensureDir (Path.GetDirectoryName destPath)
        File.Copy(sourcePath, destPath, true))

let private workspaceSubdirectories (paths: BuildPaths) =
    [
        paths.PackageWorkspaceDir
        Path.Combine(paths.PackageWorkspaceDir, "lectures")
        Path.Combine(paths.PackageWorkspaceDir, "out")
        Path.Combine(paths.PackageWorkspaceDir, "assets")
        Path.Combine(paths.PackageWorkspaceDir, "assetCache")
        Path.Combine(paths.PackageWorkspaceDir, "treeDir")
    ]

let private standaloneWorkspaceSubdirectories (paths: StandalonePaths) =
    [
        paths.WorkspaceRoot
        paths.LecturesDir
        paths.OutDir
        paths.AssetsDir
        paths.AssetCacheDir
        paths.PictureDir
        paths.TempDir
    ]

let private standalonePptFigurePaths (paths: StandalonePaths) : PptFigurePaths =
    { PptxTempDir = paths.TempDir
      PptxLecturesDir = paths.LecturesDir
      PptxAssetsDir = paths.AssetsDir }

let private standaloneMermaidPaths (paths: StandalonePaths) : MermaidPaths =
    { MermaidTempDir = paths.TempDir
      MermaidLecturesDir = paths.LecturesDir
      MermaidAssetsDir = paths.AssetsDir }

let private standaloneImagePaths (paths: StandalonePaths) : NamedImagePaths =
    { LecturesDir = paths.LecturesDir
      AssetsDir = paths.AssetsDir }

let private standalonePresentationPaths (paths: StandalonePaths) : PresentationPaths =
    { RepoRoot = paths.WorkspaceRoot
      TempDir = paths.TempDir
      PictureDir = paths.PictureDir
      AssetsDir = paths.AssetsDir
      AssetCacheDir = paths.AssetCacheDir
      LecturesDir = paths.LecturesDir
      OutDir = paths.OutDir
      ReferenceTemplate = paths.Template }

let private distributionReadmeText =
    String.concat Environment.NewLine
        [ $"{appName} distribution"
          ""
          "Quick start"
          "-----------"
          $"1. Double-click {launcherFileName} to build the sample workspace."
          "2. Start with workspace\\lectures\\samples\\my-first-lecture.md for the annotated beginner sample."
          "3. Generated presentations are written to workspace\\out\\."
          "4. After that, explore workspace\\lectures\\samples\\showcase.md for a broader feature tour."
          ""
          "Package layout"
          "--------------"
          "- app/ contains lemia.exe and the bundled PowerPoint template"
          "- workspace/ contains your lecture sources, generated assets, caches, and output presentations"
          "- workspace\\treeDir\\ is pre-populated with sample tree images"
          ""
          "Important beginner metadata"
          "---------------------------"
          "- tree"
          "- treewidth"
          "- colwidth"
          ""
          "Useful global YAML settings"
          "--------------------------"
          "- textfontsize"
          "- lineheight"
          "- paragraphspace"
          ""
          "Most other metadata options are advanced fine-tuning." 
          ""
          "Requirements"
          "------------"
          "- Windows"
          "- Microsoft PowerPoint"
          "- Pandoc"
          "- Mermaid CLI (mmdc)"
          ""
          ".NET does not need to be installed separately for this published package."
          ""
          "For full developer documentation and source code, see the lemia repository README." ]

let private launcherText (paths: BuildPaths) =
    let appExePath = "%~dp0app\\" + appExeName

    String.concat "\r\n"
        [ "@echo off"
          "setlocal"
          "pushd \"%~dp0workspace\""
          "if \"%~1\"==\"\" ("
          $"  \"{appExePath}\" build"
          ") else ("
          "  \"" + appExePath + "\" %*"
          ")"
          "set EXITCODE=%ERRORLEVEL%"
          "popd"
          "if not \"%EXITCODE%\"==\"0\" ("
          "  echo."
          $"  echo {appName} failed with exit code %%EXITCODE%%."
          "  pause"
          ")"
          "exit /b %EXITCODE%"
          "" ]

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

let shouldDisplayHelp (args: string[]) = inArgs ["--help"; "-h"] args

let displayHelp() =
    printfn $"Usage: {appExeName} [options] [target]"
    printfn "Targets:"
    knownTargets |> List.iter (fun target -> printfn "  %s" target)
    printfn "Options:"
    printfn "  --target, -t <target>   Specify the target to run (default: Default)"
    printfn "  --lecture, -md <path>   Build only one markdown file (relative to lectures/ or absolute path)"
    printfn "  --noopen                Do not open PowerPoint when one presentation is rebuilt"
    printfn "  --testfilter, -tf <expr>  Apply test filter expression for the Test target"
    printfn "  --backtrace, -b         Show full backtrace on errors"
    printfn "  --log, -l               Print full processing log output"
    printfn "  --treedir, -td <path>   Override the tree picture directory for all presentations"
    printfn "  --savetmp, -st          Save temporary markdown files for debugging"
    printfn "  --debugmeta, -dm        Print readable per-slide metadata for slides that have metadata"
    printfn "  --help, -h              Display this help message"
    printfn ""
    printfn "Markdown vertical spacing: use standalone @@f or @@f* markers, e.g. @@0.5 or @@1.5*"
    printfn ""
    printfn "%s" Preprocess.metaDataSyntax

let private displayStandaloneHelp() =
    printfn $"Usage: {appExeName} [build|clean|extractarchive|help] [options]"
    printfn ""
    printfn "Standalone commands:"
    printfn "  build                  Build assets and presentations for the workspace (default)"
    printfn "  clean                  Clean generated out/ and temp/ directories in the workspace"
    printfn "  extractarchive         Extract a .pptx/.zip archive for inspection"
    printfn "  help                   Display this standalone help message"
    printfn ""
    printfn "Standalone options:"
    printfn "  --workspace <path>     Use the supplied workspace root instead of the current directory"
    printfn "  --src <path>           Archive path for extractarchive (relative to workspace or absolute)"
    printfn "  --dest <path>          Destination directory for extractarchive (default: ./tmp/copilot/<archive-name>)"
    printfn "  --lecture, -md <path>  Build only one markdown file (relative to lectures/ or absolute path)"
    printfn "  --log, -l              Print full processing log output"
    printfn "  --treedir, -td <path>  Override the tree picture directory for all presentations"
    printfn "  --savetmp, -st         Save temporary markdown files for debugging"
    printfn "  --debugmeta, -dm       Print readable per-slide metadata for slides that have metadata"
    printfn "  --backtrace, -b        Show full backtrace on errors"

let private tryGetStandaloneCommand (args: string[]) =
    let rec loop index =
        if index >= args.Length then
            Some "build"
        else
            let arg = args.[index]

            if equalsIgnoreCase arg "--workspace" then
                if index + 1 < args.Length then loop (index + 2) else Some "help"
            elif equalsIgnoreCase arg "--src" || equalsIgnoreCase arg "--dest" then
                if index + 1 < args.Length then loop (index + 2) else Some "help"
            elif equalsIgnoreCase arg "--treedir" || equalsIgnoreCase arg "-td" then
                if index + 1 < args.Length then loop (index + 2) else Some "help"
            elif equalsIgnoreCase arg "--lecture" || equalsIgnoreCase arg "-md" then
                if index + 1 < args.Length then loop (index + 2) else Some "help"
            elif equalsIgnoreCase arg "--testfilter" || equalsIgnoreCase arg "-tf" then
                if index + 1 < args.Length then loop (index + 2) else Some "help"
            elif arg.StartsWith("-", StringComparison.Ordinal) then
                loop (index + 1)
            elif equalsIgnoreCase arg "build" || equalsIgnoreCase arg "clean" || equalsIgnoreCase arg "extractarchive" || equalsIgnoreCase arg "help" then
                Some(arg.ToLowerInvariant())
            else
                None

    loop 0

let private tryGetPositionalArg (args: string[]) =
    let rec loop index =
        if index >= args.Length then
            None
        else
            let arg = args.[index]

            if equalsIgnoreCase arg "--workspace" || equalsIgnoreCase arg "--src" || equalsIgnoreCase arg "--dest" || equalsIgnoreCase arg "--treedir" || equalsIgnoreCase arg "-td" || equalsIgnoreCase arg "--target" || equalsIgnoreCase arg "-t" || equalsIgnoreCase arg "--testfilter" || equalsIgnoreCase arg "-tf" || equalsIgnoreCase arg "--lecture" || equalsIgnoreCase arg "-md" then
                if index + 1 < args.Length then loop (index + 2) else None
            elif arg.StartsWith("-", StringComparison.Ordinal) then
                loop (index + 1)
            else
                Some arg

    loop 0

let private isFakeInvocation (args: string[]) =
    inArgs ["--target"; "-t"] args
    || (match tryGetPositionalArg args with
        | Some arg -> knownTargets |> List.exists (fun target -> equalsIgnoreCase target arg)
        | None -> false)

let private runStandaloneBuild (paths: StandalonePaths) outputTempMd debugMeta logEnabled treeDirOverride lectureSelection =
    standaloneWorkspaceSubdirectories paths |> List.iter ensureDir

    checkBinariesExist toolPaths
    checkPowerPointExists ()

    if not (File.Exists paths.Template) then
        failwithf "Reference PPTX template not found at: %s" paths.Template

    if isWindowsPlatform () then
        SlideAssetsPpt.pptxFigureBuild (standalonePptFigurePaths paths) logEnabled assetBuildDependencies
    SlideAssetsImages.generateImageAssets (standaloneImagePaths paths) logEnabled assetBuildDependencies
    SlideAssetsMermaid.generateMermaidSVGs toolPaths (standaloneMermaidPaths paths) logEnabled (mermaidBuildDependencies toolPaths)
    TransformSlides.createPresentationFiles toolPaths (standalonePresentationPaths paths) Seq.empty outputTempMd debugMeta logEnabled treeDirOverride lectureSelection
    |> ignore

let private runStandaloneClean (paths: StandalonePaths) =
    Shell.cleanDirs [ paths.OutDir; paths.TempDir ]

let private resolveStandaloneArchivePath (workspaceRoot: string) (archivePath: string) =
    if Path.IsPathRooted archivePath then Path.GetFullPath archivePath
    else Path.GetFullPath(Path.Combine(workspaceRoot, archivePath))

let private defaultStandaloneExtractDestination (workspaceRoot: string) (archivePath: string) =
    let archiveStem = Path.GetFileNameWithoutExtension archivePath
    Path.Combine(workspaceRoot, "tmp", "copilot", archiveStem)

let private runStandaloneExtractArchive (workspaceRoot: string) (archivePath: string) (destinationPathOpt: string option) =
    let sourceArchive = resolveStandaloneArchivePath workspaceRoot archivePath

    if not (File.Exists sourceArchive) then
        failwithf "Archive not found at: %s" sourceArchive

    let destinationPath =
        destinationPathOpt
        |> Option.map (resolveStandaloneArchivePath workspaceRoot)
        |> Option.defaultValue (defaultStandaloneExtractDestination workspaceRoot sourceArchive)

    if Directory.Exists destinationPath then
        Directory.Delete(destinationPath, true)

    ensureDir (Path.GetDirectoryName destinationPath)
    ZipFile.ExtractToDirectory(sourceArchive, destinationPath)
    printfn "%s" destinationPath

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

let countFSharpLines (rootPath: string) : int64 =
    if String.IsNullOrWhiteSpace rootPath then
        invalidArg (nameof rootPath) "Root path must not be empty."

    if not (Directory.Exists rootPath) then
        invalidArg (nameof rootPath) $"Directory does not exist: {rootPath}"

    Directory.EnumerateFiles(rootPath, "*.fs", SearchOption.AllDirectories)
    |> Seq.sumBy (fun filePath ->
        File.ReadLines(filePath)
        |> Seq.length
        |> int64)

let configureTargets outputTempMd debugMeta logEnabled treeDirOverride testFilter noOpen lectureSelection =

    let solutionFile = Path.Combine(paths.RepoRoot, "build.sln")
    let testsProjectFile = Path.Combine(paths.RepoRoot, "tests", "DecaSlides.Tests", "DecaSlides.Tests.fsproj")

    Target.create "ListTargets" (fun _ ->
        knownTargets
        |> List.iter (printfn "%s")
    )

    Target.create "Restore" (fun _ ->
        let restoreTarget =
            if File.Exists solutionFile then solutionFile
            else paths.ProjectFile
        runQuiet "dotnet" $"restore \"{restoreTarget}\""
    )

    Target.create "CompileApp" (fun _ ->
        runQuiet "dotnet" $"build \"{paths.ProjectFile}\" --no-restore"
    )

    Target.create "CompileTests" (fun _ ->
        if not (File.Exists testsProjectFile) then
            failwithf "Tests project not found at: %s" testsProjectFile

        runQuiet "dotnet" $"build \"{testsProjectFile}\" --no-restore"
    )

    Target.create "Compile" ignore

    Target.create "Test" (fun _ ->
        if not (File.Exists testsProjectFile) then
            failwithf "Tests project not found at: %s" testsProjectFile

        let filterArg =
            match testFilter with
            | Some filter when not (String.IsNullOrWhiteSpace filter) -> $" --filter \"{filter}\""
            | _ -> ""

        runQuiet "dotnet" $"test \"{testsProjectFile}\" --no-build --no-restore{filterArg}"
    )

    Target.create "VerifyFast" ignore
    Target.create "Verify" ignore

    Target.create "CountLines" (fun _ ->
        let rootPath = paths.RepoRoot
        let lineCount = countFSharpLines rootPath
        printfn $"Total lines of F# code in '{rootPath}': {lineCount}"
    )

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
        if isWindowsPlatform () then
            SlideAssetsPpt.pptxFigureBuild pptFigurePaths logEnabled assetBuildDependencies
        else
            log true "PowerPoint figure export skipped — Windows-only feature."
    )

    Target.create "BuildMermaidSVGs" (fun _ ->
        SlideAssetsImages.generateImageAssets imagePaths logEnabled assetBuildDependencies
        SlideAssetsMermaid.generateMermaidSVGs toolPaths mermaidPaths logEnabled (mermaidBuildDependencies toolPaths)
    )

    Target.create "BuildPresentations" (fun _ ->
        let rebuilt =
            TransformSlides.createPresentationFiles toolPaths presentationPaths projectSourceFiles outputTempMd debugMeta logEnabled treeDirOverride lectureSelection

        // When exactly one deck rebuilt, open it for the user. On Windows we drive
        // PowerPoint via COM (preserves the existing single-instance reuse). On macOS
        // and Linux we hand off to the OS default handler (PowerPoint for Mac, Keynote,
        // LibreOffice — whichever is registered for `.pptx`). Failures to launch the
        // opener don't fail the build — the deck still exists at the logged path.
        let tryStartOpener (logEnabledForFailure: bool) (executable: string) (path: string) =
            try
                System.Diagnostics.Process.Start(executable, [| path |]) |> ignore
            with ex ->
                log logEnabledForFailure $"Could not open presentation automatically with '{executable}': {ex.Message}"

        let openRebuiltPresentation (presentation: string) =
            match currentPlatform with
            | Windows ->
                log logEnabled $"Opening rebuilt presentation in PowerPoint: {presentation}"
                PptFigureRendering.openPresentation presentation
            | MacOS ->
                log logEnabled $"Opening rebuilt presentation: {presentation}"
                tryStartOpener logEnabled "open" presentation
            | Linux ->
                log logEnabled $"Opening rebuilt presentation: {presentation}"
                tryStartOpener logEnabled "xdg-open" presentation

        if noOpen then
            log logEnabled "Skipping automatic presentation opening because --noopen was specified."
        else
            match rebuilt with
            | [| presentation |] -> openRebuiltPresentation presentation
            | _ -> ()
    )

    Target.create "PublishCliApp" (fun _ ->
        ensureDir paths.DistDir
        Shell.cleanDir paths.PublishDir
        let args = $"publish \"{paths.ProjectFile}\" -c Release -r win-x64 --self-contained true -o \"{paths.PublishDir}\""
        runQuiet "dotnet" args
    )

    Target.create "Publish" ignore

    Target.create "PrepareWorkspaceSkeleton" (fun _ ->
        ensureDir paths.PackageDir
        workspaceSubdirectories paths |> List.iter ensureDir
    )

    Target.create "WriteLaunchers" (fun _ ->
        ensureDir paths.PackageDir
        writeUtf8NoBom paths.PackageLauncherPath (launcherText paths)
        writeUtf8NoBom paths.PackageReadmePath distributionReadmeText
    )

    Target.create "AssembleDistribution" (fun _ ->
        Shell.cleanDir paths.PackageDir
        ensureDir paths.PackageAppDir
        copyDirectoryContentsRecursive paths.PublishDir paths.PackageAppDir
        let packagedTemplateDir = Path.Combine(paths.PackageAppDir, "template")
        ensureDir packagedTemplateDir
        File.Copy(paths.Template, Path.Combine(packagedTemplateDir, Path.GetFileName paths.Template), true)
        workspaceSubdirectories paths |> List.iter ensureDir
        let packagedSamplesDir = Path.Combine(paths.PackageWorkspaceDir, "lectures", "samples")
        copyDirectoryContentsRecursive paths.SamplesDir packagedSamplesDir
        copyDirectoryContentsRecursive paths.TreeSamplesDir (Path.Combine(paths.PackageWorkspaceDir, "treeDir"))
        writeUtf8NoBom paths.PackageLauncherPath (launcherText paths)
        writeUtf8NoBom paths.PackageReadmePath distributionReadmeText
    )

    Target.create "ZipDistribution" (fun _ ->
        ensureDir paths.DistDir
        if File.Exists paths.DistributionZipPath then
            File.Delete paths.DistributionZipPath

        ZipFile.CreateFromDirectory(paths.PackageDir, paths.DistributionZipPath, CompressionLevel.Optimal, true)
    )

    Target.create "Rebuild" ignore
    Target.create "Default" ignore

    "Setup" ==>
        "BuildFiguresFromPptx" ==>
        "BuildMermaidSVGs" ==>
        "BuildPresentations" ==>
        "Default"
        |> ignore

    "Restore" ==> "CompileApp" |> ignore
    "Restore" ==> "CompileTests" |> ignore
    "CompileApp" ==> "Compile" |> ignore
    "CompileTests" ==> "Compile" |> ignore
    "CompileTests" ==> "Test" |> ignore
    "Compile" ==> "VerifyFast" |> ignore
    "Test" ==> "VerifyFast" |> ignore
    "VerifyFast" ==> "Verify" |> ignore

    "Clean" ==> "Rebuild" |> ignore
    "Default" ==> "Rebuild" |> ignore

    "PublishCliApp" ==> "PrepareWorkspaceSkeleton" ==> "WriteLaunchers" ==> "AssembleDistribution" ==> "ZipDistribution" ==> "Publish" |> ignore

let main args =
    initializeContext args

    let showBacktrace = shouldShowBacktrace args
    let outputTemp = shouldSaveTempMD args
    let debugMeta = shouldDebugMeta args
    let logEnabled = shouldLog args
    let treeDirOverride = tryGetArgValue ["--treedir"; "-td"] args
    let testFilter = tryGetArgValue ["--testfilter"; "-tf"] args
    let lectureSelection = tryGetArgValue ["--lecture"; "-md"] args
    let noOpen = inArgs ["--noopen"] args
    let help = shouldDisplayHelp args

    if help then
        displayHelp()
        0
    else
        try
            match resolveTargetName args with
            | Ok targetName ->
                configureTargets outputTemp debugMeta logEnabled treeDirOverride testFilter noOpen lectureSelection
                Target.runOrDefaultWithArguments targetName
                0
            | Error message ->
                eprintfn "%s" message
                1
        with
        | ex ->
            printBuildFailure showBacktrace ex
            1

let standaloneMain args =
    let showBacktrace = shouldShowBacktrace args
    let outputTemp = shouldSaveTempMD args
    let debugMeta = shouldDebugMeta args
    let logEnabled = shouldLog args
    let archiveSource = tryGetArgValue ["--src"] args
    let archiveDestination = tryGetArgValue ["--dest"] args
    let treeDirOverride = tryGetArgValue ["--treedir"; "-td"] args
    let lectureSelection = tryGetArgValue ["--lecture"; "-md"] args
    let workspaceRoot = tryGetArgValue ["--workspace"] args |> Option.defaultValue (Directory.GetCurrentDirectory())

    try
        let standalonePaths = resolveStandalonePaths workspaceRoot

        match tryGetStandaloneCommand args with
        | Some "build" ->
            runStandaloneBuild standalonePaths outputTemp debugMeta logEnabled treeDirOverride lectureSelection
            0
        | Some "clean" ->
            runStandaloneClean standalonePaths
            0
        | Some "extractarchive" ->
            let archivePath =
                archiveSource
                |> Option.defaultWith (fun () -> failwith "Missing value for option '--src'.")

            runStandaloneExtractArchive workspaceRoot archivePath archiveDestination
            0
        | Some "help" ->
            displayStandaloneHelp ()
            0
        | Some _
        | None ->
            displayStandaloneHelp ()
            1
    with
    | ex ->
        printBuildFailure showBacktrace ex
        1

let dispatchMain (args: string[]) =
    if args.Length = 0 || isFakeInvocation args then
        main args
    else
        standaloneMain args
