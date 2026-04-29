module SlideAssetsPpt

// Drives PowerPoint figure export by walking `.pptx` figure-source files and producing
// trimmed PNG renders into `assetCache/figures/`. Wraps the COM-based renderer in
// `PptFigureRendering` with mtime-based skip logic. Windows-only; on macOS the
// `BuildFiguresFromPptx` target logs a one-line skip message and the rest of the pipeline
// continues unchanged.

open System
open System.IO
open AppTypes
open SlideAssetsShared
open Utilities
open DefaultParameters


//------------------------------------------------------------------------------
// ---------------------- PowerPoint figure asset pipeline ---------------------
// ----------------------------------------------------------------------------

/// Rebuilds the PNG figure set for one source PowerPoint file when its output stamp is stale.
/// Output is written under the corresponding derived directory in `paths.AssetsDir` using `paths.TempDir` as a working area.
let buildPptFigures (paths: PptFigurePaths) (logEnabled: bool) (sharedDependencies: seq<string>) (pptxPath: string) =
    let print = log logEnabled
    let relPptx = relToLectures paths.PptxLecturesDir pptxPath
    let outDir = assetDirFor paths.PptxAssetsDir paths.PptxLecturesDir pptxPath
    let stampPath = Path.Combine(outDir, ".buildstamp")
    let inputs = Seq.append [ pptxPath ] sharedDependencies

    if not (needsRebuild stampPath inputs) then
        print $"PowerPoint figures up-to-date: {relPptx}"
    else
        cleanDir outDir

        let workDir =
            relPptx
            |> getRelativeDerivedDirectoryPath
            |> combineRootAndRelativePath paths.PptxTempDir

        cleanDir workDir

        let renderPaths: FigureRenderPaths =
            { PptxPath = pptxPath
              WorkDir = workDir
              OutDir = outDir }

        print $"Exporting PowerPoint to PNG: {relPptx}"
        PptFigureRendering.exportTrimmedSlides defaultRenderOptions renderPaths

        writeStampFile stampPath

/// Returns all `.pptx` files under the lectures directory, or an empty array if it does not exist.
let pptxFiles (lecturesDir: string) =
    if Directory.Exists lecturesDir then
        Directory.GetFiles(lecturesDir, "*.pptx", SearchOption.AllDirectories)
    else
        [||]

/// Scans `paths.LecturesDir` for `.pptx` files and exports stale ones to PNG assets under the matching derived directory in `paths.AssetsDir`.
let pptxFigureBuild (paths: PptFigurePaths) (logEnabled: bool) (sharedDependencies: seq<string>) =
    for pptx in pptxFiles paths.PptxLecturesDir do
        buildPptFigures paths logEnabled sharedDependencies pptx

    log logEnabled "PowerPoint figure build complete."
