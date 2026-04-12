module TransformSlides

open System
open System.IO
open BuildTypes
open Utilities

/// Paths to externally installed tools used by the slide transformation pipeline.
type ToolPaths =
    { PandocExe: string
      MmdcCmd: string }

/// Paths used when exporting `.pptx` figure sources into PNG assets.
type PptFigurePaths =
    { TempDir: string
      LecturesDir: string
      AssetsDir: string }

/// Paths used when generating Mermaid diagram assets.
type MermaidPaths =
    { TempDir: string
      LecturesDir: string
      AssetsDir: string }

type NamedImagePaths =
    { LecturesDir: string
      AssetsDir: string }

/// Paths used when converting lecture markdown sources into presentations.
type PresentationPaths =
    { TempDir: string
      PictureDir: string
      AssetsDir: string
      AssetCacheDir: string
      LecturesDir: string
      OutDir: string
      ReferenceTemplate: string }

exception MissingAssetException of string

/// Discovers the expected installation paths for Pandoc and Mermaid CLI.
/// The returned record may contain paths that do not exist; callers are expected to validate them.
let discoverToolPaths () =
    let localAppData =
        Environment.GetFolderPath Environment.SpecialFolder.LocalApplicationData

    let npmPath =
        Environment.GetFolderPath Environment.SpecialFolder.ApplicationData
        |> fun p -> Path.Combine(p, "npm")

    let pandocPath =
        Path.Combine(localAppData, "Pandoc")

    { PandocExe = Path.Combine(pandocPath, "pandoc.exe")
      MmdcCmd = Path.Combine(npmPath, "mmdc.cmd") }


//------------------------------------------------------------------------------
// ---------------------- PowerPoint figure asset pipeline ---------------------
// ----------------------------------------------------------------------------

/// Returns the path to `path` relative to the `lectures` root.
let private relToLectures (lecturesDir: string) (path: string) =
    Path.GetRelativePath(lecturesDir, path)

/// Returns the derived asset directory for a source file under `lectures`.
let private assetDirFor (assetsDir: string) (lecturesDir: string) (path: string) =
    relToLectures lecturesDir path
    |> getRelativeDerivedDirectoryPath
    |> combineRootAndRelativePath assetsDir

/// Returns the deterministic asset path corresponding to a source file under `lectures`.
let private assetPathFor (assetsDir: string) (lecturesDir: string) (path: string) =
    relToLectures lecturesDir path
    |> combineRootAndRelativePath assetsDir

/// Returns the lecture-local source directory derived from the markdown file stem.
let private srcDirFor (paths: PresentationPaths) (mdPath: string) =
    relToLectures paths.LecturesDir mdPath
    |> getRelativeDerivedDirectoryPath
    |> combineRootAndRelativePath paths.LecturesDir

/// Returns the shared asset directory that mirrors the markdown file's containing directory.
let private sharedAssetDirFor (assetsDir: string) (lecturesDir: string) (mdPath: string) =
    relToLectures lecturesDir mdPath
    |> Path.GetDirectoryName
    |> combineRootAndRelativePath assetsDir

/// Returns the shared source directory that contains the markdown file.
let private sharedSrcDirFor (paths: PresentationPaths) (mdPath: string) =
    relToLectures paths.LecturesDir mdPath
    |> Path.GetDirectoryName
    |> combineRootAndRelativePath paths.LecturesDir

let private tryResolveUnder (baseDir: string) (localPath: string) =
    let fullPath = Path.GetFullPath(Path.Combine(baseDir, localPath))
    let root = Path.GetFullPath baseDir
    let rootSep = root.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + string Path.DirectorySeparatorChar

    if startsWithIgnoreCase rootSep fullPath then
        Some fullPath
    else
        None

let private collisionKey (path: string) =
    let ext = Path.GetExtension path
    let stem = Path.GetFileNameWithoutExtension path

    if equalsIgnoreCase ext ".png" || equalsIgnoreCase ext ".mmd" then
        Some("asset file", stem)
    elif equalsIgnoreCase ext ".md" || equalsIgnoreCase ext ".pptx" then
        Some("derived directory", stem)
    else
        None

