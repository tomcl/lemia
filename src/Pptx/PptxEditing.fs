module PptxEditing

open System
open System.IO
open System.Xml.Linq
open AppHelpers
open AppTypes
open ErrorHandling
open PptxHelpers
open Utilities

type SlideImagePaths =
    { PictureDir: string
      TreeCacheDir: string }

let private contentShapeNames =
    set [ "sp"; "pic"; "graphicFrame" ]

let private tableFixShapeNames =
    set [ "sp"; "graphicFrame" ]

let private tableShapeNames =
    set [ "graphicFrame" ]

let private singleImageTreeHeightEmu = 3394800L // 9.43cm

let private isImageShape (shape: XElement) =
    shape.Name.LocalName = "pic"

let private isTableGraphicFrameShape (shape: XElement) =
    shape.Name.LocalName = "graphicFrame"
    && shape.Descendants(xname aNs "tbl") |> Seq.isEmpty |> not

let private tryMaxOrNone (values: seq<int64>) =
    values
    |> Seq.fold (fun acc value ->
        match acc with
        | None -> Some value
        | Some current -> Some(max current value)) None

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

let private tryGetTableGridCols (tableShape: XElement) =
    tableShape.Descendants(xname aNs "tbl")
    |> Seq.tryHead
    |> Option.bind (fun tbl -> tbl.Element(xname aNs "tblGrid") |> Option.ofObj)
    |> Option.map (fun tableGrid -> tableGrid.Elements(xname aNs "gridCol") |> Seq.toArray)
    |> Option.filter (fun cols -> cols.Length > 0)

let private setGridColumnWidths (gridCols: XElement array) (widths: int64 array) =
    let mutable changed = false

    Array.zip gridCols widths
    |> Array.iter (fun (col, width) ->
        let currentWidth = tryGetInt64Attr "w" col |> Option.defaultValue 0L
        if currentWidth <> width then
            col.SetAttributeValue(XName.Get "w", width)
            changed <- true)

    changed

let private scaleTableColumnsForWidthChange (tableShape: XElement) (oldWidth: int64) (newWidth: int64) =
    if oldWidth <= 0L || newWidth <= 0L then
        false
    else
        match tryGetTableGridCols tableShape with
        | None ->
            false
        | Some gridCols ->
            let currentWidths =
                gridCols
                |> Array.map (fun col -> tryGetInt64Attr "w" col |> Option.defaultValue 0L)

            let currentTotal =
                match Array.sum currentWidths with
                | total when total > 0L -> total
                | _ -> int64 gridCols.Length

            let targetTotal =
                max 1L (int64 (Math.Round(decimal currentTotal * decimal newWidth / decimal oldWidth, MidpointRounding.AwayFromZero)))

            let rawWidths = currentWidths |> Array.map (fun width -> decimal width * decimal targetTotal / decimal currentTotal)
            let baseWidths = rawWidths |> Array.map (fun raw -> int64 (Math.Floor raw))
            let remainder = int (targetTotal - Array.sum baseWidths)
            let widths = Array.copy baseWidths

            rawWidths
            |> Array.mapi (fun i raw -> i, raw - decimal baseWidths.[i])
            |> Array.sortByDescending snd
            |> Array.truncate remainder
            |> Array.iter (fun (i, _) -> widths.[i] <- widths.[i] + 1L)

            setGridColumnWidths gridCols widths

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

/// Returns true if a graphicFrame element contains an a:tbl (i.e. it is a table).
let private isTableGraphicFrame (shape: XElement) =
    isTableGraphicFrameShape shape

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
        |> Option.defaultWith (fun () -> raisePresentationBuildError (UnknownError "Expected a:tbl inside table graphicFrame."))

    let gridCols =
        tryGetTableGridCols tableShape
        |> Option.defaultWith (fun () -> raisePresentationBuildError (UnknownError "Expected at least one a:gridCol inside a:tblGrid."))

    let duplicateCols =
        tableCols
        |> List.countBy _.ColIndex
        |> List.filter (fun (_, count) -> count > 1)

    match duplicateCols with
    | (colIndex, _) :: _ ->
        let message = $"Multiple column width adjustments were provided for table {tableCols.Head.TableIndex} column {colIndex}."
        raiseStandardErrorSameMessage PptxFileError message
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
            let message = $"Table {tc.TableIndex} column {tc.ColIndex} was requested, but the slide table has only {gridCols.Length} columns."
            raiseStandardErrorSameMessage PptxFileError message)

    let specifiedPct = specified |> List.sumBy _.ColAdjust
    let specifiedByIndex = specified |> List.map (fun tc -> tc.ColIndex - 1, tc.ColAdjust) |> Map.ofList
    let unspecifiedIndexes = [ 0 .. gridCols.Length - 1 ] |> List.filter (fun i -> not (specifiedByIndex.ContainsKey i))

    if specifiedPct > 100 then
        let message = $"Specified table column widths add up to {specifiedPct} percent for table {tableCols.Head.TableIndex}. They must not exceed 100 percent."
        raiseStandardErrorSameMessage PptxFileError message

    if unspecifiedIndexes.IsEmpty && specifiedPct <> 100 then
        let message = $"Specified table column widths add up to {specifiedPct} percent for table {tableCols.Head.TableIndex}. When all columns are specified they must add up to 100 percent."
        raiseStandardErrorSameMessage PptxFileError message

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

    setGridColumnWidths gridCols widths

