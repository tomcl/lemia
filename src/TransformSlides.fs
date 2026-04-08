module TransformSlides

open System
open System.IO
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

let private getLectureRelativePath (lecturesDir: string) (path: string) =
    Path.GetRelativePath(lecturesDir, path)

let private getLectureAssetDir (assetsDir: string) (lecturesDir: string) (path: string) =
    getLectureRelativePath lecturesDir path
    |> getRelativeDerivedDirectoryPath
    |> combineRootAndRelativePath assetsDir

let private getLectureAssetPath (assetsDir: string) (lecturesDir: string) (path: string) =
    getLectureRelativePath lecturesDir path
    |> combineRootAndRelativePath assetsDir

let private getLectureSourceDir (paths: PresentationPaths) (mdPath: string) =
    getLectureRelativePath paths.LecturesDir mdPath
    |> getRelativeDerivedDirectoryPath
    |> combineRootAndRelativePath paths.LecturesDir

let private tryResolveReferencePath (paths: PresentationPaths) (reference: string) (mdPath: string) =
    match Preprocess.tryGetLocalImageReferencePath reference with
    | None -> Ok None
    | Some localPath when Path.IsPathRooted localPath ->
        Ok(Some(Path.GetFullPath localPath))
    | Some localPath ->
        let lectureAssetDir = getLectureAssetDir paths.AssetsDir paths.LecturesDir mdPath
        let fullPath = Path.GetFullPath(Path.Combine(lectureAssetDir, localPath))
        let assetRoot = Path.GetFullPath lectureAssetDir
        let assetRootWithSeparator = assetRoot.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + string Path.DirectorySeparatorChar

        if fullPath.StartsWith(assetRootWithSeparator, StringComparison.OrdinalIgnoreCase) then
            Ok(Some fullPath)
        else
            Error "The relative reference escapes the lecture asset directory."

let private tryGetPptxSourceCandidate (sourceDir: string) (referencePath: string) =
    let referenceDir = Path.GetDirectoryName referencePath
    let referenceFile = Path.GetFileName referencePath

    if String.IsNullOrWhiteSpace referenceDir
       || not (referenceFile.StartsWith("slide_", StringComparison.OrdinalIgnoreCase))
       || not (equalsCaseIgnoreCase (Path.GetExtension referenceFile) ".png") then
        None
    else
        let pptDirName = Path.GetFileName referenceDir

        if String.IsNullOrWhiteSpace pptDirName || not (pptDirName.EndsWith("_", StringComparison.Ordinal)) then
            None
        else
            let pptStem = pptDirName.Substring(0, pptDirName.Length - 1)
            let parentDir = Path.GetDirectoryName referenceDir
            let relativePptxPath =
                if String.IsNullOrWhiteSpace parentDir then
                    pptStem + ".pptx"
                else
                    Path.Combine(parentDir, pptStem + ".pptx")

            Some(Path.Combine(sourceDir, relativePptxPath))

let private getPartialReferenceGuesses (paths: PresentationPaths) (referencePath: string) (mdPath: string) =
    let lectureAssetDir = getLectureAssetDir paths.AssetsDir paths.LecturesDir mdPath
    let lectureSourceDir = getLectureSourceDir paths mdPath
    let fileName = Path.GetFileName referencePath
    let fileStem = Path.GetFileNameWithoutExtension referencePath

    let containsIgnoreCase (needle: string) (haystack: string) =
        haystack.IndexOf(needle, StringComparison.OrdinalIgnoreCase) >= 0

    let candidateAssetReferences =
        if Directory.Exists lectureAssetDir then
            Directory.GetFiles(lectureAssetDir, "*", SearchOption.AllDirectories)
            |> Array.choose (fun path ->
                let candidateFile = Path.GetFileName path
                let candidateStem = Path.GetFileNameWithoutExtension path

                if equalsCaseIgnoreCase candidateFile fileName
                   || equalsCaseIgnoreCase candidateStem fileStem
                   || containsIgnoreCase fileStem candidateFile then
                    Some(Path.GetRelativePath(lectureAssetDir, path).Replace('\\', '/'))
                else
                    None)
        else
            [||]

    let candidateSourceReferences =
        if Directory.Exists lectureSourceDir then
            Directory.GetFiles(lectureSourceDir, "*", SearchOption.AllDirectories)
            |> Array.choose (fun path ->
                let candidateFile = Path.GetFileName path
                let candidateStem = Path.GetFileNameWithoutExtension path

                if equalsCaseIgnoreCase candidateFile fileName
                   || equalsCaseIgnoreCase candidateStem fileStem
                   || containsIgnoreCase fileStem candidateFile then
                    let relativeSourcePath = Path.GetRelativePath(lectureSourceDir, path)

                    match Path.GetExtension path with
                    | ext when equalsCaseIgnoreCase ext ".mmd"
                               || equalsCaseIgnoreCase ext ".png" ->
                        Some(Path.ChangeExtension(relativeSourcePath, ".png").Replace('\\', '/'))
                    | ext when equalsCaseIgnoreCase ext ".pptx" ->
                        let referenceLeaf = Path.GetFileName referencePath
                        let derivedDir = Path.GetFileNameWithoutExtension(relativeSourcePath) |> getDerivedDirectoryName
                        let parentDir = Path.GetDirectoryName relativeSourcePath
                        let relativeDir =
                            if String.IsNullOrWhiteSpace parentDir then derivedDir
                            else Path.Combine(parentDir, derivedDir)
                        Some(Path.Combine(relativeDir, referenceLeaf).Replace('\\', '/'))
                    | _ ->
                        None
                else
                    None)
        else
            [||]

    Array.append candidateAssetReferences candidateSourceReferences
    |> Array.distinct
    |> Array.truncate 5
    |> Array.toList

