module PptxFlow

// Stacked columns: slides where a column has text (or another table or picture) below a table
// or picture. Pandoc drops what comes below, except in its "Comparison" layout, so
// `MarkdownCreation` forces that layout by starting each column with a marker paragraph.
// Pandoc then puts all the shapes of a column on top of each other. This module:
//   1. `prepareStackedSlidesInAllSlides`: removes the markers, and turns the slide back into an
//      ordinary one- or two-column slide, with every shape in its own column.
//   2. `stackColumns`: chooses the text size, measures every shape, and stacks each column. It
//      runs in place of autosize, because the shapes of a column share its height.

open System
open System.IO
open System.Xml.Linq
open AppHelpers
open AppTypes
open DefaultParameters
open ErrorHandling
open MarkdownCreation
open PptxFonts
open PptxHelpers
open PptxSlideModel
open TextPlaceholderMeasurement
open XmlHelpers

let private contentShapeNames = set [ "sp"; "pic"; "graphicFrame" ]

let private gapEmu = 72000L

/// Table cell margins, when the cell does not set them.
let private cellVerticalMarginsEmu = 2L * 45720L

/// Pictures are made smaller before text is, but one picture not below this fraction of the
/// column height, and all the pictures in a column together not below `minAllPicturesFraction`.
let private minPictureFraction = 0.35
let private minAllPicturesFraction = 0.5

let private textSizeStepPts = 0.5

let private emuPerPt = 12700.0

/// Text is measured in a slightly narrower box than its own, because PowerPoint wraps some lines
/// that measure as only just fitting. A line too few would put the text on top of the next shape.
let private textWidthSafety = 0.98

/// Pandoc's code font is Courier (0.60 em wide), but code is measured as Consolas (0.55 em).
let private codeWidthCorrection = 0.55 / 0.60

let private ptToEmu (pts: float) = int64 (Math.Ceiling(pts * emuPerPt))

type StackResult =
    { TextPts: float
      /// Height of the fullest column's contents as a fraction of the height available. Above 1.0 it overflows.
      Fullness: float }

let private mainShapes (slideHeightEmu: int64) (slideDoc: XDocument) =
    slideShapeElements contentShapeNames slideDoc
    |> Seq.filter (fun shape ->
        let isMain =
            match tryGetPlaceholderInfo shape with
            | None -> true
            | info -> isMainContentPlaceholder info
        let isFooter = tryGetShapeBounds shape |> Option.exists (isWhollyInBottomStrip slideHeightEmu)
        isMain && not isFooter)
    |> Seq.toList

let private paragraphText (paragraph: XElement) =
    paragraph.Descendants(xname aNs "t") |> Seq.map _.Value |> String.concat ""

/// Removes the shape, with the `mc:AlternateContent` that Pandoc puts round shapes containing math.
let private removeShape (shape: XElement) =
    shape.AncestorsAndSelf()
    |> Seq.takeWhile (fun el -> el.Name.LocalName <> "spTree")
    |> Seq.last
    |> _.Remove()

/// Removes the marker paragraph if the shape starts a column. Returns true if there was one.
let private removeMarker (shape: XElement) =
    match shape.Element(xname pNs "txBody") with
    | null -> false
    | txBody ->
        match txBody.Elements(xname aNs "p") |> Seq.tryFind (fun p -> (paragraphText p).Trim() = columnStartMarker) with
        | None -> false
        | Some paragraph ->
            paragraph.Remove()
            if txBody.Elements(xname aNs "p") |> Seq.isEmpty then removeShape shape
            true

/// Pandoc writes a plain code block as one run with newlines in it, which are not measured.
let private useLineBreaks (shape: XElement) =
    let multiline =
        shape.Descendants(xname aNs "r")
        |> Seq.filter (fun run -> run.Elements(xname aNs "t") |> Seq.exists (fun t -> t.Value.Contains '\n'))
        |> Seq.toList

    for run in multiline do
        let text = run.Element(xname aNs "t").Value.TrimEnd '\n'
        text.Split '\n'
        |> Array.mapi (fun index line ->
            let lineRun = XElement run
            lineRun.Element(xname aNs "t").Value <- line
            let props = run.Element(xname aNs "rPr") |> Option.ofObj |> Option.map (fun rPr -> box (XElement rPr)) |> Option.toArray
            [| if index > 0 then box (XElement(xname aNs "br", props))
               box lineRun |])
        |> Array.concat
        |> run.ReplaceWith