let private setTableWidthScale (tableShape: XElement) (widthAdjust: int) =
    let xfrm =
        tableShape.Element(xname pNs "xfrm")
        |> Option.ofObj
        |> Option.defaultWith (fun () -> raisePresentationBuildError (UnknownError "Expected p:xfrm inside table graphicFrame."))

    let off =
        xfrm.Element(xname aNs "off")
        |> Option.ofObj
        |> Option.defaultWith (fun () -> raisePresentationBuildError (UnknownError "Expected a:off inside table graphicFrame transform."))

    let ext =
        xfrm.Element(xname aNs "ext")
        |> Option.ofObj
        |> Option.defaultWith (fun () -> raisePresentationBuildError (UnknownError "Expected a:ext inside table graphicFrame transform."))

    let currentX =
        tryGetInt64Attr "x" off
        |> Option.defaultWith (fun () -> raisePresentationBuildError (UnknownError "Expected x on table graphicFrame transform."))

    let currentCx =
        tryGetInt64Attr "cx" ext
        |> Option.defaultWith (fun () -> raisePresentationBuildError (UnknownError "Expected positive cx on table graphicFrame transform."))

    let scaledCx =
        int64 (Math.Round(decimal currentCx * decimal widthAdjust / 100m, MidpointRounding.AwayFromZero))
        |> max 1L

    let scaledX =
        currentX + ((currentCx - scaledCx) / 2L)

    let columnsChanged =
        scaleTableColumnsForWidthChange tableShape currentCx scaledCx

    let xAttrName = XName.Get "x"
    let cxAttrName = XName.Get "cx"

    let positionChanged =
        match off.Attribute xAttrName with
        | null ->
            off.SetAttributeValue(xAttrName, scaledX)
            true
        | attr when attr.Value = string scaledX ->
            false
        | _ ->
            off.SetAttributeValue(xAttrName, scaledX)
            true

    let widthChanged =
        match ext.Attribute cxAttrName with
        | null ->
            ext.SetAttributeValue(cxAttrName, scaledCx)
            true
        | attr when attr.Value = string scaledCx ->
            false
        | _ ->
            ext.SetAttributeValue(cxAttrName, scaledCx)
            true

    positionChanged || widthChanged || columnsChanged

let private adjustTablesInSlide (tableWidths: TableWidth list) (tableCols: TableCol list) (slidePath: string) =
    match tableWidths, tableCols with
    | [], [] ->
        false
    | _ ->
        let slideDoc = XDocument.Load slidePath
        let tables =
            slideShapeElements tableShapeNames slideDoc
            |> Seq.filter isTableGraphicFrame
            |> Seq.toArray

        let changedByWidth =
            tableWidths
            |> List.fold (fun changedSoFar tableWidth ->
                if tableWidth.TableIndex <= 0 || tableWidth.TableIndex > tables.Length then
                    let message = $"Table {tableWidth.TableIndex} was requested, but slide '{slidePath}' has only {tables.Length} table(s)."
                    raiseStandardErrorSameMessage PptxFileError message

                setTableWidthScale tables.[tableWidth.TableIndex - 1] tableWidth.WidthAdjust || changedSoFar) false

        let changedByCols =
            tableCols
            |> List.groupBy _.TableIndex
            |> List.fold (fun changedSoFar (tableIndex, tableCols) ->
                if tableIndex <= 0 || tableIndex > tables.Length then
                    let message = $"Table {tableIndex} was requested, but slide '{slidePath}' has only {tables.Length} table(s)."
                    raiseStandardErrorSameMessage PptxFileError message

                setTableColumnWidths tables.[tableIndex - 1] tableCols || changedSoFar) false

        let changed = changedByWidth || changedByCols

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

/// Fix overlapping table/text placeholders on a slide caused by Pandoc's PPTX writer.
let fixOverlappingTablePlaceholdersInPlace (pptxPath: string) (slideNumber: int) (unzipDirOpt: string option) : string option =
    updateSlideInPlace pptxPath slideNumber (fun rootDir slidePath _ ->
        fixOverlappingTablePlaceholders rootDir slidePath |> ignore
    ) unzipDirOpt

/// Fix overlapping table/text placeholders on all slides in a PPTX.
let fixAllOverlappingTablePlaceholders (state: PresentationPostProcessState) =
    let slidesDir = Path.Combine(state.UnzipDir, "ppt", "slides")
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
            let slidePath = getSlidePath state.UnzipDir slideNum
            if File.Exists slidePath then
                if fixOverlappingTablePlaceholders state.UnzipDir slidePath then
                    adjustedSlides <- adjustedSlides.Add slideNum
                    log state.Log $"Fixed overlapping table placeholders on slide {slideNum}"

    { state with AdjustedSlides = adjustedSlides }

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

let adjustTableColumnsInPlace (pptxPath: string) (slideNumber: int) (tableWidths: TableWidth list) (tableCols: TableCol list) (unzipDirOpt: string option) : string option =
    updateSlideInPlace pptxPath slideNumber (fun _ slidePath _ ->
        adjustTablesInSlide tableWidths tableCols slidePath |> ignore
    ) unzipDirOpt

let advanceSlideImageState (state: BuildState) (slideMetadata: Map<int, ResolvedOutputSlideData>) =
    slideMetadata
    |> Map.fold (fun state _slideNumber md ->
        let treeIndex =
            md.SlideMeta
            |> Option.bind _.StartIndex
            |> Option.defaultValue state.TreeIndex

        match md.SlideMeta |> Option.bind _.Tree with
        | None ->
            { state with TreeIndex = treeIndex }
        | Some _ ->
            { state with TreeIndex = treeIndex + 1 }) state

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
    let final = slideMdMap |> Map.fold stepSlide initial

    { state with
        UnzipDir = final.UnzipDir
        SlideImageState = { state.SlideImageState with TreeIndex = final.TreeIndex } }
