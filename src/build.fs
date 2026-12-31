module Build

// FAKE build target definitions: `Setup` (tool/path checks), `BuildFiguresFromPptx`
// (PowerPoint COM figure export, Windows-only), `BuildMermaidSVGs`, `BuildPresentations`,
// `Watch` (initial build then file-watch loop), `Default` (the full chain), `Rebuild`,
// `Clean`, `CleanCache`. The `Default` target chains Setup → Figures → Mermaid →
// Presentations. Also parses CLI flags (`--log`, `--savetmp`, `--debugmeta`,
// `--backtrace`). Invoked by `Program.main`.

open System
open System.IO
open System.IO.Compression
open System.Threading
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

let knownTargets = BuildArgs.knownTargets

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

/// Strips UUID-shaped hashes from a string by replacing each match with the empty
/// string. Pandoc and PowerPoint sprinkle fresh GUIDs into the generated `.pptx`
/// XML on every build (e.g. `creationId`, `nvSpPr` ext IDs, slide-relationship
/// fingerprints), and `Preprocess` stamps a fresh `Guid.NewGuid().ToString("N")`
/// onto every `VSpace` marker, so any structural diff between two builds of the
/// same source will always look "different". `fixHashes` removes that noise so a
/// meaningful diff can be taken — used by the watch loop to detect the case
/// "exactly one slide actually changed" and jump PowerPoint to that slide.
///
/// Matches:
///  - canonical 8-4-4-4-12 hex form, optionally `{}`-braced (Pandoc/PowerPoint XML)
///  - 32-char run of hex (no separators) — `Guid.ToString("N")`, used for the
///    `VSpace` markerText.
/// Plain runs of hex shorter than 32 chars are left alone (those collide with
/// legitimate values like `srgbClr val="FFFFFF"`).
let fixHashes (input: string) : string =
    if isNull input then input
    else
        let pattern =
            @"\{?[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}\}?|[0-9a-fA-F]{32}"
        System.Text.RegularExpressions.Regex.Replace(input, pattern, "")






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
          $"1. Double-click {launcherFileName}. {appName} performs an initial build of the sample workspace"
          "   and then enters watch mode: it stays running and rebuilds any deck whose markdown"
          "   you edit, reopening the deck in PowerPoint at the slide you changed."
          "2. Start with workspace\\lectures\\samples\\my-first-lecture.md for the annotated beginner sample."
          "3. Generated presentations are written to workspace\\out\\."
          "4. After that, explore workspace\\lectures\\samples\\showcase.md for a broader feature tour."
          $"5. Press Ctrl-C in the {appName} window to exit watch mode. To do a one-shot build (no"
          $"   watch loop), run {appExeName} with --nowatch, or use `{appExeName} build` directly."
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
          "- captionfontsize  (small text strip above tables in two-column \"comparison\" slides)"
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
          "  rem No args: launch the watch loop. Edit a markdown file under workspace\\lectures and"
          "  rem the deck rebuilds and reopens automatically. Pass --nowatch (or `build`) for the"
          "  rem old one-shot behaviour."
          $"  \"{appExePath}\""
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

let inArgs = BuildArgs.inArgs

let resolveTargetName = BuildArgs.resolveTargetName

let tryGetArgValue = BuildArgs.tryGetArgValue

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
    printfn "  --target, -t <target>   Specify the target to run (default: Watch; Default with --nowatch)"
    printfn "  --nowatch               One-shot build then exit (the previous default)"
    printfn "  --lecture, -md <path>   Build only one markdown file (relative to lectures/ or absolute path)"
    printfn "  --noopen                Do not open PowerPoint when one presentation is rebuilt (also applies in Watch mode)"
    printfn "  --testfilter, -tf <expr>  Apply test filter expression for the Test target"
    printfn "  --backtrace, -b         Show full backtrace on errors"
    printfn "  --log, -l               Print full processing log output"
    printfn "  --treedir, -td <path>   Override the tree picture directory for all presentations"
    printfn "  --savetmp, -st          Save temporary markdown files for debugging"
    printfn "  --debugmeta, -dm        Print readable per-slide metadata for slides that have metadata"
    printfn "  --help, -h              Display this help message"
    printfn ""
    printfn "Watch mode (default): performs the full build once, parses every lecture markdown to seed an"
    printfn "            in-memory deck snapshot, then watches lectures/, template/, and treeDir/ for"
    printfn "            changes. On each change rebuilds stale decks and (when exactly one rebuilt and a"
    printfn "            single slide changed) reopens it in PowerPoint at the changed slide."
    printfn ""
    printfn "Markdown vertical spacing: use standalone @@f markers, e.g. @@0.5"
    printfn ""
    printfn "%s" Preprocess.metaDataSyntax