/// Fails when multiple source files in the same directory map to the same asset name or derived asset directory.
let private validateAssetCollisions (lecturesDir: string) =
    Directory.GetFiles(lecturesDir, "*", SearchOption.AllDirectories)
    |> Array.choose (fun path ->
        collisionKey path
        |> Option.map (fun (kind, stem) -> Path.GetDirectoryName path, kind, stem, path))
    |> Array.groupBy (fun (dir, kind, stem, _) -> dir.ToLowerInvariant(), kind, stem.ToLowerInvariant())
    |> Array.tryPick (fun (_, entries: (string * string * string * string) array) ->
        if entries.Length <= 1 then
            None
        else
            let dir, kind, stem, _ = entries.[0]
            let files = entries |> Array.map (fun (_, _, _, path) -> collapseParentSegmentsForDisplay path)

            Some(
                sprintf
                    "Asset source collision in %s: multiple files map to the same %s '%s'.%s%s"
                    (collapseParentSegmentsForDisplay dir)
                    kind
                    stem
                    Environment.NewLine
                    (files |> String.concat Environment.NewLine)
            )
    )
    |> function
        | Some message -> failwith message
        | None -> ()

/// Resolves a local markdown image reference to the asset path expected for `mdPath`.
let private tryResolveRef (paths: PresentationPaths) (refText: string) (mdPath: string) =
    match Preprocess.tryGetLocalImageReferencePath refText with
    | None -> Ok None
    | Some localPath when Path.IsPathRooted localPath ->
        Ok(Some(Path.GetFullPath localPath))
    | Some localPath ->
        let assetDir = assetDirFor paths.AssetsDir paths.LecturesDir mdPath
        let sharedAssetDir = sharedAssetDirFor paths.AssetsDir paths.LecturesDir mdPath

        match tryResolveUnder assetDir localPath, tryResolveUnder sharedAssetDir localPath with
        | Some localAsset, Some sharedAsset when File.Exists localAsset ->
            Ok(Some localAsset)
        | Some _, Some sharedAsset when File.Exists sharedAsset ->
            Ok(Some sharedAsset)
        | Some localAsset, Some _ ->
            Ok(Some localAsset)
        | _ ->
            Error "The relative reference escapes the lecture-local and shared asset directories."

let private tryGetPptxSource (srcDir: string) (refPath: string) =
    let refDir = Path.GetDirectoryName refPath
    let refFile = Path.GetFileName refPath

    if String.IsNullOrWhiteSpace refDir
       || not (startsWithIgnoreCase "slide_" refFile)
       || not (equalsIgnoreCase (Path.GetExtension refFile) ".png") then
        None
    else
        let pptDir = Path.GetFileName refDir

        if String.IsNullOrWhiteSpace pptDir || not (pptDir.EndsWith("_", StringComparison.Ordinal)) then
            None
        else
            let pptStem = pptDir.Substring(0, pptDir.Length - 1)
            let parentDir = Path.GetDirectoryName refDir
            let relPptx =
                if String.IsNullOrWhiteSpace parentDir then
                    pptStem + ".pptx"
                else
                    Path.Combine(parentDir, pptStem + ".pptx")

            Some(Path.Combine(srcDir, relPptx))

