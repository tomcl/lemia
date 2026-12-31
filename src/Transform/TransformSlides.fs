module TransformSlides

// Top-level orchestration of the build pipeline: dependency tracking via stamp files,
// per-deck rebuild decisions, asset generation (Mermaid/PowerPoint figures/named images),
// Pandoc invocation, and the full PPTX post-processing chain (footer → math → tables →
// align → quality detect → user-spacing markers → image insertion → code blocks → font
// sizing → assert → slide tags and shape ids → zip → validate). Driven by `Build`.

open System
open System.IO
open System.IO.Compression
open AppTypes
open DeckQualityDetect
open DeckQualityHelpers
open SlideAssetsShared
open TransformSlideHelpers
open Utilities
open ErrorHandling
open System.Diagnostics

let printAlways = log true

let private normalizeMarkdownSelection (lecturesDir: string) (selection: string) =
    let baseSelection = selection.Trim()
    let rawCandidates =
        if Path.HasExtension baseSelection then
            [ baseSelection ]
        else
            [ baseSelection + ".md"; baseSelection ]

    let fullCandidates =
        rawCandidates
        |> List.map (fun candidate ->
            if Path.IsPathRooted candidate then
                Path.GetFullPath candidate
            else
                Path.GetFullPath (Path.Combine(lecturesDir, candidate)))

    let selectedPath =
        fullCandidates
        |> List.tryFind File.Exists
        |> Option.defaultWith (fun () ->
            let searched = fullCandidates |> String.concat "; "
            failwithf "Selected markdown file was not found. Tried: %s" searched)

    let relativeToLectures = Path.GetRelativePath(lecturesDir, selectedPath)
    let isOutsideLectures =
        relativeToLectures = ".."
        || relativeToLectures.StartsWith(".." + string Path.DirectorySeparatorChar, StringComparison.Ordinal)
        || relativeToLectures.StartsWith(".." + string Path.AltDirectorySeparatorChar, StringComparison.Ordinal)
        || Path.IsPathRooted relativeToLectures

    if isOutsideLectures then
        failwithf "Selected markdown file must be inside lectures directory: %s" lecturesDir

    selectedPath


/// PowerPoint persists the active slide and zoom/scroll position inside
/// `ppt/viewProps.xml`. Capturing the file from the existing `.pptx` before Pandoc
/// regenerates it (and restoring it into the new package before zipping) makes the
/// next PowerPoint open land on the slide the user was last viewing. If the slide
/// IDs have changed (added/removed slides), PowerPoint falls back to slide 1.
let private viewPropsEntry = "ppt/viewProps.xml"

let private capturePreservedViewPropsXml (outPptx: string) : string option =
    if not (File.Exists outPptx) then
        None
    else
        try
            use zip = ZipFile.OpenRead outPptx
            zip.Entries
            |> Seq.tryFind (fun entry -> entry.FullName = viewPropsEntry)
            |> Option.map (fun entry ->
                use stream = entry.Open()
                use reader = new StreamReader(stream)
                reader.ReadToEnd())
        with _ ->
            None

let private writePreservedViewPropsXml (xml: string) (unzipDir: string) =
    let target = Path.Combine(unzipDir, "ppt", "viewProps.xml")
    let parent = Path.GetDirectoryName target
    if Directory.Exists parent then
        File.WriteAllText(target, xml)


/// Recognized platform suffixes for lecture filename overrides.
/// `<base>-windows.md` builds only on Windows; `<base>-macos.md` only on macOS (or Linux).
/// When both `<base>.md` and `<base>-<currentPlatform>.md` are present, the suffixed file
/// replaces the base on that platform. Output files are always named after `<base>` (the
/// suffix is stripped) so generated `.pptx` paths and onboarding doc links stay stable.
let private platformSuffixes : (string * Platform) list =
    [ "-windows", Windows
      "-macos", MacOS ]

let private tryGetPlatformSuffix (mdPath: string) : (string * Platform) option =
    let stem = Path.GetFileNameWithoutExtension mdPath
    platformSuffixes
    |> List.tryFind (fun (suffix, _) -> stem.EndsWith(suffix, StringComparison.Ordinal))