let private setPlaceholder (index: int) (isTwoColumn: bool) (shape: XElement) =
    shape.Descendants(xname pNs "ph")
    |> Seq.tryHead
    |> Option.iter (fun ph ->
        ph.RemoveAttributes()
        ph.SetAttributeValue(XName.Get "idx", index)
        if isTwoColumn then ph.SetAttributeValue(XName.Get "sz", "half"))

let private setBounds (target: TargetBounds) (shape: XElement) =
    let oldWidth = tryGetShapeBounds shape |> Option.map _.Cx
    setShapeHorizontalBounds shape target.X target.Cx |> ignore
    setShapeVerticalBounds shape target.Y target.Cy |> ignore
    match oldWidth with
    | Some width when isTableGraphicFrameShape shape && width <> target.Cx ->
        PptxTables.scaleTableColumnsForWidthChange shape width target.Cx |> ignore
    | _ -> ()

let private prepareStackedSlide (rootDir: string) (slidePath: string) (data: ResolvedOutputSlideData) =
    let isTwoColumn = match data.Layout with TwoColumn _ -> true | _ -> false
    setSlideLayout rootDir slidePath (if isTwoColumn then "twoObj" else "obj")

    let slideDoc = XDocument.Load slidePath
    let _, slideHeightEmu = getSlideSizeEmu rootDir

    // the shapes are in reading order: each marker starts the next column
    let _, columnOfShape =
        ((0, []), mainShapes slideHeightEmu slideDoc)
        ||> List.fold (fun (column, acc) shape ->
            let column = if removeMarker shape then column + 1 else column
            column, (shape, column) :: acc)

    let inherited = getPlaceholderTransformSources slidePath
    let bounds = PptxLayout.readLayoutInheritedBounds data.Layout inherited

    for shape, column in columnOfShape do
        // a shape that held only the marker has gone
        if not (isNull shape.Document) then
            let index = if isTwoColumn then column else 1
            setPlaceholder index isTwoColumn shape
            useLineBreaks shape
            ensurePlaceholderTransformFromInheritance inherited shape |> ignore
            let target =
                if not isTwoColumn then bounds.SoleMainBounds
                elif column = 1 then bounds.LeftMainBounds
                else bounds.RightMainBounds
            target |> Option.iter (fun target -> setBounds target shape)

    // Pandoc repeats ids within a column, and text is measured and sized by id
    PptxIdentity.makeShapeIdsUnique slideDoc
    slideDoc.Save slidePath

/// Must run before any pass that uses the slide's layout or shape positions.
let prepareStackedSlidesInAllSlides (state: PresentationPostProcessState) =
    for slideNumber, data in state.SourceData.ResolvedSlideData do
        if layoutNeedsStacking data.Layout then
            prepareStackedSlide state.UnzipDir (getSlidePath state.UnzipDir slideNumber) data

    state

/// Width to measure text at: narrower the more of the text is in the code font.
let private measuringWidthPts (widthPts: float) (txBody: XElement) =
    let length (runs: XElement seq) = runs |> Seq.sumBy (fun run -> (paragraphText run).Length)
    let runs = txBody.Descendants(xname aNs "r") |> Seq.toList
    let isCode (run: XElement) =
        run.Descendants(xname aNs "latin")
        |> Seq.exists (fun latin -> tryGetAttrValue "typeface" latin |> Option.exists _.StartsWith("Courier"))
    let codeShare = float (runs |> List.filter isCode |> length) / float (max 1 (length runs))
    widthPts * (1.0 - codeShare * (1.0 - codeWidthCorrection))

