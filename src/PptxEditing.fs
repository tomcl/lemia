module PptxEditing

open System
open System.IO
open System.Xml.Linq
open BuildTypes
open PptxHelpers
open Utilities

type SlideImagePaths =
    { PictureDir: string
      TreeCacheDir: string }

type TableOverlapFixResult =
    { UnzipDirOpt: string option
      AdjustedSlides: Set<int> }

let private contentShapeNames =
    set [ "sp"; "pic"; "graphicFrame" ]

let private tableFixShapeNames =
    set [ "sp"; "graphicFrame" ]

let private tableShapeNames =
    set [ "graphicFrame" ]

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
    | None when shape.Name.LocalName = "pic" ->
        match tryGetShapeBounds shape with
        | Some bounds when not (isProbablyBackgroundPicture slideWidthEmu slideHeightEmu bounds) -> Some bounds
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

    let changedCount =
        match candidates with
        | [] ->
            0
        | _ ->
            candidates
            |> Seq.sumBy (fun bounds ->
                if adjustShapeIntoRightRegion reservedLeftWidth slideWidthEmu targetWidth bounds then 1
                else 0)

    if changedCount > 0 then
        slideDoc.Save slidePath

    changedCount

let private adjustMainPlaceholdersInSlide (leftPlaceholderWidthPct: int) (rootDir: string) (slidePath: string) =
    if leftPlaceholderWidthPct <= 0 || leftPlaceholderWidthPct >= 100 then
        failwith "leftPlaceholderWidthPct must be between 1 and 99"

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

            let leftChanged =
                left.X <> outerLeft || left.Cx <> newLeftWidth

            let rightChanged =
                right.X <> newRightX || right.Cx <> newRightWidth

            if leftChanged || rightChanged then
                setShapeHorizontalBounds left.Shape outerLeft newLeftWidth |> ignore
                setShapeHorizontalBounds right.Shape newRightX newRightWidth |> ignore
                slideDoc.Save slidePath
    | None ->
        ()

/// Returns true if a graphicFrame element contains an a:tbl (i.e. it is a table).
let private isTableGraphicFrame (shape: XElement) =
    shape.Name.LocalName = "graphicFrame"
    && shape.Descendants(xname aNs "tbl") |> Seq.isEmpty |> not

/// Returns true if two bounds overlap vertically by at least minOverlap EMUs.
let private verticallyOverlaps (minOverlap: int64) (a: ShapeBounds) (b: ShapeBounds) =
    let overlapTop = max a.Y b.Y
    let overlapBot = min (a.Y + a.Cy) (b.Y + b.Cy)
    overlapBot - overlapTop >= minOverlap

/// Returns true if two bounds overlap horizontally (their X ranges intersect substantially).
let private horizontallyAligned (a: ShapeBounds) (b: ShapeBounds) =
    let overlapLeft = max a.X b.X
    let overlapRight = min (a.X + a.Cx) (b.X + b.Cx)
    let overlap = overlapRight - overlapLeft
    let minWidth = min a.Cx b.Cx
    minWidth > 0L && overlap * 2L >= minWidth

/// Gap between a table repositioned above and the text placeholder moved below, as EMUs.
let private tableTextGapEmu = 72000L // ~0.08 inches

let private autoTableRowLineHeightEmu = 228600L
let private autoTableRowPaddingEmu = 90000L

let private estimateTableRowHeightEmu (row: XElement) =
    match tryGetInt64Attr "h" row with
    | Some h when h > 0L ->
        h
    | _ ->
        let paragraphCount =
            row.Elements(xname aNs "tc")
            |> Seq.map (fun cell ->
                cell.Descendants(xname aNs "p")
                |> Seq.length
                |> max 1)
            |> Seq.fold max 1

        int64 paragraphCount * autoTableRowLineHeightEmu + 2L * autoTableRowPaddingEmu

let private effectiveTableBottomEmu (shape: XElement) (bounds: ShapeBounds) =
    let tableHeight =
        shape.Descendants(xname aNs "tr")
        |> Seq.map estimateTableRowHeightEmu
        |> Seq.sum

    let effectiveHeight =
        if tableHeight > 0L then min tableHeight bounds.Cy else bounds.Cy

    bounds.Y + effectiveHeight