let private stripPlatformSuffixFromStem (stem: string) =
    match platformSuffixes |> List.tryFind (fun (suffix, _) -> stem.EndsWith(suffix, StringComparison.Ordinal)) with
    | Some (suffix, _) -> stem.Substring(0, stem.Length - suffix.Length)
    | None -> stem

/// Drops platform-mismatched lecture sources and applies override semantics: a base
/// `<dir>/<stem>.md` is suppressed when `<dir>/<stem>-<currentPlatform>.md` is also present.
let private filterPlatformVariants (mdFiles: string array) : string array =
    let normalizePath (path: string) =
        Path.GetFullPath(path).ToLowerInvariant()

    let overriddenStems =
        mdFiles
        |> Array.choose (fun md ->
            match tryGetPlatformSuffix md with
            | Some (_, plat) when plat = currentPlatform ->
                let dir = Path.GetDirectoryName md
                let stem = stripPlatformSuffixFromStem (Path.GetFileNameWithoutExtension md)
                Some (normalizePath (Path.Combine(dir, stem + ".md")))
            | _ -> None)
        |> Set.ofArray

    mdFiles
    |> Array.filter (fun md ->
        match tryGetPlatformSuffix md with
        | Some (_, plat) -> plat = currentPlatform
        | None -> not (overriddenStems.Contains (normalizePath md)))


/// Per-platform candidate paths for the Pandoc binary, in priority order.
/// PATH is consulted as a final fallback by `tryResolveToolPath`.
let private pandocCandidates () =
    match currentPlatform with
    | Windows ->
        let localAppData = Environment.GetFolderPath Environment.SpecialFolder.LocalApplicationData
        let programFiles = Environment.GetFolderPath Environment.SpecialFolder.ProgramFiles
        [ Path.Combine(localAppData, "Pandoc", "pandoc.exe")
          Path.Combine(programFiles, "Pandoc", "pandoc.exe") ]
    | MacOS ->
        [ "/opt/homebrew/bin/pandoc"
          "/usr/local/bin/pandoc"
          "/usr/bin/pandoc" ]
    | Linux ->
        [ "/usr/local/bin/pandoc"
          "/usr/bin/pandoc" ]

/// Per-platform candidate paths for the Mermaid CLI binary.
let private mmdcCandidates () =
    match currentPlatform with
    | Windows ->
        let appData = Environment.GetFolderPath Environment.SpecialFolder.ApplicationData
        [ Path.Combine(appData, "npm", "mmdc.cmd")
          Path.Combine(appData, "npm", "mmdc.ps1") ]
    | MacOS ->
        [ "/opt/homebrew/bin/mmdc"
          "/usr/local/bin/mmdc" ]
    | Linux ->
        [ "/usr/local/bin/mmdc"
          "/usr/bin/mmdc" ]

/// Per-platform candidate browser executables for Mermaid CLI / Puppeteer.
/// On macOS/Linux we prefer a system-installed Chrome/Chromium over Puppeteer's
/// bundled browser because first-run downloads can be blocked or revision-pinned.
let private mermaidBrowserCandidates () =
    match currentPlatform with
    | Windows ->
        [ ]
    | MacOS ->
        [ "/Applications/Chromium.app/Contents/MacOS/Chromium"
          "/Applications/Google Chrome.app/Contents/MacOS/Google Chrome"
          "/opt/homebrew/bin/chromium"
          "/opt/homebrew/bin/chromium-browser"
          "/opt/homebrew/bin/google-chrome"
          "/usr/local/bin/chromium"
          "/usr/local/bin/chromium-browser"
          "/usr/local/bin/google-chrome" ]
    | Linux ->
        [ "/usr/bin/chromium"
          "/usr/bin/chromium-browser"
          "/usr/bin/google-chrome"
          "/usr/bin/google-chrome-stable"
          "/usr/local/bin/chromium"
          "/usr/local/bin/chromium-browser"
          "/usr/local/bin/google-chrome"
          "/usr/local/bin/google-chrome-stable" ]

