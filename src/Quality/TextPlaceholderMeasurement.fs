module TextPlaceholderMeasurement

open System
open System.Globalization
open System.Windows
open System.Windows.Media
open System.Xml.Linq
open BuildTypes
open DefaultParameters
open PptxHelpers
open Utilities

type TextPlaceholderMeasurement =
    { PlaceholderName: string
      AvailableHeightEmu: int64
      ContentHeightEmu: int64 }

type private TextRunMeasurement =
    { Text: string
      FontPts: float
      TypefaceName: string
      Weight: FontWeight
      Style: FontStyle }

let private emuPerInch = 914400.0
let private pointsPerInch = 72.0
let private dipPerInch = 96.0

let private emuToDip (emu: int64) =
    float emu * dipPerInch / emuPerInch

let private pointsToDip (points: float) =
    points * dipPerInch / pointsPerInch

let private dipToEmu (dip: float) =
    int64 (Math.Round(dip * emuPerInch / dipPerInch, MidpointRounding.AwayFromZero))

let private tryGetAttrValue (name: string) (el: XElement) =
    let attr = el.Attribute(XName.Get name)
    if isNull attr then None else Some attr.Value

let private tryGetShapeName (shape: XElement) =
    let nvName =
        match shape.Name.LocalName with
        | "sp" -> "nvSpPr"
        | "pic" -> "nvPicPr"
        | "graphicFrame" -> "nvGraphicFramePr"
        | _ -> ""

    if String.IsNullOrWhiteSpace nvName then
        None
    else
        let nv = shape.Element(xname pNs nvName)
        if isNull nv then None
        else
            let cNvPr = nv.Element(xname pNs "cNvPr")
            if isNull cNvPr then None else tryGetAttrValue "name" cNvPr

let private isVisibleParagraph (paragraph: XElement) =
    paragraph.Descendants(xname aNs "t")
    |> Seq.exists (fun text -> not (String.IsNullOrWhiteSpace text.Value))
    || paragraph.Descendants() |> Seq.exists (fun el -> el.Name.LocalName = "oMath" || el.Name.LocalName = "m")

let private normalizeText (text: string) =
    if String.IsNullOrWhiteSpace text then ""
    else
        text.Split([| ' '; '\t'; '\r'; '\n' |], StringSplitOptions.RemoveEmptyEntries)
        |> String.concat " "

let private paragraphFontPts (defaultTextPts: float) (paragraph: XElement) =
    let runSizes =
        paragraph.Descendants(xname aNs "rPr")
        |> Seq.choose (fun rPr ->
            match tryGetAttrValue "sz" rPr with
            | Some value ->
                match Int32.TryParse value with
                | true, size -> Some(float size / 100.0)
                | _ -> None
            | None -> None)
        |> Seq.toList

    match runSizes with
    | [] -> defaultTextPts
    | xs -> xs |> List.max

let private paragraphTypeface (paragraph: XElement) =
    paragraph.Descendants(xname aNs "rPr")
    |> Seq.choose (fun rPr ->
        let latin = rPr.Element(xname aNs "latin")
        if isNull latin then None else tryGetAttrValue "typeface" latin)
    |> Seq.tryHead
    |> Option.defaultValue "Arial"

let private runTypefaceName (fallbackTypeface: string) (runLike: XElement) =
    let directRPr = runLike.Element(xname aNs "rPr")

    match directRPr with
    | null -> fallbackTypeface
    | rPr ->
        let latin = rPr.Element(xname aNs "latin")
        if isNull latin then fallbackTypeface
        else tryGetAttrValue "typeface" latin |> Option.defaultValue fallbackTypeface

let private runFontPts (fallbackPts: float) (runLike: XElement) =
    let directRPr = runLike.Element(xname aNs "rPr")

    match directRPr with
    | null -> fallbackPts
    | rPr ->
        match tryGetAttrValue "sz" rPr with
        | Some value ->
            match Int32.TryParse value with
            | true, size -> float size / 100.0
            | _ -> fallbackPts
        | None -> fallbackPts

let private runWeight (runLike: XElement) =
    let directRPr = runLike.Element(xname aNs "rPr")

    match directRPr with
    | null -> FontWeights.Normal
    | rPr when tryGetAttrValue "b" rPr = Some "1" -> FontWeights.Bold
    | _ -> FontWeights.Normal

let private runStyle (runLike: XElement) =
    let directRPr = runLike.Element(xname aNs "rPr")

    match directRPr with
    | null -> FontStyles.Normal
    | rPr when tryGetAttrValue "i" rPr = Some "1" -> FontStyles.Italic
    | _ -> FontStyles.Normal

let private paragraphRuns (defaultTextPts: float) (paragraph: XElement) =
    let fallbackTypeface = paragraphTypeface paragraph

    paragraph.Elements()
    |> Seq.choose (fun el ->
        match el.Name with
        | name when name = xname aNs "r" || name = xname aNs "fld" ->
            let text =
                el.Descendants(xname aNs "t")
                |> Seq.map _.Value
                |> String.concat ""
                |> normalizeText

            if String.IsNullOrWhiteSpace text then
                None
            else
                Some
                    { Text = text
                      FontPts = runFontPts defaultTextPts el
                      TypefaceName = runTypefaceName fallbackTypeface el
                      Weight = runWeight el
                      Style = runStyle el }
        | _ when el.Name.LocalName = "m" || el.Name.LocalName = "oMath" ->
            let text =
                el.Descendants()
                |> Seq.filter (fun node -> node.Name.LocalName = "t")
                |> Seq.map _.Value
                |> String.concat ""
                |> normalizeText
                |> fun mathText -> if String.IsNullOrWhiteSpace mathText then "M" else mathText

            Some
                { Text = text
                  FontPts = defaultTextPts * textPlaceholderMathLineHeightFactor
                  TypefaceName = fallbackTypeface
                  Weight = FontWeights.Normal
                  Style = FontStyles.Normal }
        | _ -> None)
    |> Seq.toList

