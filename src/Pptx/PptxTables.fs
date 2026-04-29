module PptxTables

// PPTX post-processing pass for table manipulation: per-column width adjustment from slide
// metadata (`setTableColumnWidths`), whole-table width scaling (`setTableWidthScale`),
// auto-row height estimation, and a heuristic fix for Pandoc-generated overlapping
// table/text placeholders (`fixOverlappingTablePlaceholders`). The two-column placeholder
// rebalance in `PptxEditing` reuses `scaleTableColumnsForWidthChange` from here.

open System
open System.Xml.Linq
open AppTypes
open ErrorHandling
open PptxHelpers
open Utilities

let private tableFixShapeNames =
    set [ "sp"; "graphicFrame" ]

let private tableShapeNames =
    set [ "graphicFrame" ]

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

let scaleTableColumnsForWidthChange (tableShape: XElement) (oldWidth: int64) (newWidth: int64) =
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
            let cellParagraphCounts =
                row.Elements(xname aNs "tc")
                |> Seq.map (fun cell ->
                    cell.Descendants(xname aNs "p")
                    |> Seq.length
                    |> max 1)
            (1, cellParagraphCounts)
            ||> Seq.fold max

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
            |> Seq.filter isTableGraphicFrameShape
            |> Seq.toArray

        let changedByWidth =
            (false, tableWidths)
            ||> List.fold (fun changedSoFar tableWidth ->
                if tableWidth.TableIndex <= 0 || tableWidth.TableIndex > tables.Length then
                    let message = $"Table {tableWidth.TableIndex} was requested, but slide '{slidePath}' has only {tables.Length} table(s)."
                    raiseStandardErrorSameMessage PptxFileError message

                setTableWidthScale tables.[tableWidth.TableIndex - 1] tableWidth.WidthAdjust || changedSoFar)

        let changedByCols =
            let colsByTable = tableCols |> List.groupBy _.TableIndex
            (false, colsByTable)
            ||> List.fold (fun changedSoFar (tableIndex, tableCols) ->
                if tableIndex <= 0 || tableIndex > tables.Length then
                    let message = $"Table {tableIndex} was requested, but slide '{slidePath}' has only {tables.Length} table(s)."
                    raiseStandardErrorSameMessage PptxFileError message

                setTableColumnWidths tables.[tableIndex - 1] tableCols || changedSoFar)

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
            isTableGraphicFrameShape shape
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

/// Fix overlapping table/text placeholders on a slide caused by Pandoc's PPTX writer.
let fixOverlappingTablePlaceholdersInPlace (pptxPath: string) (slideNumber: int) (unzipDirOpt: string option) : string option =
    updateSlideInPlace pptxPath slideNumber (fun rootDir slidePath _ ->
        fixOverlappingTablePlaceholders rootDir slidePath |> ignore
    ) unzipDirOpt

/// Fix overlapping table/text placeholders on all slides in a PPTX.
let fixAllOverlappingTablePlaceholders (state: PresentationPostProcessState) =
    let mutable adjustedSlides = Set.empty

    for slideNum, slidePath in slideFilesByNumber state.UnzipDir do
        if fixOverlappingTablePlaceholders state.UnzipDir slidePath then
            adjustedSlides <- adjustedSlides.Add slideNum
            log state.Log $"Fixed overlapping table placeholders on slide {slideNum}"

    { state with AdjustedSlides = adjustedSlides }

let adjustTableColumnsInPlace (pptxPath: string) (slideNumber: int) (tableWidths: TableWidth list) (tableCols: TableCol list) (unzipDirOpt: string option) : string option =
    updateSlideInPlace pptxPath slideNumber (fun _ slidePath _ ->
        adjustTablesInSlide tableWidths tableCols slidePath |> ignore
    ) unzipDirOpt