/// Height of each row, as PowerPoint will draw it. PowerPoint only makes a row higher than its
/// `h` when it draws the slide, so heights in the file say nothing about where the table ends.
let measureTableRowsEmu (tablePts: float) (tableShape: XElement) : (XElement * int64) list =
    let table = tableShape.Descendants(xname aNs "tbl") |> Seq.head
    let intAttr name el = tryGetInt64Attr name el |> Option.defaultValue 0L
    let columnWidths =
        table.Descendants(xname aNs "gridCol") |> Seq.map (intAttr "w") |> Seq.toArray
    let hasBoldHeader =
        table.Element(xname aNs "tblPr")
        |> Option.ofObj
        |> Option.bind (tryGetAttrValue "firstRow")
        |> Option.exists (fun value -> value = "1" || value = "true")

    let cellHeightPts isHeader (cell: XElement) width =
        match cell.Element(xname aNs "txBody") with
        | null -> 0.0
        | txBody ->
            // the table style makes the header bold, so the bold is not in the text itself
            let measured = XElement txBody
            if isHeader && hasBoldHeader then
                for run in measured.Descendants(xname aNs "r") |> Seq.toList do
                    (getOrCreateRunProps run).SetAttributeValue(XName.Get "b", "1")
            measureTextBodyHeightAndLineCountPts (fun _ _ -> tablePts) 1.0 0.0 0.0 (measuringWidthPts (float width / emuPerPt) measured) [] measured
            |> fst

    table.Elements(xname aNs "tr")
    |> Seq.mapi (fun rowIndex row ->
        let textHeight =
            row.Elements(xname aNs "tc")
            |> Seq.mapi (fun columnIndex cell ->
                let span = tryGetInt64Attr "gridSpan" cell |> Option.map int |> Option.defaultValue 1
                let width = columnWidths |> Seq.skip (min columnIndex columnWidths.Length) |> Seq.truncate span |> Seq.sum
                cellHeightPts (rowIndex = 0) cell width)
            |> Seq.fold max 0.0
        row, max (intAttr "h" row) (ptToEmu textHeight + cellVerticalMarginsEmu))
    |> Seq.toList

type private ColumnShape =
    | TextShape of TextPlaceholderId * XElement
    | TableShape of XElement * height: int64
    | PictureShape of ShapeBounds

type private Column =
    { Target: TargetBounds
      /// `fontadjust` for this column, in percent.
      FontAdjustPct: int
      Shapes: ColumnShape list }

let private columnsOf (data: ResolvedOutputSlideData) (fontSizing: SlideFontSizing) (paths: SlidePaths) (model: SlideTextModel) =
    let meta = data.SlideMeta |> Option.defaultValue SlideMeta.empty
    let slideWidth, slideHeight = getSlideSizeEmu paths.RootDir
    let targets =
        PptxLayout.readLayoutInheritedBounds data.Layout model.InheritedTransformSources
        |> PptxLayout.computeTargetBounds data.Layout meta slideWidth slideHeight

    let toColumnShape (shape: XElement) =
        match shape.Name.LocalName, tryGetTextPlaceholderId shape with
        | "sp", Some id -> Some(TextShape(id, shape))
        | "graphicFrame", _ when isTableGraphicFrameShape shape ->
            let rows = measureTableRowsEmu fontSizing.FontSizes.TablePts shape
            for row, height in rows do row.SetAttributeValue(XName.Get "h", height)
            Some(TableShape(shape, rows |> List.sumBy snd))
        | "pic", _ -> tryGetShapeBounds shape |> Option.map PictureShape
        | _ -> None

    let shapes =
        mainShapes slideHeight model.SlideDoc
        |> List.choose (fun shape -> tryGetShapeBounds shape |> Option.map (fun bounds -> shape, bounds))
        |> List.filter (fun (_, bounds) -> not (isProbablyBackgroundPicture slideWidth slideHeight bounds))

    let column adjust target isInColumn =
        let general = meta.FontAdjustPct |> Option.defaultValue 0
        { Target = target
          FontAdjustPct = general + (adjust |> Option.defaultValue 0)
          Shapes = shapes |> List.filter (snd >> isInColumn) |> List.choose (fst >> toColumnShape) }

    match targets.LeftMainTarget, targets.RightMainTarget, targets.SoleMainTarget with
    | Some left, Some right, _ ->
        let divider = (left.X + left.Cx + right.X) / 2L
        let isLeft (bounds: ShapeBounds) = bounds.X + bounds.Cx / 2L < divider
        [ column meta.FontAdjustLHSPct left isLeft
          column meta.FontAdjustRHSPct right (isLeft >> not) ]
    | _, _, Some sole -> [ column None sole (fun _ -> true) ]
    | _ -> raisePresentationBuildError (UnknownError "The slide layout has no place for the slide's content.")