let private makeMissingAssetMessage (paths: PresentationPaths) (reference: string) (mdPath: string) =
    let lectureAssetDir = getLectureAssetDir paths.AssetsDir paths.LecturesDir mdPath
    let lectureSourceDir = getLectureSourceDir paths mdPath
    let normalizedReference = reference.Trim()
    let displayPath = collapseParentSegmentsForDisplay

    let heading =
        [
            "Missing asset referenced from markdown."
            $"  Markdown file: {displayPath mdPath}"
            $"  Reference: {normalizedReference}"
        ]

    let body =
        match tryResolveReferencePath paths normalizedReference mdPath with
        | Error reason ->
            [
                $"  This reference is invalid: {reason}"
                $"  Relative asset references for this markdown file must resolve under: {displayPath lectureAssetDir}"
            ]
        | Ok None ->
            [ "  This reference is not a local file path that the build can validate." ]
        | Ok(Some expectedPath) when File.Exists expectedPath ->
            [ $"  Asset exists at: {displayPath expectedPath}" ]
        | Ok(Some expectedPath) ->
            let localReferencePath = Preprocess.tryGetLocalImageReferencePath normalizedReference
            let directSourceCandidates =
                match localReferencePath with
                | Some localPath when not (Path.IsPathRooted localPath) ->
                    let sourcePng = Path.Combine(lectureSourceDir, localPath)
                    let sourceMermaid = Path.ChangeExtension(sourcePng, ".mmd")
                    let pptxCandidate = tryGetPptxSourceCandidate lectureSourceDir localPath

                    [
                        $"  Expected generated asset: {displayPath expectedPath}"
                        $"  This would normally come from source files under: {displayPath lectureSourceDir}"
                        $"    - source PNG: {displayPath sourcePng}"
                        $"    - Mermaid source: {displayPath sourceMermaid}"
                    ]
                    @
                    (match pptxCandidate with
                     | Some candidate -> [ $"    - PowerPoint source: {displayPath candidate}" ]
                     | None -> [])
                | Some localPath ->
                    [
                        $"  This is an absolute local file path, and it does not exist: {displayPath expectedPath}"
                    ]
                | None ->
                    [ $"  Expected generated asset: {displayPath expectedPath}" ]

            let guesses =
                match localReferencePath with
                | Some localPath when not (Path.IsPathRooted localPath) ->
                    getPartialReferenceGuesses paths localPath mdPath
                | _ ->
                    []

            if List.isEmpty guesses then
                directSourceCandidates
            else
                directSourceCandidates
                @ ("  Closest matching references:" :: (guesses |> List.map (fun guess -> $"    - {guess}")))

    String.concat Environment.NewLine (heading @ body)

let private validateMarkdownImageReferences (paths: PresentationPaths) (mdPath: string) =
    let parsed =
        File.ReadAllText mdPath
        |> Preprocess.parseMarkdown

    parsed
    |> Preprocess.getMarkdownImageReferences
    |> List.iter (fun reference ->
        match tryResolveReferencePath paths reference mdPath with
        | Ok None ->
            ()
        | Ok(Some resolvedPath) when File.Exists resolvedPath ->
            ()
        | _ ->
            eprintfn "%s" (makeMissingAssetMessage paths reference mdPath)
            raise (MissingAssetException "Missing asset"))