let private setTableColumnWidths (tableShape: XElement) (tableCols: TableCol list) =
    let table =
        tableShape.Descendants(xname aNs "tbl")
        |> Seq.tryHead
        |> Option.defaultWith (fun () -> failwith "Expected a:tbl inside table graphicFrame.")

    let tableGrid =
        table.Element(xname aNs "tblGrid")
        |> Option.ofObj
        |> Option.defaultWith (fun () -> failwith "Expected a:tblGrid inside a:tbl.")

    let gridCols =
        tableGrid.Elements(xname aNs "gridCol")
        |> Seq.toArray

    if gridCols.Length = 0 then
        failwith "Expected at least one a:gridCol inside a:tblGrid."

    let duplicateCols =
        tableCols
        |> List.countBy _.ColIndex
        |> List.filter (fun (_, count) -> count > 1)

    match duplicateCols with
    | (colIndex, _) :: _ ->
        failwithf "Multiple column width adjustments were provided for table %d column %d." tableCols.Head.TableIndex colIndex
    | [] ->
        ()

    let currentWidths =
        gridCols
        |> Array.map (fun col -> tryGetInt64Attr "w" col |> Option.defaultValue 0L)

    let totalWidth =
        match Array.sum currentWidths with
        | total when total > 0L -> total
        | _ -> int64 gridCols.Length

    let specified =
        tableCols
        |> List.sortBy _.ColIndex

    specified
    |> List.iter (fun tc ->
        if tc.ColIndex <= 0 || tc.ColIndex > gridCols.Length then
            failwithf "Table %d column %d was requested, but the slide table has only %d columns." tc.TableIndex tc.ColIndex gridCols.Length)

    let specifiedPct = specified |> List.sumBy _.ColAdjust
    let specifiedByIndex = specified |> List.map (fun tc -> tc.ColIndex - 1, tc.ColAdjust) |> Map.ofList
    let unspecifiedIndexes = [ 0 .. gridCols.Length - 1 ] |> List.filter (fun i -> not (specifiedByIndex.ContainsKey i))

    if specifiedPct > 100 then
        failwithf "Specified table column widths add up to %d%% for table %d. They must not exceed 100%%." specifiedPct tableCols.Head.TableIndex

    if unspecifiedIndexes.IsEmpty && specifiedPct <> 100 then
        failwithf "Specified table column widths add up to %d%% for table %d. When all columns are specified they must add up to 100%%." specifiedPct tableCols.Head.TableIndex

    let remainingPct = 100 - specifiedPct
    let unspecifiedWidthSum = unspecifiedIndexes |> List.sumBy (fun i -> currentWidths.[i])

    let desiredShares =
        Array.init gridCols.Length (fun i ->
            match specifiedByIndex.TryFind i with
            | Some pct -> decimal pct
            | None when unspecifiedIndexes.IsEmpty -> 0m
            | None when unspecifiedWidthSum > 0L -> decimal remainingPct * decimal currentWidths.[i] / decimal unspecifiedWidthSum
            | None -> decimal remainingPct / decimal unspecifiedIndexes.Length)

    let rawWidths = desiredShares |> Array.map (fun share -> share * decimal totalWidth / 100m)
    let baseWidths = rawWidths |> Array.map (fun raw -> int64 (Math.Floor raw))
    let remainder = int (totalWidth - Array.sum baseWidths)

    let widths = Array.copy baseWidths

    rawWidths
    |> Array.mapi (fun i raw -> i, raw - decimal baseWidths.[i])
    |> Array.sortByDescending snd
    |> Array.truncate remainder
    |> Array.iter (fun (i, _) -> widths.[i] <- widths.[i] + 1L)

    let mutable changed = false

    Array.zip gridCols widths
    |> Array.iter (fun (col, width) ->
        let currentWidth = tryGetInt64Attr "w" col |> Option.defaultValue 0L
        if currentWidth <> width then
            col.SetAttributeValue(XName.Get "w", width)
            changed <- true)

    changed

