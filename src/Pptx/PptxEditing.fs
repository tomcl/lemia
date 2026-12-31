module PptxEditing

// PPTX layout-editing pass: tree-panel image insertion (`addSlideImagesInPlace`),
// per-slide table-column metadata application, and packaging operations
// (`zipPptx`, `validatePptx`, in-place `updateSlideInPlace` wrappers). The unified
// main-placeholder layout (tree shrink, colwidth, lhsbig/rhsbig, pic aspect-fit)
// lives in `PptxLayout`; table-specific manipulation lives in `PptxTables`.

open System.IO
open System.Xml.Linq
open AppHelpers
open AppTypes
open ErrorHandling
open PptxHelpers
open PptxTables
open Utilities

type SlideImagePaths =
    { PictureDir: string
      TreeCacheDir: string }

/// Re-zips a previously extracted PPTX archive when post-processing is complete.
let zipPptx (pptxPath: string) (unzipDir: string) =
    zipExpandedPptx pptxPath (Some unzipDir) |> ignore

let discardExpandedPptx (unzipDir: string) =
    PptxHelpers.discardExpandedPptx (Some unzipDir) |> ignore

let deleteStaleExpandedPptxDirs (pptxPath: string) =
    PptxHelpers.deleteStaleExpandedPptxDirs pptxPath

/// Validates a generated PPTX against the Open XML schema and fails with a concise summary when invalid.
let validatePptx (pptxPath: string) =
    validatePptxFile pptxPath

/// Ensures a PPTX is extracted, then adds an image to a given slide.
/// The image is inserted as a full-slide picture behind existing content.
let addImageToSlideInPlace (pptxPath: string) (imagePath: string) (slideNumber: int) (unzipDirOpt: string option) : string option =
    updateSlideInPlace pptxPath slideNumber (fun workDir slidePath relsPath ->
        let mediaFileName, _, ext = copyImageIntoMedia workDir imagePath
        ensureContentTypeDefault workDir ext

        let rId = addImageRelationship relsPath mediaFileName
        insertPictureIntoSlide slidePath rId mediaFileName
    ) unzipDirOpt

let advanceSlideImageState (state: BuildState) (slideMetadata: Map<int, ResolvedOutputSlideData>) =
    (state, slideMetadata)
    ||> Map.fold (fun state _slideNumber md ->
        let treeIndex =
            md.SlideMeta
            |> Option.bind _.StartIndex
            |> Option.defaultValue state.TreeIndex

        match md.SlideMeta |> Option.bind _.Tree with
        | None
        | Some { Picture = Some _ } ->
            { state with TreeIndex = treeIndex }
        | Some _ ->
            { state with TreeIndex = treeIndex + 1 })

type private SlideImagePassState =
    { UnzipDir: string
      TreeIndex: int }

/// Inserts the left tree-panel image and applies table-width / table-column metadata.
/// Tree-panel placeholder shrinking, `colwidth` rebalancing, and `lhsbig` / `rhsbig`
/// extension are owned by `PptxLayout.applyTargetBoundsInAllSlides`, which runs first;
/// this pass is now responsible only for the actual tree-image insertion and per-slide
/// table-column adjustments.
let addSlideImagesInPlace
        (paths: SlideImagePaths)
        (pictureFiles: string array)
        (pptxPath: string)
        (state: PresentationPostProcessState) =
    let slideMdMap =
        state.SourceData.ResolvedSlideData
        |> Map.ofList

    let treePaths: SlideImageRendering.TreeImagePaths =
        { CacheDir = paths.TreeCacheDir }

    let pictureFor (tree: TreeSpec) (slideNumber: int) (runningIndex: int) =
        match tree.Picture with
        | None ->
            pictureFiles.[(tree.Index |> Option.defaultValue runningIndex) % pictureFiles.Length]
        | Some name ->
            pictureFiles
            |> Array.tryFind (fun path -> equalsIgnoreCase (Path.GetFileNameWithoutExtension path) name)
            |> Option.defaultWith (fun () ->
                let message = $"Slide {slideNumber}: there is no portrait picture called '{name}' in {Path.GetDirectoryName pictureFiles[0]}. Correct `treepic={name}`, or remove it."
                raisePresentationBuildError (MetadataError (message, message)))

    let addImage (tree: TreeSpec) (runningIndex: int) (slideNumber: int) (unzipDir: string) =
        if pictureFiles.Length = 0 then
            let message = $"No JPG files found in directory: {paths.PictureDir}. Please add some JPG images to this directory to make backgrounds and try again."
            raisePresentationBuildError (AssetGenerationFailed (Some message, paths.PictureDir, message))

        let imagePath = pictureFor tree slideNumber runningIndex
        let cropPct = tree.CropPct |> Option.defaultValue state.SourceData.Deck.DeckMeta.GlobalTreeCrop
        let treeImage = SlideImageRendering.getCachedLeftPanelSlideImage treePaths imagePath (getWidthPct tree) cropPct
        addImageToSlideInPlace pptxPath treeImage slideNumber (Some unzipDir)
        |> Option.defaultValue unzipDir

    let stepSlide (passState: SlideImagePassState) (slideNumber: int) (md: ResolvedOutputSlideData) =
        let slideMeta = md.SlideMeta |> Option.defaultValue SlideMeta.empty
        let treeIndex = slideMeta.StartIndex |> Option.defaultValue passState.TreeIndex

        let afterTree =
            match slideMeta.Tree with
            | None ->
                { passState with TreeIndex = treeIndex }
            | Some tree ->
                { UnzipDir = addImage tree treeIndex slideNumber passState.UnzipDir
                  TreeIndex = if tree.Picture.IsSome then treeIndex else treeIndex + 1 }

        if slideMeta.TableWidthAdjust.IsEmpty && slideMeta.TableColAdjust.IsEmpty then
            afterTree
        else
            { afterTree with
                UnzipDir =
                    adjustTableColumnsInPlace pptxPath slideNumber slideMeta.TableWidthAdjust slideMeta.TableColAdjust (Some afterTree.UnzipDir)
                    |> Option.defaultValue afterTree.UnzipDir }

    let initial =
        { UnzipDir = state.UnzipDir
          TreeIndex = state.SlideImageState.TreeIndex }
    let final =
        (initial, slideMdMap)
        ||> Map.fold stepSlide

    { state with
        UnzipDir = final.UnzipDir
        SlideImageState = { state.SlideImageState with TreeIndex = final.TreeIndex } }
