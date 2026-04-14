module TransformSlides

open System
open System.IO
open BuildTypes
open DeckQualityDetect
open DeckQualityHelpers
open TransformAssetShared
open TransformSlideHelpers
open Utilities

let printAlways = log true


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

/// Rebuilds one markdown presentation when its inputs, assets, or tree-image directory have changed.
let rebuildOnePresentation 
        (sharedDependencies: seq<string>)
        (toolPaths: ToolPaths)
        (paths: PresentationPaths) 
        (outputTempMd: bool)
        (debugMeta: bool)
        (logEnabled: bool)
        (treeDirOverride: string option)
        ((state,rebuilt): SlideImageState * string list) 
        (md: string) =

        let print = log logEnabled

        let slideImagePaths: PptxEditing.SlideImagePaths =
            { PictureDir = paths.PictureDir
              TreeCacheDir = Path.Combine(paths.AssetCacheDir, "tree-images") }


        let relMd = relToLectures paths.LecturesDir md
        let relDir = Path.GetDirectoryName relMd
        let name = Path.GetFileNameWithoutExtension md

        let getSubDir path =
            if String.IsNullOrWhiteSpace relDir then path
            else Path.Combine(path, relDir)
            |> fun dir -> ensureDir dir; dir

        let outSubdir = getSubDir paths.OutDir
        let tempSubdir = getSubDir paths.TempDir
        let cacheSubdir = getSubDir (Path.Combine(paths.AssetCacheDir, "presentation"))

        let outPptx = Path.Combine(outSubdir, name + ".pptx")
        let out1md = Path.Combine(outSubdir, name + "tmp" + ".md")
        let tempMd = Path.Combine(tempSubdir, name + ".md")
        let treeDirStampPath = Path.Combine(cacheSubdir, name + ".treedir")
        let legacyTreeDirStampPath = outPptx + ".treedir"

        let tryReadTreeDirStamp () =
            if File.Exists treeDirStampPath then
                Some(File.ReadAllText treeDirStampPath)
            elif File.Exists legacyTreeDirStampPath then
                Some(File.ReadAllText legacyTreeDirStampPath)
            else
                None

        let deleteLegacyTreeDirStamp () =
            if File.Exists legacyTreeDirStampPath then
                File.Delete legacyTreeDirStampPath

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
        let effectivePictureDir = effectiveTreePictureDir paths treeDirOverride md
        let treePictureFiles = getFilesRecursive effectivePictureDir
        let treeDirChanged =
            tryReadTreeDirStamp () <> Some effectivePictureDir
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

        let preprocessMd mdPath =
            Preprocess.preprocessMarkdownWithMermaid run toolPaths.MmdcCmd mermaidAssetPaths mdPath

        let logPreprocess parseOutput =
            parseOutput.AssetSummaries
            |> List.iter (fun (assetType, count) ->
                if count > 0 then
                    print $"  {assetType}: {count} processed")

            if debugMeta then
                printMetaDebugging relMd parseOutput.SlideMetadata

            parseOutput

        let addPictureFiles parseOutput =
            let pictureFiles =
                if parseOutput.SlideMetadata |> List.exists (fun (_, slideMd) -> slideMd.Tree.IsSome) then
                    SlideImageRendering.PictureProcessing.getPortraitFilesInDir effectivePictureDir
                else
                    [||]

            parseOutput, pictureFiles

        let writeTempMarkdown (parseOutput, pictureFiles) =
            ensureDir (Path.GetDirectoryName tempMd)
            writeUtf8NoBom tempMd parseOutput.Markdown

            if outputTempMd then
                writeUtf8NoBom out1md parseOutput.Markdown
            elif File.Exists out1md then
                File.Delete out1md

            parseOutput, pictureFiles

        let runPandoc (parseOutput, pictureFiles) =
            ensureFileIsUnlockedOrFail outPptx
            PptxEditing.deleteStaleExpandedPptxDirs outPptx

            let args =
                $""" "{tempMd}" -o "{outPptx}" --reference-doc="{paths.ReferenceTemplate}" --resource-path="{allAssetPaths}" """

            run toolPaths.PandocExe args

            parseOutput, pictureFiles, PptxHelpers.unzipPptx outPptx None

        if needsRebuild outPptx inputs || treeDirChanged then
            printAlways $"Presentation: {relMd}"
            let parseOutput, pictureFiles, unzipDir =
                md
                |> validateMd
                |> preprocessMd
                |> logPreprocess
                |> addPictureFiles
                |> writeTempMarkdown
                |> runPandoc

            try

                { ParseOutput = parseOutput
                  UnzipDir = unzipDir
                  Log = logEnabled
                  AdjustedSlides = Set.empty
                  SlideImageState = state }
                |> PptxMath.wrapTableMathForPowerPointInAllSlides
                |> PptxFooter.applyDeckFooterInAllSlides
                |> PptxEditing.fixAllOverlappingTablePlaceholders
                |> PptxAlign.alignImagesWithAdjacentTextInAllSlides
                |> checkAndResolveOutputSlideMetadata (Some relMd)
                |> PptxEditing.addSlideImagesInPlace slideImagePaths pictureFiles outPptx
                |> PptxFonts.applyFontSizesInAllSlides
                |> PptxLineEditing.applyAllParagraphSpacingInPlace outPptx
                |> (fun state ->
                    let correctedState, problems = DeckQualityCorrect.applyWarningCorrections state
                    printProblems problems
                    correctedState)
                |> (fun state ->
                    PptxEditing.zipPptx outPptx state.UnzipDir
                    PptxEditing.validatePptx outPptx
                    writeUtf8NoBom treeDirStampPath effectivePictureDir
                    deleteLegacyTreeDirStamp ()
                    state.SlideImageState, outPptx :: rebuilt)
            with _ ->
                PptxEditing.discardExpandedPptx unzipDir
                PptxEditing.deleteStaleExpandedPptxDirs outPptx
                reraise ()
        else
            print $"Presentation up-to-date: {relMd}"

            writeUtf8NoBom treeDirStampPath effectivePictureDir
            deleteLegacyTreeDirStamp ()

            let slideMetadata = Preprocess.getSlideMetadata md
            PptxEditing.advanceSlideImageState state slideMetadata, rebuilt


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
    =
    validateAssetCollisions paths.LecturesDir

    let mdFiles = Directory.GetFiles(paths.LecturesDir, "*.md", SearchOption.AllDirectories)

    let _, rebuilt =
        ((SlideImageState.empty, []), mdFiles)
        ||> Array.fold (
            rebuildOnePresentation
                (sharedDependencies: seq<string>)
                (toolPaths: ToolPaths)
                (paths: PresentationPaths)
                (outputTempMd: bool)
                (debugMeta: bool)
                (logEnabled: bool)
                (treeDirOverride: string option))

    printAlways "presentation build complete."
    rebuilt |> List.rev |> List.toArray