let private displayStandaloneHelp() =
    printfn $"Usage: {appExeName} [build|clean|extractarchive|compare|pictures|shrink|help] [options]"
    printfn ""
    printfn "Standalone commands:"
    printfn "  build                  Build assets and presentations for the workspace (default)"
    printfn "  clean                  Clean generated out/ and temp/ directories in the workspace"
    printfn "  extractarchive         Extract a .pptx/.zip archive for inspection"
    printfn "  compare <a> <b>        Report what changed between two versions of a .pptx, ignoring anything PowerPoint"
    printfn "                         changes by itself. Exit code: 0 no changes, 2 changes, 1 error"
    printfn "  pictures <dir> <md>... Choose a picture from <dir> for each `tree` slide that has none, and write it into"
    printfn "                         the markdown as `treepic`. Give files, or folders of .md files"
    printfn "  shrink <jpg>...        Make pictures at most 1600 pixels tall and remove photo data such as location"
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
            elif equalsIgnoreCase arg "build" || equalsIgnoreCase arg "clean" || equalsIgnoreCase arg "extractarchive" || equalsIgnoreCase arg "compare" || equalsIgnoreCase arg "pictures" || equalsIgnoreCase arg "shrink" || equalsIgnoreCase arg "help" then
                Some(arg.ToLowerInvariant())
            else
                None

    loop 0

