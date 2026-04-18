module TransformAssetsMermaid

open System
open System.IO
open BuildTypes
open TransformAssetShared
open Utilities
open DefaultParameters

//------------------------------------------------------------------------------
// ------------------------ Mermaid asset pipeline -----------------------------
// ----------------------------------------------------------------------------

/// Scans `paths.LecturesDir` for Mermaid `.mmd` files and generates corresponding cropped PNGs under `paths.AssetsDir`.
/// Inputs:
/// - `toolPaths.MmdcCmd` is the Mermaid CLI executable.
/// - `sharedDependencies` invalidate generated PNGs when newer.
/// Output:
/// - for each source file `x.mmd`, writes or refreshes the matching `x.png` under `paths.AssetsDir`.
let generateMermaidSVGs (toolPaths: ToolPaths) (paths: MermaidPaths) (logEnabled: bool) (sharedDependencies: seq<string>) =
    let print = log logEnabled
    validateAssetCollisions paths.MermaidLecturesDir

    let mmdFiles =
        Directory.GetFiles(paths.MermaidLecturesDir, "*.mmd", SearchOption.AllDirectories)

    /// Maps a source Mermaid file to its generated asset PNG path.
    let mmdToAssetPath (mmd: string) =
        let rel = relToLectures paths.MermaidLecturesDir mmd
        Path.ChangeExtension(Path.Combine(paths.MermaidAssetsDir, rel), ".png")

    /// Maps a source Mermaid file to its temporary rendered PNG path.
    let mmdToTempPath (mmd: string) =
        let rel = relToLectures paths.MermaidLecturesDir mmd
        Path.ChangeExtension(Path.Combine(paths.MermaidTempDir, rel), ".png")

    print $"Found {mmdFiles.Length} Mermaid files to process."

    for mmd in mmdFiles do
        let outPng = mmdToAssetPath mmd
        let tempPng = mmdToTempPath mmd
        let inputs = Seq.append [ mmd ] sharedDependencies

        if needsRebuild outPng inputs then
            ensureDir (Path.GetDirectoryName outPng)
            ensureDir (Path.GetDirectoryName tempPng)
            let args = sprintf "-i \"%s\" -o \"%s\" -e png -s 2" mmd tempPng
            run toolPaths.MmdcCmd args
            PptFigureRendering.cropWhiteMarginsToPng defaultRenderOptions tempPng outPng
        else
            print $"Mermaid up-to-date: {relToLectures paths.MermaidLecturesDir mmd}"