let private columnSizing (fontSizing: SlideFontSizing) (textPts: float) (column: Column) =
    fontSizingAtTextPts fontSizing (max 0.1 (textPts * (1.0 + float column.FontAdjustPct / 100.0)))

let private textHeightEmu (sizing: SlideFontSizing) (model: SlideTextModel) (targetWidthEmu: int64) (shape: XElement) =
    let txBody = shape.Element(xname pNs "txBody")
    let width = measuringWidthPts (textWidthSafety * float targetWidthEmu / emuPerPt) txBody
    let content, _ = measureShapeText sizing width model txBody
    ptToEmu (content + textBodyVerticalInsetsPts txBody)

/// Height of everything in the column that is not a picture, including gaps.
let private fixedHeightEmu fontSizing model textPts (column: Column) =
    let sizing = columnSizing fontSizing textPts column
    let shapesHeight =
        column.Shapes
        |> List.sumBy (function
            | TextShape(_, shape) -> textHeightEmu sizing model column.Target.Cx shape
            | TableShape(_, height) -> height
            | PictureShape _ -> 0L)
    shapesHeight + gapEmu * int64 (max 0 (column.Shapes.Length - 1))

let private pictureHeights (column: Column) =
    column.Shapes |> List.choose (function PictureShape bounds -> Some bounds.Cy | _ -> None)

let private minPictureHeightEmu (column: Column) =
    let fraction limit = int64 (float column.Target.Cy * limit)
    pictureHeights column
    |> List.sumBy (min (fraction minPictureFraction))
    |> min (fraction minAllPicturesFraction)

let private placeColumn fontSizing (model: SlideTextModel) textPts (column: Column) =
    let sizing = columnSizing fontSizing textPts column
    let natural = pictureHeights column |> List.sum
    let room = max (minPictureHeightEmu column) (column.Target.Cy - fixedHeightEmu fontSizing model textPts column)
    let pictureScale = if natural > 0L then min 1.0 (float room / float natural) else 1.0

    (column.Target.Y, column.Shapes)
    ||> List.fold (fun y shape ->
        let height =
            match shape with
            | TextShape(id, el) ->
                applyFontSizesToPlaceholder id sizing model |> ignore
                let height = textHeightEmu sizing model column.Target.Cx el
                setShapeVerticalBounds el y height |> ignore
                height
            | TableShape(el, height) ->
                setShapeVerticalBounds el y height |> ignore
                height
            | PictureShape bounds ->
                let height = int64 (float bounds.Cy * pictureScale)
                let width = int64 (float bounds.Cx * pictureScale)
                setShapeHorizontalBounds bounds.Shape (bounds.X + (bounds.Cx - width) / 2L) width |> ignore
                setShapeVerticalBounds bounds.Shape y height |> ignore
                height
        y + height + gapEmu)
    |> ignore

/// Stacks every column of a prepared slide. Text on the slide becomes smaller, in all columns
/// alike, until the fullest column fits. It keeps its size if `canShrinkText` is false.
let stackColumns (canShrinkText: bool) (data: ResolvedOutputSlideData) (fontSizing: SlideFontSizing) (paths: SlidePaths) (model: SlideTextModel) : StackResult =
    let columns = columnsOf data fontSizing paths model
    let maxPts = fontSizing.FontSizes.TextPts

    let fullness textPts =
        columns
        |> List.map (fun column ->
            float (fixedHeightEmu fontSizing model textPts column + minPictureHeightEmu column) / float (max 1L column.Target.Cy))
        |> List.fold max 0.0

    let sizes =
        if canShrinkText then
            [ maxPts .. -textSizeStepPts .. min maxPts textPlaceholderAutosizeDefaults.MinFontPts ]
        else
            [ maxPts ]

    let textPts =
        sizes
        |> List.tryFind (fun pts -> fullness pts <= 1.0)
        |> Option.defaultValue (List.last sizes)

    let result = { TextPts = textPts; Fullness = fullness textPts }
    columns |> List.iter (placeColumn fontSizing model textPts)
    result