let private isFakeInvocation = BuildArgs.isFakeInvocation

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
    TransformSlides.createPresentationFiles toolPaths (standalonePresentationPaths paths) Seq.empty outputTempMd debugMeta logEnabled treeDirOverride lectureSelection PptxFonts.emptyMeasureCache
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

    // Opens a single rebuilt deck. On Windows we drive PowerPoint via COM (preserves the
    // existing single-instance reuse). On macOS/Linux we hand off to the OS default
    // handler. Failures to launch don't fail the build — the deck still exists at the
    // logged path.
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

    let maybeOpenSingleRebuilt (rebuilt: string array) =
        if noOpen then
            log logEnabled "Skipping automatic presentation opening because --noopen was specified."
        else
            match rebuilt with
            | [| presentation |] -> openRebuiltPresentation presentation
            | _ -> ()

    Target.create "BuildPresentations" (fun _ ->
        // One-shot build: the process exits after this target, so a measurement cache
        // gives no benefit. Pass empty in, discard the returned cache.
        let rebuilt, _ =
            TransformSlides.createPresentationFiles toolPaths presentationPaths projectSourceFiles outputTempMd debugMeta logEnabled treeDirOverride lectureSelection PptxFonts.emptyMeasureCache

        maybeOpenSingleRebuilt (rebuilt |> Array.map fst)
    )

    // Re-runs the full asset + presentation pipeline. All stages are individually
    // incremental (`needsRebuild` / stamp files), so this is cheap when nothing has
    // changed. Used by Watch on each debounced file event. Returns the rebuilt
    // `(outPath, deck) array` plus the updated font-measurement cache so the watch
    // loop can thread it across rebuilds — unchanged slides then hit on every cycle.
    let runIncrementalBuild (cache: PptxFonts.MeasureCache) : (string * Deck) array * PptxFonts.MeasureCache =
        if isWindowsPlatform () then
            SlideAssetsPpt.pptxFigureBuild pptFigurePaths logEnabled assetBuildDependencies
        SlideAssetsImages.generateImageAssets imagePaths logEnabled assetBuildDependencies
        SlideAssetsMermaid.generateMermaidSVGs toolPaths mermaidPaths logEnabled (mermaidBuildDependencies toolPaths)
        TransformSlides.createPresentationFiles toolPaths presentationPaths projectSourceFiles outputTempMd debugMeta logEnabled treeDirOverride None cache

    /// Maps a logical slide number (1-based, in deck.Slides order — counts both
    /// `## header` and `# section` slides) to the 1-based slide index inside the
    /// generated `.pptx`. The output is offset by 1 when Pandoc inserts a title
    /// slide from YAML front matter.
    let logicalToOutputSlideIndex (deck: Deck) (logicalSlideNumber: int) =
        let titleOffset = if deck.HasTitleSlide then 1 else 0
        titleOffset + logicalSlideNumber

    /// If `previous` and `current` differ in exactly one ParsedSlide at the same
    /// position (and have the same length), returns that slide. Used to detect a
    /// "user just edited slide N" rebuild and jump PowerPoint there.
    let findSingleEditedSlide (previous: Deck) (current: Deck) : ParsedSlide option =
        // Stringify the slide via F#'s structural printer, then strip UUID-shaped
        // hashes — primarily the per-build `Guid.ToString("N")` markerText carried
        // by every `VSpace`, which would otherwise make every slide compare unequal.
        // Without `let rec` here, the bare `fixHashes` reference resolves to the
        // module-level string-replacing version.
        let fixHashes (slide: ParsedSlide) =
            sprintf "%A" slide |> fixHashes
        if List.length previous.Slides <> List.length current.Slides then None
        else
            let diffs =
                List.zip previous.Slides current.Slides
                |> List.choose (fun (a, b) -> if fixHashes a = fixHashes b then None else Some b)
            match diffs with
            | [ slide ] -> Some slide
            | x -> 
                printfn "Multiple slide differences detected (%d), not jumping to edited slide." (List.length x); None

    let watchExtensions =
        Set.ofList [ ".md"; ".mmd"; ".pptx"; ".png"; ".jpg"; ".jpeg"; ".svg" ]

    let isWatchableExtension (path: string) =
        let ext = (Path.GetExtension path).ToLowerInvariant()
        watchExtensions.Contains ext

    let isOutputLockedMessage (message: string) =
        not (String.IsNullOrEmpty message) && message.ToLowerInvariant().Contains("locked")

    let isFileLocked (path: string) =
        try
            use _stream = File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None)
            false
        with
        | :? IOException -> true
        | _ -> false

    /// Polls `out/` for any locked .pptx and waits up to `timeoutSeconds` for them to
    /// release. Returns true if everything is unlocked, false if the timeout elapsed.
    let waitForOutputUnlock (timeoutSeconds: float) =
        let outDir = paths.OutDir

        let lockedFiles () =
            if not (Directory.Exists outDir) then []
            else
                Directory.GetFiles(outDir, "*.pptx", SearchOption.AllDirectories)
                |> Array.filter isFileLocked
                |> Array.toList

        let started = DateTime.UtcNow
        let rec loop announced =
            let locked = lockedFiles ()
            if List.isEmpty locked then
                true
            elif (DateTime.UtcNow - started).TotalSeconds >= timeoutSeconds then
                false
            else
                let displayList = locked |> List.map Path.GetFileName |> String.concat ", "
                if not announced then
                    log true $"Waiting for PowerPoint to release: {displayList} (close the deck to continue)"
                Thread.Sleep 1000
                loop true

        loop false

    /// Single rebuild attempt with one retry if the failure looks like a PowerPoint lock.
    /// Cache is threaded in/out so the watch loop can keep it across cycles.
    let tryRebuildOnce (cache: PptxFonts.MeasureCache) : (string * Deck) array * PptxFonts.MeasureCache =
        try
            runIncrementalBuild cache
        with ex when isOutputLockedMessage ex.Message ->
            if waitForOutputUnlock 30.0 then
                runIncrementalBuild cache
            else
                log true "Output still locked after 30s; will retry on next change."
                [||], cache

    let watchReport (msg: string) = log true msg

    /// Capture+close on Windows. On other platforms PowerPoint isn't COM-driven, so
    /// nothing to capture; macOS uses the `viewProps.xml` round-trip + OS opener for now.
    let captureAndCloseOpenInOutDir () : (string * int) list =
        if isWindowsPlatform () then
            try PptFigureRendering.captureAndCloseOpenPresentationsUnder watchReport paths.OutDir
            with ex ->
                watchReport $"Could not query PowerPoint for open presentations: {ex.Message}"
                []
        else
            []

    let normalizeFullPath (p: string) =
        try Path.GetFullPath(p).ToLowerInvariant()
        with _ -> p.ToLowerInvariant()

    /// Reopens the captured presentations at their saved slides, then ensures the
    /// single rebuilt deck is open (in case it wasn't previously open). When
    /// `editedSlideOverride` is `Some (path, slideIndex)`, that slide replaces the
    /// captured slide for the matching deck (and is used for the open of the single
    /// rebuilt deck if it wasn't already in the captured set). On macOS/Linux the
    /// captured list is empty and we just shell-open the rebuilt deck.
    let restoreAndOpenRebuilt
        (captured: (string * int) list)
        (rebuilt: string array)
        (editedSlideOverride: (string * int) option)
        =
        if noOpen then
            log logEnabled "Skipping automatic presentation opening because --noopen was specified."
        else
            let overrideKey =
                editedSlideOverride
                |> Option.map (fun (p, _) -> normalizeFullPath p)
            let overrideSlideFor (key: string) =
                match editedSlideOverride with
                | Some (overridePath, slideIndex) when normalizeFullPath overridePath = key ->
                    Some slideIndex
                | _ -> None

            let reopenedKeys = System.Collections.Generic.HashSet<string>()

            for (path, capturedSlide) in captured do
                if isWindowsPlatform () then
                    try
                        let key = normalizeFullPath path
                        let slideToUse =
                            overrideSlideFor key |> Option.defaultValue capturedSlide
                        PptFigureRendering.openPresentationAtSlide watchReport path (Some slideToUse)
                        reopenedKeys.Add key |> ignore
                    with ex ->
                        watchReport $"Could not reopen {path}: {ex.Message}"

            match rebuilt with
            | [| presentation |] ->
                let key = normalizeFullPath presentation
                if not (reopenedKeys.Contains key) then
                    match overrideSlideFor key with
                    | Some slideIndex when isWindowsPlatform () ->
                        try
                            PptFigureRendering.openPresentationAtSlide watchReport presentation (Some slideIndex)
                        with ex ->
                            watchReport $"Could not open {presentation} at slide {slideIndex}: {ex.Message}"
                            openRebuiltPresentation presentation
                    | _ ->
                        openRebuiltPresentation presentation
            | _ -> ()

    let enterWatchLoop () =
        let watchDirs =
            [ paths.LecturesDir
              paths.TemplateDir
              paths.PictureDir ]
            |> List.filter Directory.Exists

        // Parse every lecture markdown once at startup so the *first* file edit can be
        // diffed against this snapshot — without it, the first single-slide edit after
        // startup looks like "no previous state" and we don't jump PowerPoint to it.
        let initialDeckSnapshot =
            try TransformSlides.preloadDeckSnapshots presentationPaths
            with ex ->
                log true $"Watch: deck preload failed ({ex.Message}); first single-edit detection may be skipped."
                Map.empty

        if not (Map.isEmpty initialDeckSnapshot) then
            log true (sprintf "Watch: preloaded %d lecture deck(s) for change detection." (Map.count initialDeckSnapshot))

        if List.isEmpty watchDirs then
            log true "Watch: no directories to watch (lectures/, template/, treeDir/ all missing)."
        else
            log true (sprintf "Watch: monitoring %s. Press Ctrl-C to stop." (String.concat ", " watchDirs))

            use cts = new CancellationTokenSource()
            Console.CancelKeyPress.Add(fun e ->
                e.Cancel <- true
                cts.Cancel())

            let stateLock = obj()
            let mutable hasPending = false
            let mutable lastEventTick = DateTime.UtcNow

            let onEvent (path: string) =
                if isWatchableExtension path then
                    lock stateLock (fun () ->
                        hasPending <- true
                        lastEventTick <- DateTime.UtcNow)

            let watchers =
                watchDirs
                |> List.map (fun dir ->
                    let w = new FileSystemWatcher(dir)
                    w.IncludeSubdirectories <- true
                    w.NotifyFilter <- NotifyFilters.LastWrite ||| NotifyFilters.FileName ||| NotifyFilters.Size
                    w.Changed.Add(fun e -> onEvent e.FullPath)
                    w.Created.Add(fun e -> onEvent e.FullPath)
                    w.Renamed.Add(fun e -> onEvent e.FullPath)
                    w.Deleted.Add(fun e -> onEvent e.FullPath)
                    w.EnableRaisingEvents <- true
                    w)

            let debounceMs = 250.0

            // Drains the cross-thread event signal: returns true once the debounce
            // window has elapsed since the last event, and clears `hasPending`.
            let shouldTrigger () =
                lock stateLock (fun () ->
                    if not hasPending then false
                    elif (DateTime.UtcNow - lastEventTick).TotalMilliseconds >= debounceMs then
                        hasPending <- false
                        true
                    else false)

            // One iteration: try to rebuild and reopen, returning the next
            // domain state. On exception, leave state unchanged.
            let runOneCycle (lastOpenedDeck: Map<string, Deck>) (measureCache: PptxFonts.MeasureCache) =
                try
                    // On Windows, ask PowerPoint which decks under out/ are open
                    // and on which slide; close them so the rebuild can proceed
                    // without lock contention.
                    let captured = captureAndCloseOpenInOutDir ()
                    let rebuilt, newCache = tryRebuildOnce measureCache

                    let editedSlideOverride =
                        match rebuilt with
                        | [| (path, newDeck) |]  ->
                            match Map.tryFind (normalizeFullPath path) lastOpenedDeck with
                            | Some oldDeck ->
                                findSingleEditedSlide oldDeck newDeck
                                |> Option.map (fun slide ->
                                    let outputIndex = logicalToOutputSlideIndex newDeck slide.SlideNumber
                                    watchReport (sprintf "Watch: detected single edit on logical slide %d → output slide %d" slide.SlideNumber outputIndex)
                                    path, outputIndex)
                            | _ -> None
                        | _ -> None

                    let rebuiltPaths = rebuilt |> Array.map fst
                    restoreAndOpenRebuilt captured rebuiltPaths editedSlideOverride

                    // Update the deck snapshot only if exactly one was rebuilt;
                    // other cases leave it so the next single-deck rebuild still
                    // has something to diff.
                    let nextLastOpened =
                        match rebuilt with
                        | [| (path, deck) |] -> Map.add (normalizeFullPath path) deck lastOpenedDeck
                        | _ -> lastOpenedDeck

                    nextLastOpened, newCache
                with ex ->
                    eprintfn "Build failed: %s" ex.Message
                    lastOpenedDeck, measureCache

            // Main loop: tail-recursive so the per-iteration domain state
            // (`lastOpenedDeck`, `measureCache`) lives in parameters, not mutables.
            // Cross-thread debounce signal (`hasPending`, `lastEventTick`) stays
            // mutable — that's its job.
            let rec loop (lastOpenedDeck: Map<string, Deck>) (measureCache: PptxFonts.MeasureCache) =
                if cts.IsCancellationRequested then ()
                else
                    Thread.Sleep 100
                    if not (shouldTrigger ()) then
                        loop lastOpenedDeck measureCache
                    else
                        let nextLastOpened, nextCache = runOneCycle lastOpenedDeck measureCache
                        loop nextLastOpened nextCache

            try
                loop initialDeckSnapshot PptxFonts.emptyMeasureCache
            finally
                watchers |> List.iter (fun w -> w.Dispose())

    Target.create "Watch" (fun _ -> enterWatchLoop ())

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

    "BuildPresentations" ==> "Watch" |> ignore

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
        | Some "compare" ->
            Console.OutputEncoding <- System.Text.Encoding.UTF8
            match args |> Array.skipWhile (fun arg -> not (equalsIgnoreCase arg "compare")) with
            | [| _; before; after |] ->
                match DeckCompare.compareDecks (DeckContent.readDeck before) (DeckContent.readDeck after) with
                | changes when changes.IsEmpty ->
                    printfn "No changes."
                    0
                | changes ->
                    DeckCompare.report changes |> List.iter (printfn "%s")
                    2
            | _ -> failwith "Give two files: compare <before.pptx> <after.pptx>"
        | Some "pictures" ->
            match args |> Array.skipWhile (fun arg -> not (equalsIgnoreCase arg "pictures")) |> Array.toList with
            | _ :: pictureDir :: (_ :: _ as sources) ->
                let mdPaths =
                    sources
                    |> List.collect (fun source ->
                        if Directory.Exists source then
                            Directory.GetFiles(source, "*.md", SearchOption.AllDirectories) |> Array.sort |> Array.toList
                        else
                            [ source ])

                TreePictures.assignPictures pictureDir mdPaths
                |> TreePictures.report pictureDir
                |> List.iter (printfn "%s")
                0
            | _ -> failwith "Give a picture folder and some markdown: pictures <dir> <file.md or folder>..."
        | Some "shrink" ->
            for path in args |> Array.skipWhile (fun arg -> not (equalsIgnoreCase arg "shrink")) |> Array.skip 1 do
                if SlideImageRendering.shrinkPicture 1600 path then
                    printfn $"{Path.GetFileName path}: made smaller, without photo data"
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
