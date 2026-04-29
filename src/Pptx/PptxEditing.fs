module PptxEditing

// PPTX layout-editing pass: two-column placeholder rebalancing
// (`adjustMainPlaceholdersInSlide`), tree-panel placeholder shrinking
// (`shrinkSlidePlaceholdersForLeftTreeInPlace`), slide-image insertion
// (`addSlideImagesInPlace` for the background tree image), and packaging operations
// (`zipPptx`, `validatePptx`, in-place `updateSlideInPlace` wrappers). Table-specific
// manipulation lives in `PptxTables`; the slide-text-model types live in `PptxSlideModel`.

open System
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

let private contentShapeNames =
    set [ "sp"; "pic"; "graphicFrame" ]

let private singleImageTreeHeightEmu = 3394800L // 9.43cm

let private isImageShape (shape: XElement) =
    shape.Name.LocalName = "pic"

let private tryMaxOrNone (values: seq<int64>) =
    (None, values)
    ||> Seq.fold (fun acc value ->
        match acc with
        | None -> Some value
        | Some current -> Some(max current value))

let private maxNonImageHeightForCandidates (candidates: ShapeBounds list) =
    candidates
    |> Seq.filter (fun bounds -> not (isImageShape bounds.Shape))
    |> Seq.map _.Cy
    |> tryMaxOrNone

let private maxHeightCapForCandidates (candidates: ShapeBounds list) =
    match maxNonImageHeightForCandidates candidates with
    | Some _ as maxHeightOpt ->
        maxHeightOpt
    | None ->
        Some singleImageTreeHeightEmu

let private maxHeightCapForPair (otherBounds: ShapeBounds) =
    if isImageShape otherBounds.Shape then
        singleImageTreeHeightEmu
    else
        otherBounds.Cy

let private adjustImageHeightAroundMidpoint (bounds: ShapeBounds) (newWidth: int64) (maxHeightOpt: int64 option) =
    if bounds.Cx <= 0L then
        false
    else
        let scaledHeight = max 1L (bounds.Cy * newWidth / bounds.Cx)
        let newHeight =
            match maxHeightOpt with
            | Some maxHeight -> min scaledHeight maxHeight
            | None -> scaledHeight

        let newY = bounds.Y + ((bounds.Cy - newHeight) / 2L)

        if newY = bounds.Y && newHeight = bounds.Cy then
            false
        else
            setShapeVerticalBounds bounds.Shape newY newHeight

let private horizontalCenter (bounds: ShapeBounds) =
    bounds.X + bounds.Cx / 2L

let private adjustShapeIntoColumn (bounds: ShapeBounds) (oldX: int64) (oldWidth: int64) (newX: int64) (newWidth: int64) =
    if oldWidth <= 0L || newWidth <= 0L then
        false
    else
        let nextX = newX + ((bounds.X - oldX) * newWidth / oldWidth)
        let nextWidth = max 1L (bounds.Cx * newWidth / oldWidth)

        let horizontalChanged =
            if nextX = bounds.X && nextWidth = bounds.Cx then false
            else setShapeHorizontalBounds bounds.Shape nextX nextWidth

        let tableChanged =
            if isTableGraphicFrameShape bounds.Shape then
                scaleTableColumnsForWidthChange bounds.Shape bounds.Cx nextWidth
            else
                false

        horizontalChanged || tableChanged

let private tryGetMainShapeBounds
    (slideWidthEmu: int64)
    (slideHeightEmu: int64)
    (inheritedTransformSources: XDocument list)
    (shape: XElement) =

    match tryGetPlaceholderInfo shape with
    | Some placeholderInfo when isMainContentPlaceholder (Some placeholderInfo) ->
        ensurePlaceholderTransformFromInheritance inheritedTransformSources shape |> ignore
        tryGetShapeBounds shape
    | Some _ ->
        None
    | None when shape.Name.LocalName = "pic" || isTableGraphicFrameShape shape ->
        match tryGetShapeBounds shape with
        | Some bounds when not (isProbablyBackgroundPicture slideWidthEmu slideHeightEmu bounds)
                           && not (isWhollyInBottomStrip slideHeightEmu bounds) -> Some bounds
        | _ -> None
    | _ ->
        None

let private tryGetBoundsForLeftTreeAdjustment
    (slideWidthEmu: int64)
    (slideHeightEmu: int64)
    (inheritedTransformSources: XDocument list)
    (shape: XElement) =

    ensurePlaceholderTransformFromInheritance inheritedTransformSources shape |> ignore

    match tryGetShapeBounds shape with
    | Some bounds when isProbablyBackgroundPicture slideWidthEmu slideHeightEmu bounds -> None
    | Some bounds when isWhollyInBottomStrip slideHeightEmu bounds -> None
    | Some bounds -> Some bounds
    | None -> None

