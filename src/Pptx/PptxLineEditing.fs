module PptxLineEditing

open System
open System.IO
open System.Xml.Linq
open BuildTypes
open PptxHelpers
open Utilities

let private textShapeNames =
    set [ "sp" ]

type private ParagraphBlock =
    { Paragraphs: XElement list }

type private ParagraphKind =
    | Ordinary
    | Bullet of key: string
    | SpecialBlock of key: string

let private approxLineSpacingPts = 18m

let private hasVisibleText (paragraph: XElement) =
    paragraph.Descendants(xname aNs "t")
    |> Seq.exists (fun text -> not (String.IsNullOrWhiteSpace text.Value))

let private isBulletParagraph (paragraph: XElement) =
    let pPr = paragraph.Element(xname aNs "pPr")

    if isNull pPr then
        false
    else
        let hasBulletChild =
            pPr.Elements()
            |> Seq.exists (fun el ->
                match el.Name.LocalName with
                | "buChar"
                | "buAutoNum"
                | "buBlip" -> true
                | _ -> false)

        let hasLevel =
            let lvlAttr = pPr.Attribute(XName.Get "lvl")
            not (isNull lvlAttr)

        let hasNoBullet = not (isNull (pPr.Element(xname aNs "buNone")))
        (hasBulletChild || hasLevel) && not hasNoBullet

let private tryGetAttrValue (name: string) (el: XElement) =
    let attr = el.Attribute(XName.Get name)
    if isNull attr then None else Some attr.Value

let private paragraphPropKey (paragraph: XElement) =
    let pPr = paragraph.Element(xname aNs "pPr")

    if isNull pPr then
        ""
    else
        let attrs =
            pPr.Attributes()
            |> Seq.map (fun attr -> attr.Name.LocalName + "=" + attr.Value)
            |> Seq.sort

        let children =
            pPr.Elements()
            |> Seq.map (fun el ->
                let attrText =
                    el.Attributes()
                    |> Seq.map (fun attr -> attr.Name.LocalName + "=" + attr.Value)
                    |> Seq.sort
                    |> String.concat ";"

                if String.IsNullOrWhiteSpace attrText then el.Name.LocalName
                else el.Name.LocalName + "[" + attrText + "]")
            |> Seq.sort

        Seq.append attrs children |> String.concat "|"

let private paragraphTypefaceKey (paragraph: XElement) =
    paragraph.Descendants(xname aNs "rPr")
    |> Seq.choose (fun rPr ->
        let latin = rPr.Element(xname aNs "latin")
        if isNull latin then None else tryGetAttrValue "typeface" latin)
    |> Seq.distinct
    |> Seq.sort
    |> String.concat ","

let private isSpecialBlockParagraph (paragraph: XElement) =
    let pPr = paragraph.Element(xname aNs "pPr")

    let hasNonDefaultIndentation =
        if isNull pPr then
            false
        else
            let attrDiffersFromZero name =
                match tryGetAttrValue name pPr with
                | Some value when value <> "0" -> true
                | _ -> false

            attrDiffersFromZero "marL"
            || attrDiffersFromZero "indent"
            || attrDiffersFromZero "lvl"

    let hasMonospaceTypeface =
        let faces = paragraphTypefaceKey paragraph
        not (String.IsNullOrWhiteSpace faces)
        && (faces.Contains("Courier", StringComparison.OrdinalIgnoreCase)
            || faces.Contains("Consolas", StringComparison.OrdinalIgnoreCase))

    hasNonDefaultIndentation || hasMonospaceTypeface

let private paragraphKind (paragraph: XElement) =
    if isBulletParagraph paragraph then
        Bullet(paragraphPropKey paragraph)
    elif isSpecialBlockParagraph paragraph then
        SpecialBlock(paragraphPropKey paragraph + "|font=" + paragraphTypefaceKey paragraph)
    else
        Ordinary

let private paragraphBlocksFromShape (shape: XElement) =
    let txBody = shape.Element(xname pNs "txBody")

    if isNull txBody then
        []
    else
        let paragraphs =
            txBody.Elements(xname aNs "p")
            |> Seq.filter hasVisibleText
            |> Seq.toList

        let rec loop currentKind currentParas acc remaining =
            match remaining with
            | [] ->
                match currentParas with
                | [] -> List.rev acc
                | _ -> List.rev ({ Paragraphs = List.rev currentParas } :: acc)
            | paragraph :: rest ->
                let kind = paragraphKind paragraph

                match currentParas with
                | [] ->
                    loop kind [ paragraph ] acc rest
                | _ when currentKind = kind && kind <> Ordinary ->
                    loop kind (paragraph :: currentParas) acc rest
                | _ ->
                    let acc = { Paragraphs = List.rev currentParas } :: acc
                    loop kind [ paragraph ] acc rest

        loop Ordinary [] [] paragraphs