// Rebuilds the PNG figure set for a single source PowerPoint file when the output stamp is stale.
/// Output is written under the corresponding derived directory in `paths.AssetsDir` using `paths.TempDir` as a working area.
let buildPptFigures (paths: PptFigurePaths) (sharedDependencies: seq<string>) (pptxPath: string) =
    let relPptx = getLectureRelativePath paths.LecturesDir pptxPath
    let outDir = getLectureAssetDir paths.AssetsDir paths.LecturesDir pptxPath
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
    let mmdFiles =
        Directory.GetFiles(paths.LecturesDir, "*.mmd", SearchOption.AllDirectories)

    let mmdToAssetPath (mmd: string) =
        let rel = Path.GetRelativePath(paths.LecturesDir, mmd)
        Path.ChangeExtension(Path.Combine(paths.AssetsDir, rel), ".png")

    let mmdToTempPath (mmd: string) =
        let rel = Path.GetRelativePath(paths.LecturesDir, mmd)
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
            printfn "Mermaid up-to-date: %s" (Path.GetRelativePath(paths.LecturesDir, mmd))

let generateImageAssets (paths: NamedImagePaths) (sharedDependencies: seq<string>) =
    let pngFiles =
        Directory.GetFiles(paths.LecturesDir, "*.png", SearchOption.AllDirectories)

    printfn "Found %d source PNG files to process." pngFiles.Length

    for inputPng in pngFiles do
        let rel = Path.GetRelativePath(paths.LecturesDir, inputPng)
        let outPng = getLectureAssetPath paths.AssetsDir paths.LecturesDir inputPng
        let inputs = Seq.append [ inputPng ] sharedDependencies

        if needsRebuild outPng inputs then
            ensureDir (Path.GetDirectoryName outPng)
            PptFigureRendering.cropWhiteMarginsToPng PptFigureRendering.defaultRenderOptions inputPng outPng
        else
            printfn "Image asset up-to-date: %s" rel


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
let createPresentationFiles (toolPaths: ToolPaths) (paths: PresentationPaths) (sharedDependencies: seq<string>) =
    let pictureFiles = SlideImageRendering.PictureProcessing.getPortraitFilesInDir paths.PictureDir
    printfn $"Found {pictureFiles.Length} portrait images for slide backgrounds in {paths.PictureDir}." 
    let mdFiles = Directory.GetFiles(paths.LecturesDir, "*.md", SearchOption.AllDirectories)

    for md in mdFiles do
        let relMd = Path.GetRelativePath(paths.LecturesDir, md)
        let relDir = Path.GetDirectoryName relMd
        let name = Path.GetFileNameWithoutExtension md

        let getSubDir path =
            if String.IsNullOrWhiteSpace(relDir) then path
            else Path.Combine(path, relDir)
            |> fun dir -> ensureDir dir; dir

        let outSubdir = getSubDir paths.OutDir
        let tempSubdir = getSubDir paths.TempDir

        let outPptx = Path.Combine(outSubdir, name + ".pptx")
        let out1md = Path.Combine(outSubdir, name + "tmp" + ".md")
        let tempMd = Path.Combine(tempSubdir, name + ".md")

        let lectureAssetDir = getLectureAssetDir paths.AssetsDir paths.LecturesDir md
        let mermaidAssetPaths: Preprocess.MermaidAssetPaths =
            { AssetDir = lectureAssetDir
              AssetCacheDir = Path.Combine(paths.AssetCacheDir, "mermaid") }

        let allAssetPaths =
            [ Path.GetDirectoryName md; lectureAssetDir ]
            |> String.concat ";"

        let lectureAssetFiles = getFilesRecursive lectureAssetDir
        let inputs =
            Seq.concat
                [
                    [| md; paths.ReferenceTemplate |]
                    lectureAssetFiles
                    sharedDependencies |> Seq.toArray
                ]

        if needsRebuild outPptx inputs then
            // ------------Preprocess markdown to handle Mermaid and extract metadata-----------------
            validateMarkdownImageReferences paths md
            let parseOutput = Preprocess.preprocessMarkdownWithMermaid run toolPaths.MmdcCmd mermaidAssetPaths md
            //printfn $"Preprocessed markdown for: {relMd} is %1000A{parseOutput.SlideMetadata}"
            // run panDoc to convert preprocessed markdown to pptx, 
            // using reference template and with resource path set to include the 
            //generated PNGs and lecture-specific assets
            ensureDir (Path.GetDirectoryName tempMd)
            writeUtf8NoBom tempMd parseOutput.Markdown
            writeUtf8NoBom out1md parseOutput.Markdown
            let args =
                $""" "{tempMd}" -o "{outPptx}" --reference-doc="{paths.ReferenceTemplate}" --resource-path="{allAssetPaths}" """ 
            printfn "Pandoc: %s" relMd
            run toolPaths.PandocExe args

            //----------------Post-processing of pptx file to add slide background images----------------
            //PptxEditing.addSlideImagesInPlace paths.PictureDir pictureFiles outPptx parseOutput
        else
            printfn "Presentation up-to-date: %s" relMd
        


    printfn "presentation build complete."