let private adjustSlidePlaceholdersForLeftTree (leftTreePanelPct: int) (rootDir: string) (slidePath: string) =
    let slideDoc = XDocument.Load slidePath
    let slideWidthEmu, slideHeightEmu = getSlideSizeEmu rootDir
    let inheritedTransformSources = getPlaceholderTransformSources slidePath
    let treeWidth = slideWidthEmu * int64 leftTreePanelPct / 100L
    let gap = slideWidthEmu * treeGapPct / 100L
    let reservedLeftWidth = treeWidth + gap
    let targetWidth = slideWidthEmu - reservedLeftWidth

    let candidates =
        slideShapeElements contentShapeNames slideDoc
        |> Seq.choose (tryGetBoundsForLeftTreeAdjustment slideWidthEmu slideHeightEmu inheritedTransformSources)
        |> Seq.toList

    let maxPeerHeightOpt = maxHeightCapForCandidates candidates

    let changedCount =
        match candidates with
        | [] ->
            0
        | _ ->
            candidates
            |> Seq.sumBy (fun bounds ->
                let newLeft = reservedLeftWidth + (bounds.X * targetWidth / slideWidthEmu)
                let newWidth = max 1L (bounds.Cx * targetWidth / slideWidthEmu)

                let horizontalChanged =
                    if newLeft = bounds.X && newWidth = bounds.Cx then false
                    else setShapeHorizontalBounds bounds.Shape newLeft newWidth

                let tableChanged =
                    if isTableGraphicFrameShape bounds.Shape then
                        scaleTableColumnsForWidthChange bounds.Shape bounds.Cx newWidth
                    else
                        false

                let verticalChanged =
                    if isImageShape bounds.Shape then
                        let maxHeightOpt =
                            match maxPeerHeightOpt with
                            | Some maxHeight -> Some maxHeight
                            | None when candidates.Length = 1 -> Some singleImageTreeHeightEmu
                            | None -> None

                        adjustImageHeightAroundMidpoint bounds newWidth maxHeightOpt
                    else
                        false

                if horizontalChanged || tableChanged || verticalChanged then 1 else 0)

    if changedCount > 0 then
        slideDoc.Save slidePath

    changedCount

let private adjustMainPlaceholdersInSlide (leftPlaceholderWidthPct: int) (rootDir: string) (slidePath: string) =
    if leftPlaceholderWidthPct <= 0 || leftPlaceholderWidthPct >= 100 then
        raisePresentationBuildError (UnknownError "leftPlaceholderWidthPct must be between 1 and 99")

    let slideDoc = XDocument.Load slidePath
    let slideWidthEmu, slideHeightEmu = getSlideSizeEmu rootDir
    let inheritedTransformSources = getPlaceholderTransformSources slidePath

    let candidates =
        slideShapeElements contentShapeNames slideDoc
        |> Seq.choose (tryGetMainShapeBounds slideWidthEmu slideHeightEmu inheritedTransformSources)
        |> Seq.sortBy (fun bounds -> bounds.X)
        |> Seq.toList

    let bestPair =
        candidates
        |> List.allPairs candidates
        |> List.choose (fun (left, right) ->
            if obj.ReferenceEquals(left.Shape, right.Shape) || left.X >= right.X then
                None
            else
                let leftRight = left.X + left.Cx
                let gap = right.X - leftRight
                let verticalOverlap = min (left.Y + left.Cy) (right.Y + right.Cy) - max left.Y right.Y

                if gap < 0L || verticalOverlap <= 0L then
                    None
                else
                    let span = right.X + right.Cx - left.X
                    Some(left, right, verticalOverlap, span))
        |> List.sortByDescending (fun (_, _, overlap, span) -> overlap, span)
        |> List.tryHead

    match bestPair with
    | Some(left, right, _, _) ->
        let gap = right.X - (left.X + left.Cx)
        let outerLeft = left.X
        let outerRight = right.X + right.Cx
        let combinedWidth = outerRight - outerLeft - gap

        if combinedWidth > 1L then
            let rawLeftWidth = combinedWidth * int64 leftPlaceholderWidthPct / 100L
            let newLeftWidth = rawLeftWidth |> max 1L |> min (combinedWidth - 1L)
            let newRightX = outerLeft + newLeftWidth + gap
            let newRightWidth = outerRight - newRightX
            let oldDivider = left.X + left.Cx + gap / 2L

            let extraTables =
                candidates
                |> List.filter (fun bounds ->
                    isTableGraphicFrameShape bounds.Shape
                    && not (obj.ReferenceEquals(bounds.Shape, left.Shape))
                    && not (obj.ReferenceEquals(bounds.Shape, right.Shape)))

            let leftChanged =
                left.X <> outerLeft || left.Cx <> newLeftWidth

            let rightChanged =
                right.X <> newRightX || right.Cx <> newRightWidth

            if leftChanged || rightChanged then
                setShapeHorizontalBounds left.Shape outerLeft newLeftWidth |> ignore
                setShapeHorizontalBounds right.Shape newRightX newRightWidth |> ignore

                if isTableGraphicFrameShape left.Shape then
                    scaleTableColumnsForWidthChange left.Shape left.Cx newLeftWidth |> ignore

                if isTableGraphicFrameShape right.Shape then
                    scaleTableColumnsForWidthChange right.Shape right.Cx newRightWidth |> ignore

                if isImageShape left.Shape then
                    let maxHeight = maxHeightCapForPair right
                    adjustImageHeightAroundMidpoint left newLeftWidth (Some maxHeight) |> ignore

                if isImageShape right.Shape then
                    let maxHeight = maxHeightCapForPair left
                    adjustImageHeightAroundMidpoint right newRightWidth (Some maxHeight) |> ignore

                extraTables
                |> List.iter (fun tableBounds ->
                    if horizontalCenter tableBounds < oldDivider then
                        adjustShapeIntoColumn tableBounds left.X left.Cx outerLeft newLeftWidth |> ignore
                    else
                        adjustShapeIntoColumn tableBounds right.X right.Cx newRightX newRightWidth |> ignore)

                slideDoc.Save slidePath
    | None ->
        ()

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

