module PptxSlideModel

// Slide-text-model layer: types (`SlideTextModel`, `TextPlaceholderRef`,
// `TextPlaceholderId`, `SlidePaths`), reading/saving the model
// (`readSlideTextModel`, `saveSlideTextModel`), classifying shapes as text placeholders
// (`tryGetTextPlaceholderId`, `getTextPlaceholders`), and listing autosize-eligible
// placeholders (`getOrderedAutosizeEligibleTextPlaceholders`). EMU↔pt conversions live
// here too. Consumed by `PptxFonts` and `DeckQualityCorrect`.

open System
open System.IO
open System.Xml.Linq
open AppTypes
open PptxHelpers
open Utilities
open XmlHelpers

let a14Ns = XNamespace.Get "http://schemas.microsoft.com/office/drawing/2010/main"

type SlidePaths =
    { RootDir: string
      SlidePath: string }

type TextPlaceholderId =
    | MainContentId of uint32
    | TitleId of uint32
    | OtherTextId of uint32

type TextPlaceholderRef =
    { Id: TextPlaceholderId
      Name: string option
      Size: XYSize }

type SlideTextModel =
    { SlideDoc: XDocument
      InheritedTransformSources: XDocument list
      SlideSize: XYSize
      DebugLabel: string option }

let textShapeNames =
    set [ "sp" ]

let tableShapeNames =
    set [ "graphicFrame" ]

let private emuPerInch = 914400.0
let private pointsPerInch = 72.0
let private dipPerInch = 96.0

let emuToPt (emu: int64) =
    float emu * pointsPerInch / emuPerInch

let ptToDip (pts: float) =
    pts * dipPerInch / pointsPerInch

let dipToPt (dip: float) =
    dip * pointsPerInch / dipPerInch

let readSlideTextModel (paths: SlidePaths) =
    let slideWidthEmu, slideHeightEmu = getSlideSizeEmu paths.RootDir

    { SlideDoc = XDocument.Load paths.SlidePath
      InheritedTransformSources = getPlaceholderTransformSources paths.SlidePath
      SlideSize = XYSize.toXYSize(emuToPt slideWidthEmu, emuToPt slideHeightEmu)
      DebugLabel = Some(Path.GetFileNameWithoutExtension paths.SlidePath) }

let saveSlideTextModel (paths: SlidePaths) (model: SlideTextModel) =
    model.SlideDoc.Save paths.SlidePath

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

        if isNull nv then
            None
        else
            let cNvPr = nv.Element(xname pNs "cNvPr")

            if isNull cNvPr then None else tryGetAttrValue "name" cNvPr

let private tryGetShapeNumericId (shape: XElement) =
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

        if isNull nv then
            None
        else
            let cNvPr = nv.Element(xname pNs "cNvPr")

            if isNull cNvPr then
                None
            else
                match tryGetAttrValue "id" cNvPr with
                | Some value ->
                    match UInt32.TryParse value with
                    | true, shapeId -> Some shapeId
                    | _ -> None
                | None ->
                    None

let tryGetTextPlaceholderId (shape: XElement) =
    match tryGetShapeNumericId shape, tryGetPlaceholderInfo shape with
    | Some shapeId, Some { Type = Some "title" }
    | Some shapeId, Some { Type = Some "ctrTitle" }
    | Some shapeId, Some { Type = Some "subTitle" } ->
        Some(TitleId shapeId)
    | Some _shapeId, Some { Type = Some "ftr" }
    | Some _shapeId, Some { Type = Some "sldNum" }
    | Some _shapeId, Some { Type = Some "dt" } ->
        None
    | Some shapeId, Some _ ->
        Some(MainContentId shapeId)
    | Some shapeId, None ->
        Some(OtherTextId shapeId)
    | _ ->
        None

let textPlaceholderIdValue placeholderId =
    match placeholderId with
    | MainContentId value
    | TitleId value
    | OtherTextId value ->
        value

let private isProbablyBackgroundBounds (slideSize: XYSize) (bounds: ShapeBounds) =
    let x = emuToPt bounds.X
    let y = emuToPt bounds.Y
    let width = emuToPt bounds.Cx
    let height = emuToPt bounds.Cy

    x <= 0.0
    && y <= 0.0
    && width >= (slideSize.X * 0.9)
    && height >= (slideSize.Y * 0.9)

let private isWhollyInBottomStripBounds (slideSize: XYSize) (bounds: ShapeBounds) =
    let y = emuToPt bounds.Y
    let height = emuToPt bounds.Cy
    let stripTop = slideSize.Y * float (100L - bottomStripPct) / 100.0

    y >= stripTop && y + height <= slideSize.Y

let private hasVisibleText (shape: XElement) =
    shape.Descendants(xname aNs "t")
    |> Seq.exists (fun text -> not (String.IsNullOrWhiteSpace text.Value))
    || shape.Descendants() |> Seq.exists (fun el -> el.Name.LocalName = "oMath" || el.Name.LocalName = "m")

let tryGetUsableBounds (model: SlideTextModel) (shape: XElement) =
    ensurePlaceholderTransformFromInheritance model.InheritedTransformSources shape |> ignore

    match tryGetShapeBounds shape with
    | Some bounds when not (isProbablyBackgroundBounds model.SlideSize bounds) && not (isWhollyInBottomStripBounds model.SlideSize bounds) ->
        Some bounds
    | _ ->
        None

let private shapeSizePts (bounds: ShapeBounds) =
    XYSize.toXYSize(emuToPt bounds.Cx, emuToPt bounds.Cy)

let isAutosizeEligibleTextPlaceholder (placeholder: TextPlaceholderRef) =
    match placeholder.Id with
    | MainContentId _
    | OtherTextId _ ->
        true
    | TitleId _ ->
        false

let getTextPlaceholders (model: SlideTextModel) =
    slideShapeElements textShapeNames model.SlideDoc
    |> Seq.choose (fun shape ->
        match tryGetTextPlaceholderId shape, hasVisibleText shape, tryGetUsableBounds model shape with
        | Some placeholderId, true, Some bounds ->
            Some
                { Id = placeholderId
                  Name = tryGetShapeName shape |> Option.filter (String.IsNullOrWhiteSpace >> not)
                  Size = shapeSizePts bounds }
        | _ ->
            None)
    |> Seq.toList

let tryFindTextPlaceholder (placeholderId: TextPlaceholderId) (model: SlideTextModel) =
    getTextPlaceholders model
    |> List.tryFind (fun placeholder -> placeholder.Id = placeholderId)

let tryFindTextPlaceholderShape (placeholderId: TextPlaceholderId) (model: SlideTextModel) =
    slideShapeElements textShapeNames model.SlideDoc
    |> Seq.tryFind (fun shape ->
        match tryGetTextPlaceholderId shape with
        | Some candidateId -> candidateId = placeholderId
        | None -> false)

let tryFindTextPlaceholderShapeAndBounds (placeholderId: TextPlaceholderId) (model: SlideTextModel) =
    match tryFindTextPlaceholderShape placeholderId model with
    | Some shape ->
        tryGetUsableBounds model shape
        |> Option.map (fun bounds -> shape, bounds)
    | None ->
        None

let getOrderedAutosizeEligibleTextPlaceholders (model: SlideTextModel) =
    getTextPlaceholders model
    |> List.filter isAutosizeEligibleTextPlaceholder
    |> List.choose (fun placeholder ->
        tryFindTextPlaceholderShapeAndBounds placeholder.Id model
        |> Option.map (fun (_, bounds) -> placeholder, bounds.X))
    |> List.sortBy snd
    |> List.map fst