let private adjustTableColumnsInSlide (tableCols: TableCol list) (slidePath: string) =
    match tableCols with
    | [] ->
        false
    | _ ->
        let slideDoc = XDocument.Load slidePath
        let tables =
            slideShapeElements tableShapeNames slideDoc
            |> Seq.filter isTableGraphicFrame
            |> Seq.toArray

        let changed =
            tableCols
            |> List.groupBy _.TableIndex
            |> List.fold (fun changedSoFar (tableIndex, tableCols) ->
                if tableIndex <= 0 || tableIndex > tables.Length then
                    failwithf "Table %d was requested, but slide '%s' has only %d table(s)." tableIndex slidePath tables.Length

                setTableColumnWidths tables.[tableIndex - 1] tableCols || changedSoFar) false

        if changed then
            slideDoc.Save slidePath

        changed

let private isMovableContentPlaceholder =
    isMainContentPlaceholder

/// Fix overlapping table and text placeholders on a single slide.
/// When Pandoc generates a Comparison or Content-with-Caption layout, it sometimes
/// places an orphan graphicFrame (table) that overlaps a body/caption placeholder.
/// This function detects such collisions and moves the non-table placeholder below the table.
let private fixOverlappingTablePlaceholders (rootDir: string) (slidePath: string) =
    let slideDoc = XDocument.Load slidePath
    let slideWidthEmu, slideHeightEmu = getSlideSizeEmu rootDir
    let inheritedTransformSources = getPlaceholderTransformSources slidePath

    let allShapes =
        slideShapeElements tableFixShapeNames slideDoc
        |> Seq.toList

    let shapesWithBounds =
        allShapes
        |> List.choose (fun shape ->
            ensurePlaceholderTransformFromInheritance inheritedTransformSources shape |> ignore
            tryGetShapeBounds shape
            |> Option.map (fun bounds -> shape, bounds))

    let tables =
        shapesWithBounds
        |> List.filter (fun (shape, bounds) ->
            isTableGraphicFrame shape
            && not (isProbablyBackgroundPicture slideWidthEmu slideHeightEmu bounds)
            && not (isWhollyInBottomStrip slideHeightEmu bounds))

    let spCandidates =
        shapesWithBounds
        |> List.filter (fun (shape, _) ->
            shape.Name.LocalName = "sp"
            && isMovableContentPlaceholder (tryGetPlaceholderInfo shape))

    let mutable changed = false

    for (tableShape, tableBounds) in tables do
        let overlaps =
            spCandidates
            |> List.filter (fun (_, textBounds) ->
                horizontallyAligned tableBounds textBounds
                && verticallyOverlaps 1L tableBounds textBounds)

        match overlaps |> List.sortByDescending (fun (_, bounds) -> bounds.Y + bounds.Cy) with
        | [] ->
            ()
        | (textShape, textBounds) :: _ ->
            let tableBottom = effectiveTableBottomEmu tableShape tableBounds
            let newTextY = tableBottom + tableTextGapEmu
            let maxBottom = slideHeightEmu * (100L - bottomStripPct) / 100L
            let textBottom = min (textBounds.Y + textBounds.Cy) maxBottom
            let newTextCy = max 1L (textBottom - newTextY)

            if newTextY < textBottom then
                setShapeVerticalBounds textShape newTextY newTextCy |> ignore
                changed <- true

    if changed then
        slideDoc.Save slidePath

    changed

/// Re-zips a previously extracted PPTX archive when post-processing is complete.
let zipPptx (pptxPath: string) (unzipDirOpt: string option) : string option =
    zipExpandedPptx pptxPath unzipDirOpt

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

/// Fix overlapping table/text placeholders on a slide caused by Pandoc's PPTX writer.
let fixOverlappingTablePlaceholdersInPlace (pptxPath: string) (slideNumber: int) (unzipDirOpt: string option) : string option =
    updateSlideInPlace pptxPath slideNumber (fun rootDir slidePath _ ->
        fixOverlappingTablePlaceholders rootDir slidePath |> ignore
    ) unzipDirOpt

