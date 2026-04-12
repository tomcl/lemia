module PptxMath

open System
open System.IO
open System.Xml.Linq
open PptxHelpers
open Utilities

let private mcNs = XNamespace.Get "http://schemas.openxmlformats.org/markup-compatibility/2006"
let private a14Ns = XNamespace.Get "http://schemas.microsoft.com/office/drawing/2010/main"

let private ensureRootNamespaceDeclaration (prefix: string) (ns: XNamespace) (rootName: string) (xmlText: string) =
    let rootStart = "<" + rootName
    let startIndex = xmlText.IndexOf(rootStart, StringComparison.Ordinal)

    if startIndex < 0 then
        xmlText
    else
        let insertIndex = xmlText.IndexOf('>' , startIndex)

        if insertIndex < 0 then
            xmlText
        else
            let rootTag = xmlText.Substring(startIndex, insertIndex - startIndex + 1)
            let declPrefix = $"xmlns:{prefix}="

            if rootTag.Contains(declPrefix, StringComparison.Ordinal) then
                xmlText
            else
                let decl = $"xmlns:{prefix}=\"{ns.NamespaceName}\""
                xmlText.Insert(insertIndex, " " + decl)

let private loadSlideDocForMathPatching (slidePath: string) =
    let original = File.ReadAllText slidePath

    let patched =
        original
        |> fun xml ->
            if xml.Contains("a14:", StringComparison.Ordinal) then
                ensureRootNamespaceDeclaration "a14" a14Ns "p:sld" xml
            else
                xml
        |> fun xml ->
            if xml.Contains("mc:", StringComparison.Ordinal) then
                ensureRootNamespaceDeclaration "mc" mcNs "p:sld" xml
            else
                xml

    if patched <> original then
        File.WriteAllText(slidePath, patched)

    XDocument.Parse patched

let private isTableGraphicFrame (shape: XElement) =
    shape.Name = xname pNs "graphicFrame"
    && shape.Descendants(xname aNs "tbl") |> Seq.isEmpty |> not

let private containsA14Math (shape: XElement) =
    shape.Descendants(xname a14Ns "m") |> Seq.isEmpty |> not

let private isInsideAlternateContent (shape: XElement) =
    shape.Ancestors()
    |> Seq.exists (fun el ->
        el.Name = xname mcNs "AlternateContent"
        || el.Name = xname mcNs "Choice")

let private wrapShapeForA14 (shape: XElement) =
    let choice =
        XElement(
            xname mcNs "Choice",
            XAttribute(XNamespace.Xmlns + "a14", a14Ns.NamespaceName),
            XAttribute(XName.Get "Requires", "a14"),
            XElement(shape)
        )

    let alt =
        XElement(
            xname mcNs "AlternateContent",
            XAttribute(XNamespace.Xmlns + "mc", mcNs.NamespaceName),
            choice
        )

    shape.ReplaceWith alt

let private wrapTableMathForPowerPointInSlide (slidePath: string) =
    let slideDoc = loadSlideDocForMathPatching slidePath

    let targets =
        slideDoc.Descendants(xname pNs "graphicFrame")
        |> Seq.filter isTableGraphicFrame
        |> Seq.filter containsA14Math
        |> Seq.filter (isInsideAlternateContent >> not)
        |> Seq.toList

    if List.isEmpty targets then
        false
    else
        targets |> List.iter wrapShapeForA14
        slideDoc.Save slidePath
        true

/// Wraps Pandoc-generated table shapes that contain Office Math in PowerPoint compatibility markup.
let wrapTableMathForPowerPointInAllSlides (pptxPath: string) (unzipDirOpt: string option) : string option =
    let unzipDir = unzipPptx pptxPath unzipDirOpt
    let slidesDir = Path.Combine(unzipDir, "ppt", "slides")

    if Directory.Exists slidesDir then
        let slideFiles =
            Directory.GetFiles(slidesDir, "slide*.xml", SearchOption.TopDirectoryOnly)
            |> Array.choose (fun path ->
                let name = Path.GetFileNameWithoutExtension path

                if startsWithIgnoreCase "slide" name then
                    match Int32.TryParse(name.Substring("slide".Length)) with
                    | true, n -> Some(n, path)
                    | _ -> None
                else
                    None)
            |> Array.sortBy fst

        for slideNum, slidePath in slideFiles do
            if wrapTableMathForPowerPointInSlide slidePath then
                printfn "Wrapped table math for PowerPoint compatibility on slide %d" slideNum

    Some unzipDir