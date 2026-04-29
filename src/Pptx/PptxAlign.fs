module PptxAlign

// PPTX post-processing pass that aligns image placeholders with adjacent text placeholders
// (matching widths and vertical positions). Runs *after* the table-overlap correction in
// `PptxTables` so it sees the post-correction layout, and skips slides already adjusted by
// that pass (`state.AdjustedSlides`).

open System
open System.IO
open System.Xml.Linq
open AppTypes
open PptxHelpers
open Utilities

let private textShapeNames =
    set [ "sp" ]

let private imageShapeNames =
    set [ "pic" ]

type private PositionedShape =
    { Shape: XElement
      Bounds: ShapeBounds }

let private hasVisibleText (shape: XElement) =
    shape.Descendants(xname aNs "t")
    |> Seq.exists (fun text -> not (String.IsNullOrWhiteSpace text.Value))

let private isEligibleTextShape (slideWidthEmu: int64) (slideHeightEmu: int64) (shape: XElement) =
    let placeholderInfo = tryGetPlaceholderInfo shape
    let isContentPlaceholder =
        match placeholderInfo with
        | Some _ -> isMainContentPlaceholder placeholderInfo
        | None -> true

    shape.Name.LocalName = "sp"
    && isContentPlaceholder
    && hasVisibleText shape
    && (match tryGetShapeBounds shape with
        | Some bounds ->
            not (isProbablyBackgroundPicture slideWidthEmu slideHeightEmu bounds)
            && not (isWhollyInBottomStrip slideHeightEmu bounds)
        | None -> false)

let private isEligibleImageShape (slideWidthEmu: int64) (slideHeightEmu: int64) (shape: XElement) =
    shape.Name.LocalName = "pic"
    && (match tryGetShapeBounds shape with
        | Some bounds ->
            not (isProbablyBackgroundPicture slideWidthEmu slideHeightEmu bounds)
            && not (isWhollyInBottomStrip slideHeightEmu bounds)
        | None -> false)

let private toPositionedShape (shape: XElement) =
    tryGetShapeBounds shape
    |> Option.map (fun bounds ->
        { Shape = shape
          Bounds = bounds })

let private horizontalGapEmu (a: ShapeBounds) (b: ShapeBounds) =
    if a.X <= b.X then
        b.X - (a.X + a.Cx)
    else
        a.X - (b.X + b.Cx)

let private isCandidatePair (textShape: PositionedShape) (imageShape: PositionedShape) =
    let t = textShape.Bounds
    let i = imageShape.Bounds
    let imageInsideTextVertically =
        i.Y >= t.Y
        && i.Y + i.Cy <= t.Y + t.Cy
    let horizontalGap = horizontalGapEmu t i
    imageInsideTextVertically && horizontalGap >= 0L

let private alignImageWithAdjacentTextInSlide (rootDir: string) (slidePath: string) =
    let slideDoc = XDocument.Load slidePath
    let slideWidthEmu, slideHeightEmu = getSlideSizeEmu rootDir
    let inheritedTransformSources = getPlaceholderTransformSources slidePath

    let prepare shape =
        ensurePlaceholderTransformFromInheritance inheritedTransformSources shape |> ignore
        shape

    let textShapes =
        slideShapeElements textShapeNames slideDoc
        |> Seq.map prepare
        |> Seq.filter (isEligibleTextShape slideWidthEmu slideHeightEmu)
        |> Seq.choose toPositionedShape
        |> Seq.toList

    let imageShapes =
        slideShapeElements imageShapeNames slideDoc
        |> Seq.map prepare
        |> Seq.filter (isEligibleImageShape slideWidthEmu slideHeightEmu)
        |> Seq.choose toPositionedShape
        |> Seq.toList

    match textShapes, imageShapes with
    | [ textShape ], [ imageShape ] when isCandidatePair textShape imageShape && imageShape.Bounds.Y > textShape.Bounds.Y ->
        if setShapeVerticalBounds imageShape.Shape textShape.Bounds.Y imageShape.Bounds.Cy then
            slideDoc.Save slidePath
            true
        else
            false
    | _ ->
        false

/// Aligns eligible images with adjacent text across all slides, skipping slides already adjusted by table-overlap correction.
let alignImagesWithAdjacentTextInAllSlides (state: PresentationPostProcessState) =
    for slideNum, slidePath in slideFilesByNumber state.UnzipDir do
        if not (state.AdjustedSlides.Contains slideNum)
           && alignImageWithAdjacentTextInSlide state.UnzipDir slidePath then
            log state.Log $"Aligned adjacent image with text on slide {slideNum}"

    state