/// Fix overlapping table/text placeholders on all slides in a PPTX.
let fixAllOverlappingTablePlaceholders (pptxPath: string) (unzipDirOpt: string option) : TableOverlapFixResult =
    let unzipDir = unzipPptx pptxPath unzipDirOpt
    let slidesDir = Path.Combine(unzipDir, "ppt", "slides")
    let mutable adjustedSlides = Set.empty

    if Directory.Exists slidesDir then
        let slideFiles =
            Directory.GetFiles(slidesDir, "slide*.xml", SearchOption.TopDirectoryOnly)
            |> Array.choose (fun path ->
                let name = Path.GetFileNameWithoutExtension path
                if startsWithIgnoreCase "slide" name then
                    match Int32.TryParse(name.Substring("slide".Length)) with
                    | true, n -> Some n
                    | _ -> None
                else
                    None)
            |> Array.sort

        for slideNum in slideFiles do
            let slidePath = getSlidePath unzipDir slideNum
            if File.Exists slidePath then
                if fixOverlappingTablePlaceholders unzipDir slidePath then
                    adjustedSlides <- adjustedSlides.Add slideNum
                    printfn "Fixed overlapping table placeholders on slide %d" slideNum

    { UnzipDirOpt = Some unzipDir
      AdjustedSlides = adjustedSlides }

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

let adjustTableColumnsInPlace (pptxPath: string) (slideNumber: int) (tableCols: TableCol list) (unzipDirOpt: string option) : string option =
    updateSlideInPlace pptxPath slideNumber (fun _ slidePath _ ->
        adjustTableColumnsInSlide tableCols slidePath |> ignore
    ) unzipDirOpt

let advanceSlideImageState (state: SlideImageState) (slideMetadata: (int * SlideMetadata) list) =
    (state, slideMetadata)
    ||> List.fold (fun state (_slideNumber, md) ->
        let treeIndex = md.StartIndex |> Option.defaultValue state.TreeIndex

        match md.Tree with
        | None ->
            { state with TreeIndex = treeIndex }
        | Some _ ->
            { state with TreeIndex = treeIndex + 1 })

let addSlideImagesInPlace 
        (paths: SlideImagePaths) 
        (pictureFiles: string array) 
        (pptxPath: string)  
        (res: PreprocessResult)
        (state: SlideImageState) : SlideImageState =
    let treePaths: SlideImageRendering.TreeImagePaths =
        { CacheDir = paths.TreeCacheDir }

    let addImage (index: int) (slideNumber: int) (leftTreePanelPct: int) (unzipDirOpt: string option) =
        if pictureFiles.Length = 0 then
            failwithf $"No JPG files found in directory: {paths.PictureDir}. Please add some JPG images to this directory to make backgrounds and try again."

        let imagePath = pictureFiles.[index % pictureFiles.Length]
        let unzipDirOpt = shrinkSlidePlaceholdersForLeftTreeInPlace pptxPath slideNumber leftTreePanelPct unzipDirOpt
        let treePng = SlideImageRendering.getCachedLeftPanelSlidePng treePaths imagePath leftTreePanelPct
        // printfn "Adding image %s to slide %d" imagePath slideNumber
        addImageToSlideInPlace pptxPath treePng slideNumber unzipDirOpt

    let state =
        ({| UnzipDirOpt = state.UnzipDirOpt; TreeIndex = state.TreeIndex |}, res.SlideMetadata)
        ||> List.fold (fun state (slideNumber, md) ->
            let treeIndex = md.StartIndex |> Option.defaultValue state.TreeIndex

            let unzipDirOpt, nextTreeIndex =
                match md.Tree with
                | None ->
                    state.UnzipDirOpt, treeIndex
                | Some tree ->
                    let imageIndex = tree.Index |> Option.defaultValue treeIndex
                    let unzipDirOpt = addImage imageIndex slideNumber (getWidthPct tree) state.UnzipDirOpt
                    unzipDirOpt, treeIndex + 1

            let unzipDirOpt =
                if md.TableColAdjust.IsEmpty then
                    unzipDirOpt
                else
                    adjustTableColumnsInPlace pptxPath slideNumber md.TableColAdjust unzipDirOpt

            let unzipDirOpt =
                match md.ColAdjust with
                | None -> unzipDirOpt
                | Some colAdjust ->
                    adjustMainPlaceholders pptxPath slideNumber colAdjust unzipDirOpt

            {| UnzipDirOpt = unzipDirOpt; TreeIndex = nextTreeIndex |})

    { UnzipDirOpt = state.UnzipDirOpt
      TreeIndex = state.TreeIndex }
