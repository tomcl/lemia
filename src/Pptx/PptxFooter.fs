module PptxFooter

// PPTX post-processing pass that writes the deck-level footer text into each slide's
// footer placeholder. No-op when the deck has no footer configured. Runs once during
// post-processing; idempotent.

open System
open System.IO
open System.Xml.Linq
open AppTypes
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
        let footerShapes =
            slideShapeElements footerShapeNames slideDoc
            |> Seq.filter (fun shape ->
                match tryGetPlaceholderInfo shape with
                | Some ph when ph.Type = Some "ftr" ->
                    true
                | _ ->
                    false)
        (false, footerShapes)
        ||> Seq.fold (fun changed shape -> setShapeText shape footerText || changed)

    if changed then
        slideDoc.Save slidePath

    changed

/// Applies a deck-level footer string to standard PowerPoint footer placeholders on all slides.
let applyDeckFooterInAllSlides (state: PresentationPostProcessState) =
    let footerText = state.SourceData.Deck.DeckMeta.FooterText

    match footerText with
    | footerText when not (String.IsNullOrWhiteSpace footerText) ->
        for slideNum, slidePath in slideFilesByNumber state.UnzipDir do
            if applyDeckFooterInSlide slidePath footerText then
                log state.Log $"Applied deck footer on slide {slideNum}"

        state
    | _ ->
        state
