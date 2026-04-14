module TransformAssetsImages

open System
open System.IO
open BuildTypes
open TransformAssetShared
open Utilities

//------------------------------------------------------------------------------
// -------------------------- Named image assets -------------------------------
// ----------------------------------------------------------------------------

let generateImageAssets (paths: NamedImagePaths) (logEnabled: bool) (sharedDependencies: seq<string>) =
    let print = log logEnabled
    validateAssetCollisions paths.LecturesDir

    let pngFiles =
        Directory.GetFiles(paths.LecturesDir, "*.png", SearchOption.AllDirectories)

    print $"Found {pngFiles.Length} source PNG files to process."

    for inputPng in pngFiles do
        let rel = relToLectures paths.LecturesDir inputPng
        let outPng = assetPathFor paths.AssetsDir paths.LecturesDir inputPng
        let inputs = Seq.append [ inputPng ] sharedDependencies

        if needsRebuild outPng inputs then
            ensureDir (Path.GetDirectoryName outPng)
            PptFigureRendering.cropWhiteMarginsToPng PptFigureRendering.defaultRenderOptions inputPng outPng
        else
            print $"Image asset up-to-date: {rel}"
