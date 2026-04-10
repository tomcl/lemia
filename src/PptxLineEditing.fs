module PptxLineEditing

open System
open System.Xml.Linq
open BuildTypes
open PptxHelpers

let private textShapeNames =
    set [ "sp" ]

type private ParagraphBlock =
    { Paragraphs: XElement list }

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

let private paragraphBlocksFromShape (shape: XElement) =
    let txBody = shape.Element(xname pNs "txBody")

    if isNull txBody then
        []
    else
        let paragraphs =
            txBody.Elements(xname aNs "p")
            |> Seq.filter hasVisibleText
            |> Seq.toList

        let rec loop currentIsBullet currentParas acc remaining =
            match remaining with
            | [] ->
                match currentParas with
                | [] -> List.rev acc
                | _ -> List.rev ({ Paragraphs = List.rev currentParas } :: acc)
            | paragraph :: rest ->
                let isBullet = isBulletParagraph paragraph

                match currentParas with
                | [] ->
                    loop isBullet [ paragraph ] acc rest
                | _ when currentIsBullet && isBullet ->
                    loop true (paragraph :: currentParas) acc rest
                | _ ->
                    let acc = { Paragraphs = List.rev currentParas } :: acc
                    loop isBullet [ paragraph ] acc rest

        loop false [] [] paragraphs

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

let private setParagraphSpaceAfter (lineUnits: decimal) (paragraph: XElement) =
    let spacingValue = int (Math.Round(float (lineUnits * 100000m), MidpointRounding.AwayFromZero))
    let pPr = getOrCreateParagraphProps paragraph

    pPr.Elements(xname aNs "spcAft") |> Seq.toList |> List.iter _.Remove()

    addParagraphPropInSchemaOrder pPr (
        XElement(
            xname aNs "spcAft",
            XElement(
                xname aNs "spcPct",
                XAttribute(XName.Get "val", spacingValue)
            )
        )
    )

let private applySlideParagraphSpacing (rootDir: string) (slidePath: string) (slideMetadata: SlideMetadata) =
    match slideMetadata.ParagraphVSpace with
    | [] ->
        false
    | tweaks ->
        let slideDoc = XDocument.Load slidePath
        let blocks = collectParagraphBlocks rootDir slidePath slideDoc
        let mutable changed = false

        tweaks
        |> List.sortBy _.BoundaryIndex
        |> List.iter (fun tweak ->
            if tweak.Region = Sole && tweak.BoundaryIndex > 0 && tweak.BoundaryIndex < blocks.Length then
                let paragraph = blocks.[tweak.BoundaryIndex - 1].Paragraphs |> List.last
                setParagraphSpaceAfter tweak.LineUnits paragraph
                changed <- true)

        if changed then
            slideDoc.Save slidePath

        changed

let applyParagraphSpacingInPlace (pptxPath: string) (slideNumber: int) (slideMetadata: SlideMetadata) (unzipDirOpt: string option) : string option =
    updateSlideInPlace pptxPath slideNumber (fun rootDir slidePath _ ->
        applySlideParagraphSpacing rootDir slidePath slideMetadata |> ignore
    ) unzipDirOpt

let applyAllParagraphSpacingInPlace (pptxPath: string) (slideMetadata: (int * SlideMetadata) list) (unzipDirOpt: string option) : string option =
    (unzipDirOpt, slideMetadata)
    ||> List.fold (fun unzipDirOpt (slideNumber, metadata) ->
        if metadata.ParagraphVSpace.IsEmpty then
            unzipDirOpt
        else
            applyParagraphSpacingInPlace pptxPath slideNumber metadata unzipDirOpt)