let private guessRefs (paths: PresentationPaths) (refPath: string) (mdPath: string) =
    let assetDir = assetDirFor paths.AssetsDir paths.LecturesDir mdPath
    let sharedAssetDir = sharedAssetDirFor paths.AssetsDir paths.LecturesDir mdPath
    let srcDir = srcDirFor paths mdPath
    let sharedSrcDir = sharedSrcDirFor paths mdPath
    let name = Path.GetFileName refPath
    let stem = Path.GetFileNameWithoutExtension refPath

    let containsIgnoreCase (needle: string) (haystack: string) =
        haystack.IndexOf(needle, StringComparison.OrdinalIgnoreCase) >= 0

    let matchesRef (path: string) =
        let candName = Path.GetFileName path
        let candStem = Path.GetFileNameWithoutExtension path

        equalsIgnoreCase candName name
        || equalsIgnoreCase candStem stem
        || containsIgnoreCase stem candName

    let slashPath (path: string) =
        path.Replace('\\', '/')

    let assetRefs =
        if Directory.Exists assetDir then
            Directory.GetFiles(assetDir, "*", SearchOption.AllDirectories)
            |> Array.choose (fun path ->
                if matchesRef path then
                    Some(Path.GetRelativePath(assetDir, path) |> slashPath)
                else
                    None)
        else
            [||]

    let sharedAssetRefs =
        if Directory.Exists sharedAssetDir then
            Directory.GetFiles(sharedAssetDir, "*", SearchOption.AllDirectories)
            |> Array.choose (fun path ->
                if matchesRef path then
                    Some(Path.GetRelativePath(sharedAssetDir, path) |> slashPath)
                else
                    None)
        else
            [||]

    let srcRefs =
        if Directory.Exists srcDir then
            Directory.GetFiles(srcDir, "*", SearchOption.AllDirectories)
            |> Array.choose (fun path ->
                if matchesRef path then
                    let relSrc = Path.GetRelativePath(srcDir, path)

                    match Path.GetExtension path with
                    | ext when equalsIgnoreCase ext ".mmd"
                               || equalsIgnoreCase ext ".png" ->
                        Some(Path.ChangeExtension(relSrc, ".png") |> slashPath)
                    | ext when equalsIgnoreCase ext ".pptx" ->
                        let refLeaf = Path.GetFileName refPath
                        let derivedDir = Path.GetFileNameWithoutExtension relSrc |> getDerivedDirectoryName
                        let parentDir = Path.GetDirectoryName relSrc
                        let relDir =
                            if String.IsNullOrWhiteSpace parentDir then derivedDir
                            else Path.Combine(parentDir, derivedDir)
                        Some(Path.Combine(relDir, refLeaf) |> slashPath)
                    | _ ->
                        None
                else
                    None)
        else
            [||]

    let sharedSrcRefs =
        if Directory.Exists sharedSrcDir then
            Directory.GetFiles(sharedSrcDir, "*", SearchOption.AllDirectories)
            |> Array.choose (fun path ->
                if matchesRef path then
                    let relSrc = Path.GetRelativePath(sharedSrcDir, path)

                    match Path.GetExtension path with
                    | ext when equalsIgnoreCase ext ".mmd"
                               || equalsIgnoreCase ext ".png" ->
                        Some(Path.ChangeExtension(relSrc, ".png") |> slashPath)
                    | ext when equalsIgnoreCase ext ".pptx" ->
                        let refLeaf = Path.GetFileName refPath
                        let derivedDir = Path.GetFileNameWithoutExtension relSrc |> getDerivedDirectoryName
                        let parentDir = Path.GetDirectoryName relSrc
                        let relDir =
                            if String.IsNullOrWhiteSpace parentDir then derivedDir
                            else Path.Combine(parentDir, derivedDir)
                        Some(Path.Combine(relDir, refLeaf) |> slashPath)
                    | _ ->
                        None
                else
                    None)
        else
            [||]

    [| assetRefs; sharedAssetRefs; srcRefs; sharedSrcRefs |]
    |> Array.concat
    |> Array.distinct
    |> Array.truncate 5
    |> Array.toList

/// Formats a user-facing missing-asset error for a markdown image reference.
let private missingAssetMessage (paths: PresentationPaths) (refText: string) (mdPath: string) =
    let assetDir = assetDirFor paths.AssetsDir paths.LecturesDir mdPath
    let sharedAssetDir = sharedAssetDirFor paths.AssetsDir paths.LecturesDir mdPath
    let srcDir = srcDirFor paths mdPath
    let sharedSrcDir = sharedSrcDirFor paths mdPath
    let refText = refText.Trim()
    let display = collapseParentSegmentsForDisplay

    let heading =
        [
            "Missing asset referenced from markdown."
            $"  Markdown file: {display mdPath}"
            $"  Reference: {refText}"
        ]

    let body =
        match tryResolveRef paths refText mdPath with
        | Error reason ->
            [
                $"  This reference is invalid: {reason}"
                $"  Relative asset references for this markdown file must resolve under one of:"
                $"    - {display assetDir}"
                $"    - {display sharedAssetDir}"
            ]
        | Ok None ->
            [ "  This reference is not a local file path that the build can validate." ]
        | Ok(Some expectedPath) when File.Exists expectedPath ->
            [ $"  Asset exists at: {display expectedPath}" ]
        | Ok(Some expectedPath) ->
            let localRef = Preprocess.tryGetLocalImageReferencePath refText
            let expectedSources =
                match localRef with
                | Some localPath when not (Path.IsPathRooted localPath) ->
                    let sourcePng = Path.Combine(srcDir, localPath)
                    let sourceMermaid = Path.ChangeExtension(sourcePng, ".mmd")
                    let pptxSource = tryGetPptxSource srcDir localPath
                    let sharedSourcePng = Path.Combine(sharedSrcDir, localPath)
                    let sharedSourceMermaid = Path.ChangeExtension(sharedSourcePng, ".mmd")
                    let sharedPptxSource = tryGetPptxSource sharedSrcDir localPath
                    let sharedAssetPath = Path.Combine(sharedAssetDir, localPath)

                    [
                        $"  Expected generated asset: {display expectedPath}"
                        $"  Shared fallback asset: {display sharedAssetPath}"
                        $"  This would normally come from one of these source locations:"
                        $"    - lecture-local PNG: {display sourcePng}"
                        $"    - lecture-local Mermaid: {display sourceMermaid}"
                    ]
                    @
                    (match pptxSource with
                     | Some candidate -> [ $"    - lecture-local PowerPoint: {display candidate}" ]
                     | None -> [])
                    @
                    [
                        $"    - shared PNG: {display sharedSourcePng}"
                        $"    - shared Mermaid: {display sharedSourceMermaid}"
                    ]
                    @
                    (match sharedPptxSource with
                     | Some candidate -> [ $"    - shared PowerPoint: {display candidate}" ]
                     | None -> [])
                | Some localPath ->
                    [
                        $"  This is an absolute local file path, and it does not exist: {display expectedPath}"
                    ]
                | None ->
                    [ $"  Expected generated asset: {display expectedPath}" ]

            let guesses =
                match localRef with
                | Some localPath when not (Path.IsPathRooted localPath) ->
                    guessRefs paths localPath mdPath
                | _ ->
                    []

            if List.isEmpty guesses then
                expectedSources
            else
                expectedSources
                @ ("  Closest matching references:" :: (guesses |> List.map (fun guess -> $"    - {guess}")))

    String.concat Environment.NewLine (heading @ body)