let private discoverMermaidBrowserPath () =
    let pathExecutableCandidates =
        [ "chromium"; "chromium-browser"; "google-chrome"; "google-chrome-stable" ]

    Environment.GetEnvironmentVariable "PUPPETEER_EXECUTABLE_PATH"
    |> Option.ofObj
    |> Option.filter (String.IsNullOrWhiteSpace >> not)
    |> Option.orElseWith (fun () ->
        mermaidBrowserCandidates ()
        |> List.tryFind File.Exists)
    |> Option.orElseWith (fun () ->
        pathExecutableCandidates
        |> List.tryPick tryFindOnPath)

/// Discovers the installation paths for Pandoc and Mermaid CLI on the current
/// (or forced) platform. The returned record may contain paths that do not exist;
/// `checkBinariesExist` validates them and produces platform-aware install hints.
/// Honours `DECASLIDES_PANDOC` and `DECASLIDES_MMDC` env vars as escape hatches.
let discoverToolPaths () =
    let resolved overrideName candidates pathExecutable =
        tryResolveToolPath overrideName candidates pathExecutable
        |> Option.defaultValue (
            // No hit anywhere — fall back to the first candidate so error messages
            // point at the canonical install location for this platform.
            match candidates with
            | first :: _ -> first
            | [] -> pathExecutable)

    { PandocExe = resolved "DECASLIDES_PANDOC" (pandocCandidates ()) "pandoc"
      MmdcCmd = resolved "DECASLIDES_MMDC" (mmdcCandidates ()) "mmdc"
      MermaidBrowserExe = discoverMermaidBrowserPath () }

