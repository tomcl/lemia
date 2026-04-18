module PptxAlign

open System
open System.IO
open System.Xml.Linq
open BuildTypes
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
    let slidesDir = Path.Combine(state.UnzipDir, "ppt", "slides")

    if Directory.Exists slidesDir then
        let slideFiles =
            Directory.GetFiles(slidesDir, "slide*.xml", SearchOption.TopDirectoryOnly)
            |> Array.choose (fun path ->
                let name = Path.GetFileNameWithoutExtension path
                if startsWithIgnoreCase "slide" name then
                    let suffix = name.Substring("slide".Length)
                    match Int32.TryParse suffix with
                    | true, n -> Some n
                    | _ -> None
                else
                    None)
            |> Array.sort

        for slideNum in slideFiles do
            if not (state.AdjustedSlides.Contains slideNum) then
                let slidePath = getSlidePath state.UnzipDir slideNum
                if File.Exists slidePath then
                    if alignImageWithAdjacentTextInSlide state.UnzipDir slidePath then
                        log state.Log $"Aligned adjacent image with text on slide {slideNum}"

    state
