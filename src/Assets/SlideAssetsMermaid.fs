module SlideAssetsMermaid

// Generates and stamps Mermaid diagram assets for a deck. Walks `.mmd` source files, runs
// the Mermaid CLI through `SvgCache`, and drops outputs into `assetCache/mermaid/`. One of
// three asset-source modules — alongside `SlideAssetsPpt` and `SlideAssetsImages`. Driven
// by the `BuildMermaidSVGs` build target.

open System
open System.IO
open AppTypes
open SlideSvg
open SlideAssetsShared
open Utilities
open DefaultParameters

//------------------------------------------------------------------------------
// ------------------------ Mermaid asset pipeline -----------------------------
// ----------------------------------------------------------------------------

/// Scans `paths.LecturesDir` for Mermaid `.mmd` files and generates corresponding SVGs under `paths.AssetsDir`.
/// Inputs:
/// - `toolPaths.MmdcCmd` is the Mermaid CLI executable.
/// - `sharedDependencies` invalidate generated SVGs when newer.
/// Output:
/// - for each source file `x.mmd`, writes or refreshes the matching `x.svg` under `paths.AssetsDir`.
let generateMermaidSVGs (toolPaths: ToolPaths) (paths: MermaidPaths) (logEnabled: bool) (sharedDependencies: seq<string>) =
    let print = log logEnabled
    validateAssetCollisions paths.MermaidLecturesDir

    let mmdFiles =
        Directory.GetFiles(paths.MermaidLecturesDir, "*.mmd", SearchOption.AllDirectories)

    /// Maps a source Mermaid file to its generated asset SVG path.
    let mmdToAssetPath (mmd: string) =
        let rel = relToLectures paths.MermaidLecturesDir mmd
        Path.ChangeExtension(Path.Combine(paths.MermaidAssetsDir, rel), ".svg")

    print $"Found {mmdFiles.Length} Mermaid files to process."

    for mmd in mmdFiles do
        let outSvg = mmdToAssetPath mmd
        let inputs = Seq.append [ mmd ] sharedDependencies

        if needsRebuild outSvg inputs then
            ensureDir (Path.GetDirectoryName outSvg)
            let args = sprintf "-i \"%s\" -o \"%s\" -e svg" mmd outSvg
            runQuiet toolPaths.MmdcCmd args

            if not (File.Exists outSvg) then
                failwithf "Mermaid CLI did not generate expected SVG: %s" outSvg

            File.ReadAllText outSvg
            |> svgPowerPointText
            |> writeUtf8NoBom outSvg
        else
            print $"Mermaid up-to-date: {relToLectures paths.MermaidLecturesDir mmd}"
