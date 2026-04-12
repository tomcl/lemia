module PptxFooter

open System
open System.IO
open System.Xml.Linq
open PptxHelpers
open Utilities

let private footerShapeNames =
    set [ "sp" ]

let private getOrCreateTextBody (shape: XElement) =
    match shape.Element(xname pNs "txBody") with
    | null ->
        let txBody =
            XElement(
                xname pNs "txBody",
                XElement(xname aNs "bodyPr"),
                XElement(xname aNs "lstStyle")
            )

        shape.Add txBody
        txBody
    | txBody ->
        txBody

let private setShapeText (shape: XElement) (text: string) =
    let txBody = getOrCreateTextBody shape
    let currentText = txBody.Descendants(xname aNs "t") |> Seq.map _.Value |> String.concat ""
    let paragraphCount = txBody.Elements(xname aNs "p") |> Seq.length

    if currentText = text && paragraphCount = 1 then
        false
    else
        let runPrOpt = txBody.Descendants(xname aNs "rPr") |> Seq.tryHead |> Option.map XElement
        let endParaRPrOpt = txBody.Descendants(xname aNs "endParaRPr") |> Seq.tryHead |> Option.map XElement

        txBody.Elements(xname aNs "p")
        |> Seq.toList
        |> List.iter (fun paragraph -> paragraph.Remove())

        let run = XElement(xname aNs "r")

        match runPrOpt with
        | Some runPr -> run.Add runPr
        | None -> ()

        run.Add(XElement(xname aNs "t", text))

        let para = XElement(xname aNs "p")
        para.Add run

        match endParaRPrOpt with
        | Some endParaRPr -> para.Add endParaRPr
        | None -> ()

        txBody.Add para
        true

let private applyDeckFooterInSlide (slidePath: string) (footerText: string) =
    let slideDoc = XDocument.Load slidePath

    let changed =
        slideShapeElements footerShapeNames slideDoc
        |> Seq.filter (fun shape ->
            match tryGetPlaceholderInfo shape with
            | Some ph when ph.Type = Some "ftr" ->
                true
            | _ ->
                false)
        |> Seq.fold (fun changed shape -> setShapeText shape footerText || changed) false

    if changed then
        slideDoc.Save slidePath

    changed

/// Applies a deck-level footer string to standard PowerPoint footer placeholders on all slides.
let applyDeckFooterInAllSlides (pptxPath: string) (footerTextOpt: string option) (unzipDirOpt: string option) : string option =
    match footerTextOpt with
    | Some footerText when not (String.IsNullOrWhiteSpace footerText) ->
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
                if applyDeckFooterInSlide slidePath footerText then
                    printfn "Applied deck footer on slide %d" slideNum

        Some unzipDir
    | _ ->
        unzipDirOpt