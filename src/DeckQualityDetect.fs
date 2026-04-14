module DeckQualityDetect

open BuildTypes
open DeckQualityHelpers
open TransformSlideHelpers
open TransformAssetShared
open Utilities

let private resultOfOption error opt =
    match opt with
    | Some value -> Ok value
    | None -> Error error

let private tryResolveOutputSlideNumber (allOutputSlides: OutputSlideInfo list) (slideNumberMap: Map<int, int>) (logicalSlide: int) =
    if logicalSlide = 0 then
        allOutputSlides
        |> List.tryHead
        |> Option.map _.OutputSlideNumber
        |> resultOfOption (Some logicalSlide, "Could not resolve output slide for leading untitled slide metadata.")
    else
        slideNumberMap
        |> Map.tryFind logicalSlide
        |> resultOfOption (Some logicalSlide, sprintf "Could not resolve output slide for logical slide %d." logicalSlide)

let private tryResolveSlideNumberMap (allOutputSlides: OutputSlideInfo list) (slidePositions: (int * SlidePosition) list) =
    trimInitialOutputSlidesForLogicalDeck slidePositions allOutputSlides
    |> Result.bind (resolveLogicalSlidesToOutputSlides slidePositions)
    |> Result.map Map.ofList

let private tryResolveSlideMetadataEntries
    (allOutputSlides: OutputSlideInfo list)
    (slideNumberMap: Map<int, int>)
    (slideMetadata: (int * SlideMetadata) list)
    =
    let folder accResult (logicalSlide, md) =
        accResult
        |> Result.bind (fun resolvedMetadata ->
            tryResolveOutputSlideNumber allOutputSlides slideNumberMap logicalSlide
            |> Result.map (fun outputSlide -> (outputSlide, md) :: resolvedMetadata))

    slideMetadata
    |> List.fold folder (Ok [])
    |> Result.map List.rev

/// Resolves logical slide metadata to the output slide numbers in the unzipped PPTX deck.
let tryResolveOutputSlideMetadata (state: PresentationPostProcessState) =
    let allOutputSlides = getOutputSlides state.UnzipDir
    tryResolveSlideNumberMap allOutputSlides state.ParseOutput.SlidePositions
    |> Result.bind (fun slideNumberMap ->
        tryResolveSlideMetadataEntries allOutputSlides slideNumberMap state.ParseOutput.SlideMetadata)
    |> Result.map (fun resolvedSlideMetadata ->
        { state with ParseOutput = { state.ParseOutput with SlideMetadata = resolvedSlideMetadata } })

let checkAndResolveOutputSlideMetadata (lecturePath: string option) (state: PresentationPostProcessState) =
    match tryResolveOutputSlideMetadata state with
    | Ok resolvedState ->
        resolvedState
    | Error(logicalSlideNumber, message) ->
        let problem = extraSlideProblem lecturePath logicalSlideNumber message
        eprintfn "%s" (formatProblem problem)
        failwithf "Presentation build failed due to slide content overflow."