/// Rebuilds one markdown presentation when its inputs, assets, or tree-image directory have changed.
/// `measureCache` is threaded in/out so that watch-mode rebuilds reuse text-placeholder
/// measurements from prior builds; for unchanged slides this turns the autosize stage into
/// near-zero work.
let rebuildOnePresentation
    (sharedDependencies: seq<string>)
    (toolPaths: ToolPaths)
    (paths: PresentationPaths)
    (outputTempMd: bool)
    (debugMeta: bool)
    (logEnabled: bool)
    (treeDirOverride: string option)
    ((state, measureCache, rebuilt): BuildState * PptxFonts.MeasureCache * (string * Deck) list)
    (md: string) : Result<BuildState * PptxFonts.MeasureCache * (string * Deck) list, PresentationBuildError> =

    try
        let print = log logEnabled

        let slideImagePaths: PptxEditing.SlideImagePaths =
            { PictureDir = paths.PictureDir
              TreeCacheDir = Path.Combine(paths.AssetCacheDir, "tree-images") }

        let relMd = relToLectures paths.LecturesDir md
        let relDir = Path.GetDirectoryName relMd
        // Strip any `-windows`/`-macos` platform suffix so a platform-variant source like
        // `showcase-macos.md` produces the stable output name `showcase.pptx`.
        let name = stripPlatformSuffixFromStem (Path.GetFileNameWithoutExtension md)

        let getSubDir path =
            if String.IsNullOrWhiteSpace relDir then path
            else Path.Combine(path, relDir)
            |> fun dir -> ensureDir dir; dir

        let outSubdir = getSubDir paths.OutDir
        let tempSubdir = getSubDir paths.TempDir
        let cacheSubdir = getSubDir (Path.Combine(paths.AssetCacheDir, "presentation"))

        let outPptx = Path.Combine(outSubdir, name + ".pptx")
        let outDebugMd = Path.Combine(outSubdir, name + "tmp" + ".md")
        let tempMd = Path.Combine(tempSubdir, name + ".md")
        let pandocJson = Path.Combine(tempSubdir, name + ".json")

        let lectureAssetDir = assetDirFor paths.AssetsDir paths.LecturesDir md
        let sharedAssetDir = sharedAssetDirFor paths.AssetsDir paths.LecturesDir md
        let mermaidAssetPaths: Preprocess.MermaidAssetPaths =
            { AssetDir = lectureAssetDir
              SharedAssetDir = Some sharedAssetDir
              AssetCacheDir = Path.Combine(paths.AssetCacheDir, "mermaid") }

        // Pandoc's --resource-path separator is `;` on Windows and `:` elsewhere.
        // Use Path.PathSeparator so the string parses correctly on both.
        let allAssetPaths =
            [ Path.GetDirectoryName md; lectureAssetDir; sharedAssetDir ]
            |> String.concat (string Path.PathSeparator)

        let lectureAssetFiles = getFilesRecursive lectureAssetDir
        let sharedAssetFiles = getFilesRecursive sharedAssetDir
        let effectivePictureDir = effectiveTreePictureDir paths treeDirOverride md
        let treePictureFiles = getFilesRecursive effectivePictureDir

        let inputs =
            Seq.concat
                [
                    [| md; paths.ReferenceTemplate |]
                    lectureAssetFiles
                    sharedAssetFiles
                    treePictureFiles
                    sharedDependencies |> Seq.toArray
                ]

        let validateMd mdPath =
            validateMarkdownAssets paths mdPath
            mdPath

        let templateGeometry = PptxHelpers.tryReadTemplateLayoutGeometry paths.ReferenceTemplate

        let runMermaid cmd args =
            let psi = ProcessStartInfo()
            psi.FileName <- cmd
            psi.Arguments <- args
            psi.UseShellExecute <- false
            psi.RedirectStandardOutput <- true
            psi.RedirectStandardError <- true
            psi.CreateNoWindow <- true

            match toolPaths.MermaidBrowserExe with
            | Some browser when equalsIgnoreCase cmd toolPaths.MmdcCmd && String.IsNullOrWhiteSpace (Environment.GetEnvironmentVariable "PUPPETEER_EXECUTABLE_PATH") ->
                psi.EnvironmentVariables.["PUPPETEER_EXECUTABLE_PATH"] <- browser
            | _ -> ()

            use p = new Process()
            p.StartInfo <- psi

            p.Start() |> ignore

            let stdout = p.StandardOutput.ReadToEnd()
            let stderr = p.StandardError.ReadToEnd()

            p.WaitForExit()

            if p.ExitCode <> 0 then
                let output =
                    [ stdout; stderr ]
                    |> List.filter (String.IsNullOrWhiteSpace >> not)
                    |> String.concat Environment.NewLine

                let browserHint =
                    match toolPaths.MermaidBrowserExe with
                    | Some browser when equalsIgnoreCase cmd toolPaths.MmdcCmd -> $"Using PUPPETEER_EXECUTABLE_PATH={browser}"
                    | None when equalsIgnoreCase cmd toolPaths.MmdcCmd && isMacOSPlatform () ->
                        "No Chrome/Chromium executable was auto-detected. Install Chromium (brew install --cask chromium) or set PUPPETEER_EXECUTABLE_PATH."
                    | _ -> ""

                let details =
                    [ output; browserHint ]
                    |> List.filter (String.IsNullOrWhiteSpace >> not)
                    |> String.concat Environment.NewLine

                match details with
                | "" -> raiseStandardErrorSystemMessage ExternalToolError $"Command failed with exit code {p.ExitCode}: {cmd} {args}"
                | text -> raiseStandardError ExternalToolError (Some text) $"Command failed with exit code {p.ExitCode}: {cmd} {args}{Environment.NewLine}{text}"

        let preprocessMd mdPath =
            Preprocess.preprocessMarkdown runMermaid toolPaths.MmdcCmd mermaidAssetPaths templateGeometry mdPath

        let logPreprocess parseOutput =
            parseOutput.Deck.AssetSummaries
            |> List.iter (fun (assetType, count) ->
                if count > 0 then
                    print $"  {assetType}: {count} processed")

            if debugMeta then
                printMetaDebugging relMd parseOutput.Deck

            parseOutput

        let addPictureFiles parseOutput =
            let pictureFiles =
                if parseOutput.Deck.Slides |> List.exists (fun slide -> slide.SlideMeta |> Option.exists (fun slideMeta -> slideMeta.Tree.IsSome)) then
                    SlideImageRendering.PictureProcessing.getPortraitFilesInDir effectivePictureDir
                else
                    [||]

            parseOutput, pictureFiles

        let writeTempMarkdown (parseOutput, pictureFiles) =
            ensureDir (Path.GetDirectoryName tempMd)
            writeUtf8NoBom tempMd parseOutput.Markdown

            if outputTempMd then
                writeUtf8NoBom outDebugMd parseOutput.Markdown
            elif File.Exists outDebugMd then
                File.Delete outDebugMd

            parseOutput, pictureFiles

        let runPandoc (parseOutput, pictureFiles) =
            ensureFileIsUnlockedOrFail outPptx
            PptxEditing.deleteStaleExpandedPptxDirs outPptx

            let args =
                $""" "{tempMd}" -o "{outPptx}" --reference-doc="{paths.ReferenceTemplate}" --resource-path="{allAssetPaths}" """

            run toolPaths.PandocExe args
            // what Pandoc read, to check against what it put on the slides
            run toolPaths.PandocExe $""" "{tempMd}" -t json -o "{pandocJson}" """

            parseOutput, pictureFiles, PptxHelpers.unzipPptx outPptx None

        if needsRebuild outPptx inputs then
            printAlways $"Presentation: {relMd}"

            // Capture the user's last-viewed slide / zoom state before Pandoc overwrites
            // the existing pptx; restored just before re-zipping so the next PowerPoint
            // open lands on the same slide.
            let preservedViewProps = capturePreservedViewPropsXml outPptx

            let srcData, pictureFiles, unzipDir =
                md
                |> validateMd
                |> preprocessMd
                |> logPreprocess
                |> addPictureFiles
                |> writeTempMarkdown
                |> runPandoc

            try
                // The measurement cache is threaded around the pipeline rather than
                // through each `|>` stage: only `applyFontSizesInAllSlides` reads/writes it.
                let mutable updatedCache = measureCache

                { SourceData = srcData
                  UnzipDir = unzipDir
                  Log = logEnabled
                  AdjustedSlides = Set.empty
                  SlideImageState = state }
                |> PptxMath.wrapTableMathForPowerPointInAllSlides
                |> PptxFooter.applyDeckFooterInAllSlides
                |> PptxFooter.applySlideNumberPrefixInAllSlides
                |> PptxTables.fixAllOverlappingTablePlaceholders
                |> PptxAlign.alignImagesWithAdjacentTextInAllSlides
                |> DeckQualityDetect.checkAndResolveOutputSlideMetadata (Some relMd)
                |> MissingText.failIfContentIsMissing relMd (File.ReadAllText pandocJson)
                |> PptxFlow.prepareStackedSlidesInAllSlides
                |> DeckQualityCorrect.replaceUserSpacingMarkersInAllSlides
                |> PptxLayout.applyTargetBoundsInAllSlides
                |> PptxEditing.addSlideImagesInPlace slideImagePaths pictureFiles outPptx
                |> PptxCodeBlocks.applyCodeBlocksInAllSlides
                |> (fun s ->
                    let s', newCache = DeckQualityCorrect.applyFontSizesInAllSlides measureCache s
                    updatedCache <- newCache
                    s')
                |> DeckQualityCorrect.assertNoUnreplacedUserSpacingMarkers
                |> PptxIdentity.identifySlidesAndShapes
                |> (fun state ->
                    preservedViewProps |> Option.iter (fun xml -> writePreservedViewPropsXml xml state.UnzipDir)
                    PptxEditing.zipPptx outPptx state.UnzipDir
                    PptxEditing.validatePptx outPptx
                    state.SlideImageState, updatedCache, (outPptx, srcData.Deck) :: rebuilt)
                |> Ok
            with _ ->
                PptxEditing.discardExpandedPptx unzipDir
                PptxEditing.deleteStaleExpandedPptxDirs outPptx
                reraise ()
        else
            print $"Presentation up-to-date: {relMd}"
            Ok (state, measureCache, rebuilt)
    with
    | PresentationBuilderException builderError -> Error builderError
    | ex -> Error (UnknownError ex.Message)


/// Builds stale presentation files from markdown sources.
/// Inputs:
/// - `paths.PictureDir` provides portrait images for later slide-image post-processing.
/// - `paths.AssetsDir` contains lecture assets and the shared generated Mermaid PNG cache.
/// - `paths.LecturesDir` is scanned for source `.md` files.
/// - `paths.OutDir` receives generated `.pptx` files and intermediate markdown snapshots.
/// - `paths.TempDir` receives preprocessed temporary markdown files.
/// - `paths.ReferenceTemplate` is passed to Pandoc as the reference document.
/// - `toolPaths.MmdcCmd` and `toolPaths.PandocExe` are used during preprocessing and PPTX generation.
/// - `sharedDependencies` invalidate presentation outputs when newer.
/// Output:
/// - for each stale markdown file, writes a preprocessed temp markdown file and a corresponding `.pptx` in `paths.OutDir`.
/// - returns the rebuilt presentation paths.
let createPresentationFiles
    (toolPaths: ToolPaths)
    (paths: PresentationPaths)
    (sharedDependencies: seq<string>)
    (outputTempMd: bool)
    (debugMeta: bool)
    (logEnabled: bool)
    (treeDirOverride: string option)
    (lectureSelection: string option)
    (initialMeasureCache: PptxFonts.MeasureCache)
    : (string * Deck) array * PptxFonts.MeasureCache
    =
    validateAssetCollisions paths.LecturesDir

    let mdFiles =
        match lectureSelection with
        | Some selection when not (String.IsNullOrWhiteSpace selection) ->
            [| normalizeMarkdownSelection paths.LecturesDir selection |]
        | _ ->
            Directory.GetFiles(paths.LecturesDir, "*.md", SearchOption.AllDirectories)
            |> filterPlatformVariants

    let rebuild =
        rebuildOnePresentation
            (sharedDependencies: seq<string>)
            (toolPaths: ToolPaths)
            (paths: PresentationPaths)
            (outputTempMd: bool)
            (debugMeta: bool)
            (logEnabled: bool)
            (treeDirOverride: string option)

    let rebuilt, finalCache =
        (Ok (BuildState.empty, initialMeasureCache, []), mdFiles)
        ||> Array.fold (fun state md -> state |> Result.bind (fun slideState -> rebuild slideState md))
        |> function
            | Ok (_, cache, rebuilt) -> rebuilt, cache
            | Error error ->
                error
                |> getUserErrorMessage
                |> Option.iter (printfn "%s")
                failwithf "%s" (getSystemErrorMessage error)
    printAlways "presentation build complete."
    rebuilt |> List.rev |> List.toArray, finalCache

/// Parses every lecture markdown under `paths.LecturesDir` into a `Deck`, without running
/// mermaid rendering or Pandoc-markdown emission, and returns a Map keyed by the
/// normalised output `.pptx` path. Used by the Watch target on startup to seed the
/// last-opened-deck snapshot — this lets the *first* file edit after startup detect a
/// single-slide change and reopen PowerPoint at that slide. Failures on individual
/// markdown files are swallowed (the file probably has a syntax error and will be
/// rebuilt from scratch on its next event), so a single bad deck doesn't block startup.
let preloadDeckSnapshots (paths: PresentationPaths) : Map<string, Deck> =
    let templateGeometry = PptxHelpers.tryReadTemplateLayoutGeometry paths.ReferenceTemplate

    let outPathFor (md: string) =
        let relMd = relToLectures paths.LecturesDir md
        let relDir = Path.GetDirectoryName relMd
        let name = stripPlatformSuffixFromStem (Path.GetFileNameWithoutExtension md)
        let outSubdir =
            if String.IsNullOrWhiteSpace relDir then paths.OutDir
            else Path.Combine(paths.OutDir, relDir)
        Path.Combine(outSubdir, name + ".pptx")

    let normalizeOutPath (p: string) =
        try Path.GetFullPath(p).ToLowerInvariant()
        with _ -> p.ToLowerInvariant()

    if not (Directory.Exists paths.LecturesDir) then
        Map.empty
    else
        Directory.GetFiles(paths.LecturesDir, "*.md", SearchOption.AllDirectories)
        |> filterPlatformVariants
        |> Array.choose (fun md ->
            try
                let src = Preprocess.readMarkdown md
                let yaml = Preprocess.extractYaml src
                let sourceData =
                    src
                    |> Preprocess.parseMarkdown
                    |> Preprocess.collectBlocks
                    |> Preprocess.buildDeck templateGeometry md yaml
                Some (normalizeOutPath (outPathFor md), sourceData.Deck)
            with _ -> None)
        |> Map.ofArray