/// Validates local markdown image references before Pandoc runs.
let private validateMarkdownAssets (paths: PresentationPaths) (mdPath: string) =
    let parsed =
        File.ReadAllText mdPath
        |> Preprocess.parseMarkdown

    parsed
    |> Preprocess.getMarkdownImageReferences
    |> List.iter (fun refText ->
        match tryResolveRef paths refText mdPath with
        | Ok None ->
            ()
        | Ok(Some resolvedPath) when File.Exists resolvedPath ->
            ()
        | _ ->
            eprintfn "%s" (missingAssetMessage paths refText mdPath)
            raise (MissingAssetException "Missing asset"))

// Rebuilds the PNG figure set for a single source PowerPoint file when the output stamp is stale.
/// Output is written under the corresponding derived directory in `paths.AssetsDir` using `paths.TempDir` as a working area.
let buildPptFigures (paths: PptFigurePaths) (sharedDependencies: seq<string>) (pptxPath: string) =
    let relPptx = relToLectures paths.LecturesDir pptxPath
    let outDir = assetDirFor paths.AssetsDir paths.LecturesDir pptxPath
    let stampPath = Path.Combine(outDir, ".buildstamp")
    let inputs = Seq.append [ pptxPath ] sharedDependencies

    if not (needsRebuild stampPath inputs) then
        printfn "PowerPoint figures up-to-date: %s" relPptx
    else
        cleanDir outDir

        let workDir =
            relPptx
            |> getRelativeDerivedDirectoryPath
            |> combineRootAndRelativePath paths.TempDir

        cleanDir workDir

        let renderPaths: PptFigureRendering.FigureRenderPaths =
            { PptxPath = pptxPath
              WorkDir = workDir
              OutDir = outDir }

        printfn "Exporting PowerPoint to PNG: %s" relPptx
        PptFigureRendering.exportTrimmedSlides PptFigureRendering.defaultRenderOptions renderPaths

        writeStampFile stampPath

/// Returns all `.pptx` files under the lectures directory, or an empty array if it does not exist.
let pptxFiles (lecturesDir: string) =
    if Directory.Exists lecturesDir then
        Directory.GetFiles(lecturesDir, "*.pptx", SearchOption.AllDirectories)
    else
        [||]

/// Scans `paths.LecturesDir` for `.pptx` files and exports stale ones to PNG assets under the matching derived directory in `paths.AssetsDir`.
let pptxFigureBuild (paths: PptFigurePaths) (sharedDependencies: seq<string>) =
    for pptx in pptxFiles paths.LecturesDir do
        buildPptFigures paths sharedDependencies pptx

    printfn "PowerPoint figure build complete."


//------------------------------------------------------------------------------
// ------------------------ Mermaid asset pipeline -----------------------------
// ----------------------------------------------------------------------------