let private collectParagraphBlocks (rootDir: string) (slidePath: string) (slideDoc: XDocument) =
    let slideWidthEmu, slideHeightEmu = getSlideSizeEmu rootDir
    let inheritedTransformSources = getPlaceholderTransformSources slidePath

    slideShapeElements textShapeNames slideDoc
    |> Seq.filter (fun shape ->
        ensurePlaceholderTransformFromInheritance inheritedTransformSources shape |> ignore

        let placeholderInfo = tryGetPlaceholderInfo shape
        let isEligiblePlaceholder =
            match placeholderInfo with
            | Some _ -> isMainContentPlaceholder placeholderInfo
            | None -> true

        let hasUsableBounds =
            match tryGetShapeBounds shape with
            | Some bounds ->
                not (isProbablyBackgroundPicture slideWidthEmu slideHeightEmu bounds)
                && not (isWhollyInBottomStrip slideHeightEmu bounds)
            | None ->
                true

        isEligiblePlaceholder && hasUsableBounds)
    |> Seq.collect paragraphBlocksFromShape
    |> Seq.toArray

let private getOrCreateParagraphProps (paragraph: XElement) =
    match paragraph.Element(xname aNs "pPr") with
    | null ->
        let pPr = XElement(xname aNs "pPr")
        paragraph.AddFirst pPr
        pPr
    | pPr ->
        pPr

let private addParagraphPropInSchemaOrder (pPr: XElement) (child: XElement) =
    let laterChildNames =
        set [
            "buClrTx"
            "buClr"
            "buSzTx"
            "buSzPct"
            "buSzPts"
            "buFontTx"
            "buFont"
            "buNone"
            "buAutoNum"
            "buChar"
            "buBlip"
            "tabLst"
            "defRPr"
            "extLst"
        ]

    match pPr.Elements() |> Seq.tryFind (fun el -> laterChildNames.Contains el.Name.LocalName) with
    | Some nextEl ->
        nextEl.AddBeforeSelf child
    | None ->
        pPr.Add child

let private makeSpacerParagraph (lineUnits: decimal) =
    let spacingValue = int (Math.Round(float (lineUnits * approxLineSpacingPts * 100m), MidpointRounding.AwayFromZero))

    XElement(
        xname aNs "p",
        XElement(
            xname aNs "pPr",
            XElement(
                xname aNs "spcAft",
                XElement(
                    xname aNs "spcPts",
                    XAttribute(XName.Get "val", spacingValue)
                )
            ),
            XElement(xname aNs "buNone")
        ),
        XElement(
            xname aNs "endParaRPr",
            XAttribute(XName.Get "sz", 100)
        )
    )

let private insertSpacerParagraphAfter (lineUnits: decimal) (paragraph: XElement) =
    paragraph.AddAfterSelf(makeSpacerParagraph lineUnits)

let private insertSpacerParagraphBefore (lineUnits: decimal) (paragraph: XElement) =
    paragraph.AddBeforeSelf(makeSpacerParagraph lineUnits)

let private applySlideParagraphSpacing (rootDir: string) (slidePath: string) (slideInfo: SlideInfo) =
    match slideInfo.ParagraphVSpace with
    | [] ->
        false
    | tweaks ->
        let slideDoc = XDocument.Load slidePath
        let blocks = collectParagraphBlocks rootDir slidePath slideDoc
        let mutable changed = false

        tweaks
        |> List.sortBy _.BoundaryIndex
        |> List.iter (fun tweak ->
            if tweak.Region = Sole then
                if tweak.BoundaryIndex = 0 && blocks.Length > 0 then
                    let paragraph = blocks.[0].Paragraphs |> List.head
                    insertSpacerParagraphBefore tweak.LineUnits paragraph
                    changed <- true
                elif tweak.BoundaryIndex > 0 && tweak.BoundaryIndex < blocks.Length then
                    let paragraph = blocks.[tweak.BoundaryIndex - 1].Paragraphs |> List.last
                    insertSpacerParagraphAfter tweak.LineUnits paragraph
                    changed <- true)

        if changed then
            slideDoc.Save slidePath

        changed

let applyParagraphSpacingInPlace (pptxPath: string) (slideNumber: int) (slideInfo: SlideInfo) (unzipDir: string) : string =
    updateSlideInPlace pptxPath slideNumber (fun rootDir slidePath _ ->
        applySlideParagraphSpacing rootDir slidePath slideInfo |> ignore
    ) (Some unzipDir)
    |> Option.defaultValue unzipDir

/// Applies paragraph-spacing metadata across all slides in the current unzipped PPTX deck.
/// This pass works on resolved output-slide compatibility metadata because it edits
/// generated PPTX slides after logical-to-output slide mapping.
let applyAllParagraphSpacingInPlace (pptxPath: string) (state: PresentationPostProcessState) =
    let slideMdMap =
        state.SourceData.ResolvedSlideData
        |> Map.ofList

    let unzipDir =
        slideMdMap
        |> Map.fold (fun unzipDir slideNumber slideData ->
            if slideData.SlideInfo.ParagraphVSpace.IsEmpty then
                unzipDir
            else
                applyParagraphSpacingInPlace pptxPath slideNumber slideData.SlideInfo unzipDir) state.UnzipDir

    { state with UnzipDir = unzipDir }