let private paragraphWeight (paragraph: XElement) =
    let isBold =
        paragraph.Descendants(xname aNs "rPr")
        |> Seq.exists (fun rPr -> tryGetAttrValue "b" rPr = Some "1")

    if isBold then FontWeights.Bold else FontWeights.Normal

let private paragraphStyle (paragraph: XElement) =
    let isItalic =
        paragraph.Descendants(xname aNs "rPr")
        |> Seq.exists (fun rPr -> tryGetAttrValue "i" rPr = Some "1")

    if isItalic then FontStyles.Italic else FontStyles.Normal

let private paragraphIndentDip (paragraph: XElement) =
    let pPr = paragraph.Element(xname aNs "pPr")

    if isNull pPr then
        0.0
    else
        let marL = tryGetAttrValue "marL" pPr |> Option.bind (fun v -> match Int64.TryParse v with | true, n -> Some n | _ -> None) |> Option.defaultValue 0L
        let indent = tryGetAttrValue "indent" pPr |> Option.bind (fun v -> match Int64.TryParse v with | true, n -> Some n | _ -> None) |> Option.defaultValue 0L
        emuToDip (max 0L (marL + indent))

let private measureParagraphHeightDip (defaultTextPts: float) (availableWidthDip: float) (paragraph: XElement) =
    let runs = paragraphRuns defaultTextPts paragraph

    if List.isEmpty runs then
        0.0
    else
        let concatenatedText = runs |> List.map _.Text |> String.concat " "
        let baseRun = runs |> List.head
        let typeface = Typeface(FontFamily(baseRun.TypefaceName), paragraphStyle paragraph, paragraphWeight paragraph, FontStretches.Normal)
        let maxTextWidth = max 1.0 (availableWidthDip - paragraphIndentDip paragraph)
        let formattedText = FormattedText(concatenatedText, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, typeface, pointsToDip baseRun.FontPts, Brushes.Black, 1.0)

        let mutable start = 0
        for run in runs do
            formattedText.SetFontFamily(FontFamily(run.TypefaceName), start, run.Text.Length)
            formattedText.SetFontSize(pointsToDip run.FontPts, start, run.Text.Length)
            formattedText.SetFontWeight(run.Weight, start, run.Text.Length)
            formattedText.SetFontStyle(run.Style, start, run.Text.Length)
            start <- start + run.Text.Length + 1

        formattedText.MaxTextWidth <- maxTextWidth
        formattedText.MaxTextHeight <- Double.PositiveInfinity
        formattedText.Height

let private measureTextContentHeightEmu (defaultTextPts: float) (shapeBounds: ShapeBounds) (shape: XElement) =
    match shape.Element(xname pNs "txBody") with
    | null -> 0L
    | txBody ->
        let availableWidthDip = emuToDip shapeBounds.Cx
        txBody.Elements(xname aNs "p")
        |> Seq.filter isVisibleParagraph
        |> Seq.sumBy (measureParagraphHeightDip defaultTextPts availableWidthDip)
        |> dipToEmu

let private availableTextHeightEmu (shapeBounds: ShapeBounds) =
    let available = shapeBounds.Cy - textPlaceholderDefaultTopInsetEmu - textPlaceholderDefaultBottomInsetEmu
    max 1L available

let measureTextPlaceholders (slideDoc: XDocument) (slideWidthEmu: int64) (slideHeightEmu: int64) (inheritedTransformSources: XDocument list) (defaultTextPts: float) =
    slideShapeElements (set [ "sp" ]) slideDoc
    |> Seq.map (fun shape ->
        ensurePlaceholderTransformFromInheritance inheritedTransformSources shape |> ignore
        shape)
    |> Seq.filter (fun shape ->
        shape.Name.LocalName = "sp"
        && (match tryGetPlaceholderInfo shape with | Some _ -> isMainContentPlaceholder (tryGetPlaceholderInfo shape) | None -> true)
        && (shape.Descendants(xname aNs "t") |> Seq.exists (fun text -> not (String.IsNullOrWhiteSpace text.Value)))
        && (match tryGetShapeBounds shape with | Some bounds -> not (isProbablyBackgroundPicture slideWidthEmu slideHeightEmu bounds) && not (isWhollyInBottomStrip slideHeightEmu bounds) | None -> true))
    |> Seq.choose (fun shape ->
        match tryGetShapeBounds shape with
        | Some bounds ->
            Some
                { PlaceholderName = tryGetShapeName shape |> Option.defaultValue "content placeholder"
                  AvailableHeightEmu = availableTextHeightEmu bounds
                  ContentHeightEmu = measureTextContentHeightEmu defaultTextPts bounds shape }
        | None -> None)
    |> Seq.toList