/// Scans `paths.LecturesDir` for Mermaid `.mmd` files and generates corresponding cropped PNGs under `paths.AssetsDir`.
/// Inputs:
/// - `toolPaths.MmdcCmd` is the Mermaid CLI executable.
/// - `sharedDependencies` invalidate generated PNGs when newer.
/// Output:
/// - for each source file `x.mmd`, writes or refreshes the matching `x.png` under `paths.AssetsDir`.
let generateMermaidSVGs (toolPaths: ToolPaths) (paths: MermaidPaths) (sharedDependencies: seq<string>) =
    validateAssetCollisions paths.LecturesDir

    let mmdFiles =
        Directory.GetFiles(paths.LecturesDir, "*.mmd", SearchOption.AllDirectories)

    let mmdToAssetPath (mmd: string) =
        let rel = relToLectures paths.LecturesDir mmd
        Path.ChangeExtension(Path.Combine(paths.AssetsDir, rel), ".png")

    let mmdToTempPath (mmd: string) =
        let rel = relToLectures paths.LecturesDir mmd
        Path.ChangeExtension(Path.Combine(paths.TempDir, rel), ".png")

    printfn "Found %d Mermaid files to process." mmdFiles.Length

    for mmd in mmdFiles do
        let outPng = mmdToAssetPath mmd
        let tempPng = mmdToTempPath mmd
        let inputs = Seq.append [ mmd ] sharedDependencies

        if needsRebuild outPng inputs then
            ensureDir (Path.GetDirectoryName outPng)
            ensureDir (Path.GetDirectoryName tempPng)
            let args = sprintf "-i \"%s\" -o \"%s\" -e png -s 3" mmd tempPng
            run toolPaths.MmdcCmd args
            PptFigureRendering.cropWhiteMarginsToPng PptFigureRendering.defaultRenderOptions tempPng outPng
        else
            printfn "Mermaid up-to-date: %s" (relToLectures paths.LecturesDir mmd)

let generateImageAssets (paths: NamedImagePaths) (sharedDependencies: seq<string>) =
    validateAssetCollisions paths.LecturesDir

    let pngFiles =
        Directory.GetFiles(paths.LecturesDir, "*.png", SearchOption.AllDirectories)

    printfn "Found %d source PNG files to process." pngFiles.Length

    for inputPng in pngFiles do
        let rel = relToLectures paths.LecturesDir inputPng
        let outPng = assetPathFor paths.AssetsDir paths.LecturesDir inputPng
        let inputs = Seq.append [ inputPng ] sharedDependencies

        if needsRebuild outPng inputs then
            ensureDir (Path.GetDirectoryName outPng)
            PptFigureRendering.cropWhiteMarginsToPng PptFigureRendering.defaultRenderOptions inputPng outPng
        else
            printfn "Image asset up-to-date: %s" rel

type private OutputSlideInfo =
    { SlideNumber: int
      TitleText: string option }

let private normalizeTitleText (text: string) =
    text
        .Replace("\u2018", "'")
        .Replace("\u2019", "'")
        .Replace("\u201C", "\"")
        .Replace("\u201D", "\"")
        .Replace("\u2013", "-")
        .Replace("\u2014", "-")
        .Replace("\u2026", "...")
        .Replace("\u00A0", " ")
        .Split([| ' '; '\t'; '\r'; '\n' |], StringSplitOptions.RemoveEmptyEntries)
    |> String.concat " "

let private tryGetOutputSlideTitleText (slidePath: string) =
    let slideDoc = System.Xml.Linq.XDocument.Load slidePath
    let titleTypes = set [ "title"; "ctrTitle"; "subTitle" ]

    PptxHelpers.slideShapeElements (set [ "sp" ]) slideDoc
    |> Seq.tryPick (fun shape ->
        match PptxHelpers.tryGetPlaceholderInfo shape with
        | Some ph when ph.Type |> Option.exists titleTypes.Contains ->
            let text =
                shape.Descendants(PptxHelpers.xname PptxHelpers.aNs "t")
                |> Seq.map _.Value
                |> String.concat " "
                |> normalizeTitleText

            if String.IsNullOrWhiteSpace text then None else Some text
        | _ ->
            None)

let private getOutputSlides (unzipDir: string) =
    let slidesDir = Path.Combine(unzipDir, "ppt", "slides")

    if Directory.Exists slidesDir then
        Directory.GetFiles(slidesDir, "slide*.xml", SearchOption.TopDirectoryOnly)
        |> Array.choose (fun path ->
            let name = Path.GetFileNameWithoutExtension path

            if startsWithIgnoreCase "slide" name then
                let suffix = name.Substring("slide".Length)

                match Int32.TryParse suffix with
                | true, slideNumber when slideNumber > 0 ->
                    Some
                        { SlideNumber = slideNumber
                          TitleText = tryGetOutputSlideTitleText path }
                | _ ->
                    None
            else
                None)
        |> Array.sortBy _.SlideNumber
        |> Array.toList
    else
        []

let rec private takeLeadingUntitledLogicalSlides acc (remaining: (int * SlidePosition) list) =
    match remaining with
    | (_, (pos: SlidePosition)) as slide :: rest when pos.TitleText.IsNone ->
        takeLeadingUntitledLogicalSlides (slide :: acc) rest
    | _ ->
        List.rev acc, remaining

let private tryFindMatchingTitledOutputSlide (expectedTitle: string) (slides: OutputSlideInfo list) =
    let expectedTitle = normalizeTitleText expectedTitle

    let rec loop skipped remaining =
        match remaining with
        | [] ->
            None
        | slide :: rest ->
            match slide.TitleText with
            | Some title when normalizeTitleText title = expectedTitle ->
                Some(List.rev skipped, slide, rest)
            | _ ->
                loop (slide :: skipped) rest

    loop [] slides