let shrinkSlidePlaceholdersForLeftTreeInPlace (pptxPath: string) (slideNumber: int) (leftTreePanelPct: int) (unzipDirOpt: string option) : string option =
    updateSlideInPlace pptxPath slideNumber (fun rootDir slidePath _ ->
        adjustSlidePlaceholdersForLeftTree leftTreePanelPct rootDir slidePath |> ignore
    ) unzipDirOpt

/// Ensures a PPTX is extracted, then adjusts the two main placeholders on a slide so the vertical boundary between them moves.
/// The outside vertical edges stay the same, and the gap between the inner vertical edges also stays the same.
/// `leftPlaceholderWidthPct` is the percentage of the combined width of the two placeholders, excluding their gap,
/// that should be assigned to the left placeholder.
/// The main shapes are chosen as the best horizontally adjacent pair among non-title content placeholders and non-background pictures.
/// This is a heuristic that works for the default Pandoc two-column layouts, including text+image slides, but may not work for all layouts.
/// This function does nothing when no such adjacent pair can be found on the slide.
let adjustMainPlaceholders (pptxPath: string) (slideNumber: int) (leftPlaceholderWidthPct: int) (unzipDirOpt: string option) : string option =
    updateSlideInPlace pptxPath slideNumber (fun rootDir slidePath _ ->
        adjustMainPlaceholdersInSlide leftPlaceholderWidthPct rootDir slidePath
    ) unzipDirOpt

let advanceSlideImageState (state: BuildState) (slideMetadata: Map<int, ResolvedOutputSlideData>) =
    (state, slideMetadata)
    ||> Map.fold (fun state _slideNumber md ->
        let treeIndex =
            md.SlideMeta
            |> Option.bind _.StartIndex
            |> Option.defaultValue state.TreeIndex

        match md.SlideMeta |> Option.bind _.Tree with
        | None ->
            { state with TreeIndex = treeIndex }
        | Some _ ->
            { state with TreeIndex = treeIndex + 1 })

type private SlideImagePassState =
    { UnzipDir: string
      TreeIndex: int }

/// Applies slide-image, table-width, table-column, and column-width metadata across the current unzipped PPTX deck.
/// This pass works on resolved output-slide compatibility metadata because it edits
/// generated PPTX slides after logical-to-output slide mapping.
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

    let addImage (index: int) (slideNumber: int) (leftTreePanelPct: int) (unzipDir: string) =
        if pictureFiles.Length = 0 then
            let message = $"No JPG files found in directory: {paths.PictureDir}. Please add some JPG images to this directory to make backgrounds and try again."
            raisePresentationBuildError (AssetGenerationFailed (Some message, paths.PictureDir, message))

        let imagePath = pictureFiles.[index % pictureFiles.Length]
        let unzipDir =
            shrinkSlidePlaceholdersForLeftTreeInPlace pptxPath slideNumber leftTreePanelPct (Some unzipDir)
            |> Option.defaultValue unzipDir
        let treeImage = SlideImageRendering.getCachedLeftPanelSlideImage treePaths imagePath leftTreePanelPct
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
                let imageIndex = tree.Index |> Option.defaultValue treeIndex
                { UnzipDir = addImage imageIndex slideNumber (getWidthPct tree) passState.UnzipDir
                  TreeIndex = treeIndex + 1 }

        let afterTables =
            if slideMeta.TableWidthAdjust.IsEmpty && slideMeta.TableColAdjust.IsEmpty then
                afterTree
            else
                { afterTree with
                    UnzipDir =
                        adjustTableColumnsInPlace pptxPath slideNumber slideMeta.TableWidthAdjust slideMeta.TableColAdjust (Some afterTree.UnzipDir)
                        |> Option.defaultValue afterTree.UnzipDir }

        match slideMeta.ColAdjustWidthPct with
        | None -> afterTables
        | Some colAdjust ->
            { afterTables with
                UnzipDir =
                    adjustMainPlaceholders pptxPath slideNumber colAdjust (Some afterTables.UnzipDir)
                    |> Option.defaultValue afterTables.UnzipDir }

    let initial =
        { UnzipDir = state.UnzipDir
          TreeIndex = state.SlideImageState.TreeIndex }
    let final =
        (initial, slideMdMap)
        ||> Map.fold stepSlide

    { state with
        UnzipDir = final.UnzipDir
        SlideImageState = { state.SlideImageState with TreeIndex = final.TreeIndex } }
