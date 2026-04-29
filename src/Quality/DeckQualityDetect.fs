module DeckQualityDetect
open Optics
open Optics.Operators
open AppHelpers
open AppOptics
open AppTypes
open ErrorHandling
open DeckQualityHelpers
open Preprocess
open PptxHelpers
open TransformSlideHelpers
open SlideAssetsShared
open Utilities

/// Converts an option into a result using the supplied error value when the option is empty.
let private resultOfOption error opt =
    match opt with
    | Some value -> Ok value
    | None -> Error error

/// Resolves one logical slide number to its output slide number, including the leading untitled slide case.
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

/// Builds the logical-to-output slide number map for one generated deck.
let private tryResolveSlideNumberMap (allOutputSlides: OutputSlideInfo list) (slidePositions: (int * SlidePosition) list) =
    trimInitialOutputSlidesForLogicalDeck slidePositions allOutputSlides
    |> Result.bind (resolveLogicalSlidesToOutputSlides slidePositions)
    |> Result.map Map.ofList

/// Resolves all logical slide metadata entries onto output slide numbers.
let private tryResolveSlideMetadataEntries
    (allOutputSlides: OutputSlideInfo list)
    (slideMetadata: (int * ResolvedOutputSlideData) list)
    (slideNumberMap: Map<int, int>)
    =
    let folder accResult (logicalSlide, md) =
        accResult
        |> Result.bind (fun resolvedMetadata ->
            tryResolveOutputSlideNumber allOutputSlides slideNumberMap logicalSlide
            |> Result.map (fun outputSlide -> (outputSlide, md) :: resolvedMetadata))

    (Ok [], slideMetadata)
    ||> List.fold folder
    |> Result.map List.rev

/// Resolves logical slide metadata to the output slide numbers in the unzipped PPTX deck.
let tryResolveOutputSlideMetadata (state: PresentationPostProcessState) =
    let allOutputSlides = getOutputSlides state.UnzipDir
    let slidePositions =
        state.SourceData.Deck
        |> deckSlidePositionsMap
        |> Map.toList

    let slideMetadata =
        state.SourceData.Deck
        |> deckResolvedOutputSlideDataMap
        |> Map.toList

    tryResolveSlideNumberMap allOutputSlides slidePositions
    |> Result.bind (tryResolveSlideMetadataEntries allOutputSlides slideMetadata)
    |> Result.map (fun resolvedSlideMetadata ->
        state |> Optic.set (sourceData_ >-> resolvedSlideData_) resolvedSlideMetadata)
    


/// Resolves output slide metadata and raises a hard error when major overflow created extra output slides.
let checkAndResolveOutputSlideMetadata (lecturePath: string option) (state: PresentationPostProcessState) =
    match tryResolveOutputSlideMetadata state with
    | Ok resolvedState ->
        resolvedState
    | Error(logicalSlideNumber, message) ->
        let problem = extraSlideProblem lecturePath logicalSlideNumber message
        let userMessage = formatProblem problem
        raiseStandardError DeckQualityError (Some userMessage) $"Presentation build failed due to slide content overflow."