let private trimInitialOutputSlidesForLogicalDeck (logicalSlides: (int * SlidePosition) list) (outputSlides: OutputSlideInfo list) =
    let leadingSectionSlides, restLogical = takeLeadingUntitledLogicalSlides [] logicalSlides
    let sectionCount = leadingSectionSlides.Length

    match restLogical with
    | [] ->
        if outputSlides.Length <= sectionCount then
            outputSlides
        else
            outputSlides |> List.skip (outputSlides.Length - sectionCount)
    | (_, pos) :: _ ->
        let nextTitle =
            pos.TitleText
            |> Option.defaultWith (fun () -> failwith "Expected titled logical slide after leading section slides.")

        match tryFindMatchingTitledOutputSlide nextTitle outputSlides with
        | None ->
            outputSlides
        | Some(skipped, matched, restOutput) ->
            if skipped.Length < sectionCount then
                failwithf "Could not map %d section slide(s) before titled slide '%s'." sectionCount nextTitle

            let keptSkipped =
                skipped
                |> List.skip (skipped.Length - sectionCount)

            keptSkipped @ (matched :: restOutput)

let private resolveLogicalSlidesToOutputSlides (slidePositions: (int * SlidePosition) list) (outputSlides: OutputSlideInfo list) : (int * int) list =
    let failMapping fmt =
        Printf.ksprintf failwith fmt

    let rec loop sectionsBefore (remainingLogical: (int * SlidePosition) list) (remainingOutput: OutputSlideInfo list) acc =
        match remainingLogical with
        | [] ->
            List.rev acc
        | (_, (pos: SlidePosition)) :: _ when pos.TitleText.IsNone ->
            let sectionSlides, restLogical = takeLeadingUntitledLogicalSlides [] remainingLogical
            let sectionCount = sectionSlides.Length

            let chosenSlides, nextOutput =
                match restLogical with
                | [] ->
                    let untitledOutput = remainingOutput |> List.filter (fun slide -> slide.TitleText.IsNone)

                    if untitledOutput.Length < sectionCount then
                        failMapping "Could not map %d section slide(s) at end of deck." sectionCount

                    untitledOutput |> List.skip (untitledOutput.Length - sectionCount), []
                | (_, nextPos) :: _ ->
                    let nextTitle = nextPos.TitleText |> Option.defaultWith (fun () -> failMapping "Expected titled slide after section slides.")

                    match tryFindMatchingTitledOutputSlide nextTitle remainingOutput with
                    | None ->
                        failMapping "Could not find output slide with title '%s'." nextTitle
                    | Some(skipped, matched, restOutput) ->
                        if skipped.Length < sectionCount then
                            failMapping "Could not map %d section slide(s) before titled slide '%s'." sectionCount nextTitle

                        skipped |> List.skip (skipped.Length - sectionCount), matched :: restOutput

            let mappedSections =
                (sectionSlides, chosenSlides)
                ||> List.mapi2 (fun index (logicalSlide, pos) outputSlide ->
                    let outputPosition: SlidePosition =
                        { SectionslidesBefore = sectionsBefore
                          + index
                          TitleText = outputSlide.TitleText }

                    if outputPosition.SectionslidesBefore <> pos.SectionslidesBefore then
                        failMapping "Section slide mapping mismatch for logical slide %d." logicalSlide

                    logicalSlide, outputSlide.SlideNumber)

            loop (sectionsBefore + sectionCount) restLogical nextOutput (List.rev mappedSections @ acc)
        | (logicalSlide, (pos: SlidePosition)) :: restLogical ->
            let title = pos.TitleText |> Option.defaultWith (fun () -> failMapping "Expected titled logical slide %d." logicalSlide)

            match tryFindMatchingTitledOutputSlide title remainingOutput with
            | None ->
                failMapping "Could not find output slide for logical slide %d with title '%s'." logicalSlide title
            | Some(skipped, matched, restOutput) ->
                if skipped |> List.exists (fun slide -> slide.TitleText.IsSome) then
                    failMapping "Unexpected titled output slide encountered before logical slide %d titled '%s'." logicalSlide title

                let outputPosition: SlidePosition =
                    { SectionslidesBefore = sectionsBefore
                      TitleText = matched.TitleText }

                let expectedTitle = pos.TitleText |> Option.map normalizeTitleText
                let actualTitle = outputPosition.TitleText |> Option.map normalizeTitleText

                if outputPosition.SectionslidesBefore <> pos.SectionslidesBefore || actualTitle <> expectedTitle then
                    failMapping "Titled slide mapping mismatch for logical slide %d. Expected title '%s'." logicalSlide title

                loop sectionsBefore restLogical restOutput ((logicalSlide, matched.SlideNumber) :: acc)

    loop 0 slidePositions outputSlides []

