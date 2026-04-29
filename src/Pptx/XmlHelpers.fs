module XmlHelpers

open System
open System.Xml.Linq
open PptxHelpers

// Generic XML attribute helpers
//
// These were previously copy-pasted across TextPlaceholderLayout, TextPlaceholderMeasurement,
// and PptxFonts. Past bugs (the defRPr/latin classifier, the inter-run-spaces wrap bug) came
// from per-module copies drifting out of sync — keep one canonical home.

let tryGetAttrValue (name: string) (el: XElement) =
    let attr = el.Attribute(XName.Get name)
    if isNull attr then None else Some attr.Value

let tryParseInt64 (value: string) =
    match Int64.TryParse value with
    | true, number -> Some number
    | _ -> None

// PowerPoint paragraph-property helpers
//
// These read or lazily create the standard `pPr` / `defRPr` / `rPr` / `endParaRPr` children
// of an `<a:p>` element. They sit in the drawingml namespace (`aNs`) and are the only place
// that should manipulate this XML shape.

let paragraphHasBuNone (paragraph: XElement) =
    match paragraph.Element(xname aNs "pPr") with
    | null -> false
    | pPr -> not (isNull (pPr.Element(xname aNs "buNone")))

/// Reads the paragraph-level default typeface from `pPr/defRPr/latin/@typeface`, if set.
/// Run-level typefaces are intentionally ignored — see TextPlaceholderLayout.paragraphFontKind
/// for why we discriminate on the paragraph default rather than per-run typefaces.
let paragraphDefaultTypeface (paragraph: XElement) =
    match paragraph.Element(xname aNs "pPr") with
    | null -> None
    | pPr ->
        match pPr.Element(xname aNs "defRPr") with
        | null -> None
        | defRPr ->
            let latin = defRPr.Element(xname aNs "latin")
            if isNull latin then None else tryGetAttrValue "typeface" latin

let getOrCreateParagraphProps (paragraph: XElement) =
    match paragraph.Element(xname aNs "pPr") with
    | null ->
        let pPr = XElement(xname aNs "pPr")
        paragraph.AddFirst pPr
        pPr
    | pPr -> pPr

let getOrCreateDefaultRunProps (paragraph: XElement) =
    let pPr = getOrCreateParagraphProps paragraph

    match pPr.Element(xname aNs "defRPr") with
    | null ->
        let defRPr = XElement(xname aNs "defRPr")
        pPr.Add defRPr
        defRPr
    | defRPr -> defRPr

let getOrCreateRunProps (runLike: XElement) =
    match runLike.Element(xname aNs "rPr") with
    | null ->
        let rPr = XElement(xname aNs "rPr")

        match runLike.Elements() |> Seq.tryHead with
        | Some firstChild -> firstChild.AddBeforeSelf rPr
        | None -> runLike.Add rPr

        rPr
    | rPr -> rPr

let getOrCreateEndParaRunProps (paragraph: XElement) =
    match paragraph.Element(xname aNs "endParaRPr") with
    | null ->
        let endParaRPr = XElement(xname aNs "endParaRPr")
        paragraph.Add endParaRPr
        endParaRPr
    | endParaRPr -> endParaRPr