type private PresentationPostProcessState =
    { ParseOutput: PreprocessResult
      UnzipDir: string
      AdjustedSlides: Set<int>
      SlideImageState: SlideImageState }

let private resolveOutputSlideMetadata (res: PreprocessResult) (unzipDir: string) =
    let outputSlides = getOutputSlides unzipDir |> trimInitialOutputSlidesForLogicalDeck res.SlidePositions
    let slideNumberMap = resolveLogicalSlidesToOutputSlides res.SlidePositions outputSlides |> Map.ofList

    let resolvedSlideMetadata =
        res.SlideMetadata
        |> List.map (fun (logicalSlide, md) ->
            let outputSlide =
                slideNumberMap
                |> Map.tryFind logicalSlide
                |> Option.defaultWith (fun () -> failwithf "Could not resolve output slide for logical slide %d." logicalSlide)

            outputSlide, md)

    unzipDir, { res with SlideMetadata = resolvedSlideMetadata }

let private wrapTableMath state =
    { state with UnzipDir = PptxMath.wrapTableMathForPowerPointInAllSlides state.UnzipDir }

let private applyDeckFooter state =
    { state with UnzipDir = PptxFooter.applyDeckFooterInAllSlides state.ParseOutput.FooterText state.UnzipDir }

let private resolveSlideMetadata state =
    let unzipDir, parseOutput = resolveOutputSlideMetadata state.ParseOutput state.UnzipDir
    { state with UnzipDir = unzipDir; ParseOutput = parseOutput }

let private fixTableOverlap state =
    let overlapFix = PptxEditing.fixAllOverlappingTablePlaceholders state.UnzipDir
    { state with UnzipDir = overlapFix.UnzipDir; AdjustedSlides = overlapFix.AdjustedSlides }

let private alignImages state =
    { state with UnzipDir = PptxAlign.alignImagesWithAdjacentTextInAllSlides state.AdjustedSlides state.UnzipDir }

let private addSlideImages (slideImagePaths: PptxEditing.SlideImagePaths) (pictureFiles: string array) (pptxPath: string) state =
    let slideImageState, unzipDir =
        PptxEditing.addSlideImagesInPlace slideImagePaths pictureFiles pptxPath state.ParseOutput state.SlideImageState state.UnzipDir

    { state with UnzipDir = unzipDir; SlideImageState = slideImageState }

let private applyParagraphSpacing (pptxPath: string) state =
    { state with UnzipDir = PptxLineEditing.applyAllParagraphSpacingInPlace pptxPath state.ParseOutput.SlideMetadata state.UnzipDir }

let private printMetaDebugging (relMd: string) (slideMetadata: (int * SlideMetadata) list) =
    match slideMetadata with
    | [] ->
        ()
    | _ ->
        printfn "  metadata debug: %s" relMd
        let treeNums = 
            slideMetadata 
            |> List.choose (fun (n,smd) -> smd.Tree |> Option.map (fun _ -> n))
        printfn "    slides with trees: %A" treeNums
        slideMetadata
        |> List.filter (fun (n, smd) -> 
            match smd with 
            | {
                Tree = Some {WidthPct=None}
                ColAdjust=None
                StartIndex=None
                TableColAdjust=[]
                ParagraphVSpace=[]
                DefaultParagraphVSpace=None
                SlidePosition=_
               } -> false
            | _ -> true)
        |> List.iter (fun (slideNumber, md) ->
            let formattedMetadata =
                (SlideMetadata.getMetaDebugging md).Split([| Environment.NewLine |], StringSplitOptions.None)
                |> Array.toList
                |> String.concat (Environment.NewLine + "      ")

            printfn "    Slide %d" slideNumber
            printfn "      %s" formattedMetadata
            printfn "")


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
let createPresentationFiles (toolPaths: ToolPaths) (paths: PresentationPaths) (sharedDependencies: seq<string>) (outputTempMd: bool) (debugMeta: bool) =
    validateAssetCollisions paths.LecturesDir
    let slideImagePaths: PptxEditing.SlideImagePaths =
        { PictureDir = paths.PictureDir
          TreeCacheDir = Path.Combine(paths.AssetCacheDir, "tree-images") }

    let pictureFiles = SlideImageRendering.PictureProcessing.getPortraitFilesInDir slideImagePaths.PictureDir
    printfn $"Found {pictureFiles.Length} portrait images for slide backgrounds in {paths.PictureDir}." 
    let mdFiles = Directory.GetFiles(paths.LecturesDir, "*.md", SearchOption.AllDirectories)

    let _, rebuilt =
        ((SlideImageState.empty, []), mdFiles)
        ||> Array.fold (fun (state, rebuilt) md ->
        let relMd = relToLectures paths.LecturesDir md
        let relDir = Path.GetDirectoryName relMd
        let name = Path.GetFileNameWithoutExtension md

        let getSubDir path =
            if String.IsNullOrWhiteSpace relDir then path
            else Path.Combine(path, relDir)
            |> fun dir -> ensureDir dir; dir

        let outSubdir = getSubDir paths.OutDir
        let tempSubdir = getSubDir paths.TempDir

        let outPptx = Path.Combine(outSubdir, name + ".pptx")
        let out1md = Path.Combine(outSubdir, name + "tmp" + ".md")
        let tempMd = Path.Combine(tempSubdir, name + ".md")

        let lectureAssetDir = assetDirFor paths.AssetsDir paths.LecturesDir md
        let sharedAssetDir = sharedAssetDirFor paths.AssetsDir paths.LecturesDir md
        let mermaidAssetPaths: Preprocess.MermaidAssetPaths =
            { AssetDir = lectureAssetDir
              SharedAssetDir = Some sharedAssetDir
              AssetCacheDir = Path.Combine(paths.AssetCacheDir, "mermaid") }

        let allAssetPaths =
            [ Path.GetDirectoryName md; lectureAssetDir; sharedAssetDir ]
            |> String.concat ";"

        let lectureAssetFiles = getFilesRecursive lectureAssetDir
        let sharedAssetFiles = getFilesRecursive sharedAssetDir
        let inputs =
            Seq.concat
                [
                    [| md; paths.ReferenceTemplate |]
                    lectureAssetFiles
                    sharedAssetFiles
                    sharedDependencies |> Seq.toArray
                ]

        if needsRebuild outPptx inputs then
            // ------------Preprocess markdown to handle Mermaid and extract metadata-----------------
            validateMarkdownAssets paths md
            let parseOutput = Preprocess.preprocessMarkdownWithMermaid run toolPaths.MmdcCmd mermaidAssetPaths md
            printfn "Presentation: %s" relMd
            parseOutput.AssetSummaries
            |> List.iter (fun (assetType, count) ->
                if count > 0 then
                    printfn "  %s: %d processed" assetType count)

            if debugMeta then
                printMetaDebugging relMd parseOutput.SlideMetadata

            //printfn $"Preprocessed markdown for: {relMd} is %1000A{parseOutput.SlideMetadata}"
            // run panDoc to convert preprocessed markdown to pptx, 
            // using reference template and with resource path set to include the 
            //generated PNGs and lecture-specific assets
            ensureDir (Path.GetDirectoryName tempMd)
            writeUtf8NoBom tempMd parseOutput.Markdown
            if outputTempMd then writeUtf8NoBom out1md parseOutput.Markdown
            else if File.Exists out1md then File.Delete out1md
            ensureFileIsUnlockedOrFail outPptx
            PptxEditing.deleteStaleExpandedPptxDirs outPptx
            let args =
                $""" "{tempMd}" -o "{outPptx}" --reference-doc="{paths.ReferenceTemplate}" --resource-path="{allAssetPaths}" """ 
            run toolPaths.PandocExe args
            //----Post-processing of pptx file to add slide background images & transform placeholders---
            let unzipDir = PptxHelpers.unzipPptx outPptx None

            try

                { ParseOutput = parseOutput
                  UnzipDir = unzipDir
                  AdjustedSlides = Set.empty
                  SlideImageState = state }
                |> wrapTableMath
                |> applyDeckFooter
                |> resolveSlideMetadata
                |> fixTableOverlap
                |> alignImages
                |> addSlideImages slideImagePaths pictureFiles outPptx
                |> applyParagraphSpacing outPptx
                |> (fun state ->
                    PptxEditing.zipPptx outPptx state.UnzipDir
                    PptxEditing.validatePptx outPptx
                    state.SlideImageState, outPptx :: rebuilt)
            with _ ->
                PptxEditing.discardExpandedPptx unzipDir
                PptxEditing.deleteStaleExpandedPptxDirs outPptx
                reraise ()
        else
            printfn "Presentation up-to-date: %s" relMd

            let slideMetadata = Preprocess.getSlideMetadata md
            PptxEditing.advanceSlideImageState state slideMetadata, rebuilt)


    printfn "presentation build complete."
    rebuilt |> List.rev |> List.toArray
