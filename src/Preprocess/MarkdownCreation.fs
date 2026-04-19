module MarkdownCreation

open System
open System.IO
open System.Security.Cryptography
open BuildTypes
open DefaultParameters
open Utilities
open PreprocessParsing

let private approxMarkdownBlankLinePts = 18m

let private deckFontSizeOpt (pts: int) =
    if pts > 0 then Some pts else None

let private effectiveMarkdownTextFontPts (slideNumber: int) (deck: Deck) =
    getMetadataForSlide deck slideNumber
    |> fun md -> md.GlobalTextFontSize
    |> deckFontSizeOpt
    |> Option.map decimal
    |> Option.defaultValue approxMarkdownBlankLinePts

let private vSpaceBlankLines (slideNumber: int) (deck: Deck) (lineUnits: decimal) =
    let textPts = effectiveMarkdownTextFontPts slideNumber deck

    lineUnits * approxMarkdownBlankLinePts / textPts
    |> float
    |> Math.Ceiling
    |> int
    |> max 1
    |> List.replicate <| ""

let private toMarkdownAbsolutePath (path: string) =
    Path.GetFullPath(path).Replace('\\', '/')

let private getHash256 (text: string) : string =
    use sha = SHA256.Create()
    let bytes = Text.Encoding.UTF8.GetBytes text
    let hash = sha.ComputeHash bytes
    hash |> Array.map (fun b -> b.ToString("x2")) |> String.concat ""

type private MermaidGeometry =
    { WidthPx: int
      HeightPx: int }

type private MermaidCacheResult =
    { Path: string
      Created: bool }

type private MermaidRenderResult =
    { Path: string
      Created: bool
      Iteration: int
      TargetFontSize: int
      InputFontSize: int
      SizeErrorPctOpt: float option }

type MermaidPlacement =
    | NoMermaidGeometry
    | OneColumnPlacement
    | LeftColumnPlacement
    | RightColumnPlacement

let private pixelsPerCm = float defaultScreenSizes.ScreenPixelWidth / defaultScreenSizes.ScreenSize.X

let private toPixels (cm: float) =
    cm * pixelsPerCm
    |> Math.Round
    |> int
    |> max 1

let private geometryToTuple (geometryOpt: MermaidGeometry option) =
    geometryOpt |> Option.map (fun g -> g.WidthPx, g.HeightPx)

let private geometrySuffix (geometryOpt: MermaidGeometry option) =
    geometryOpt
    |> Option.map (fun g -> $"{g.WidthPx}x{g.HeightPx}")
    |> Option.defaultValue "auto"

let private mermaidVariantSuffix (pad: int) (fontSize: int) (geometryOpt: MermaidGeometry option) =
    $"_pad={pad}_font={fontSize}_size={geometrySuffix geometryOpt}"

let private addMermaidFrontMatter (pad: int) (fontSize: int) (mermaidText: string) =
    $"""---
config:
  theme: base
  layout: {DefaultParameters.mermaidLayoutType}
  flowchart:
    defaultRenderer: {DefaultParameters.mermaidLayoutType}
  padding: {pad}
  themeVariables:
    fontSize: {fontSize}px
---

{mermaidText}"""

let private addPngVariantToCache
        (info: MermaidMarkdownInfo)
        (mermaidText: string)
        (pad: int)
        (fontSize: int)
        (geometryOpt: (int * int) option)
    : MermaidCacheResult =
    ensureDir info.MermaidCacheDir

    let geometry =
        geometryOpt
        |> Option.map (fun (widthPx, heightPx) ->
            { WidthPx = widthPx
              HeightPx = heightPx })

    let configuredText = addMermaidFrontMatter pad fontSize mermaidText
    let hash = getHash256 configuredText
    let stem = hash + mermaidVariantSuffix pad fontSize geometry
    let pngPath = Path.Combine(info.MermaidCacheDir, stem + ".png")

    let created = not (File.Exists pngPath)

    if created then
        let mmdPath = Path.Combine(info.MermaidCacheDir, stem + ".mmd")
        writeUtf8NoBom mmdPath configuredText

        let geometryArgs =
            geometry
            |> Option.map (fun g -> $" -w {g.WidthPx} -H {g.HeightPx}")
            |> Option.defaultValue ""

        let args = $"-i \"{mmdPath}\" -o \"{pngPath}\" -e png -s 2{geometryArgs}"
        info.RunMermaid info.MermaidCmd args

        if not (File.Exists pngPath) then
            failwithf "Mermaid CLI did not generate expected PNG: %s" pngPath

        if File.Exists mmdPath then
            File.Delete mmdPath

    { Path = pngPath
      Created = created }

let addPNGToCacheIfNeeded
        (info: MermaidMarkdownInfo)
        (mermaidText: string)
        (pad: int)
        (fontSize: int)
        (geometryOpt: (int * int) option)
    : string =
    addPngVariantToCache info mermaidText pad fontSize geometryOpt
    |> _.Path

let private oneColumnGeometry =
    { WidthPx = toPixels defaultScreenSizes.OneColHolderSize.X
      HeightPx = toPixels defaultScreenSizes.OneColHolderSize.Y }

let private twoColumnGeometry =
    { WidthPx = toPixels defaultScreenSizes.TwoColHolderSize.X
      HeightPx = toPixels defaultScreenSizes.TwoColHolderSize.Y }

let private scaleWidth (widthPx: int) (pct: int) =
    float widthPx * float pct / 50.0
    |> Math.Round
    |> int
    |> max 1

let private geometryForPlacement (slide: ParsedSlide) placement =
    match placement with
    | NoMermaidGeometry -> None
    | OneColumnPlacement -> Some oneColumnGeometry
    | LeftColumnPlacement ->
        let widthPx =
            slide.SlideMeta
            |> Option.bind _.ColAdjustWidthPct
            |> Option.map (scaleWidth twoColumnGeometry.WidthPx)
            |> Option.defaultValue twoColumnGeometry.WidthPx

        Some { twoColumnGeometry with WidthPx = widthPx }
    | RightColumnPlacement ->
        let widthPx =
            slide.SlideMeta
            |> Option.bind _.ColAdjustWidthPct
            |> Option.map (fun pct -> scaleWidth twoColumnGeometry.WidthPx (100 - pct))
            |> Option.defaultValue twoColumnGeometry.WidthPx

        Some { twoColumnGeometry with WidthPx = widthPx }

let private clampFontSize (minFont: int) (maxFont: int) (fontSize: int) =
    fontSize |> max minFont |> min maxFont

let private printMermaidRenderSummary (result: MermaidRenderResult) =
    let tolPct = DefaultParameters.mermaidPositiveSizeErrorTolerance * 100.0
    let normalizedErrOpt =
        result.SizeErrorPctOpt
        |> Option.map (fun err -> if abs err <= tolPct then 0.0 else err)

    let errText =
        normalizedErrOpt
        |> Option.map (fun err -> sprintf "%+.1f%%" err)
        |> Option.defaultValue "n/a"

    let inputText =
        match normalizedErrOpt with
        | Some err when err < 0.0 -> $" input font size {result.InputFontSize}"
        | _ -> ""

    printfn $"Mermaid iteration {result.Iteration} target font size {result.TargetFontSize}{inputText} size error {errText}"

let private fitScale (target: MermaidGeometry) (actualWidth: int, actualHeight: int) =
    min (float target.WidthPx / float actualWidth) (float target.HeightPx / float actualHeight)

let private apparentFontSize (inputFontSize: int) (target: MermaidGeometry) (actualWidth: int, actualHeight: int) =
    float inputFontSize * fitScale target (actualWidth, actualHeight)

let private fontSizeErrorPct (targetFontSize: int) (inputFontSize: int) (target: MermaidGeometry) (actualWidth: int, actualHeight: int) =
    let apparent = apparentFontSize inputFontSize target (actualWidth, actualHeight)
    (apparent / float targetFontSize - 1.0) * 100.0

let private desiredApparentScale (targetFontSize: int) (inputFontSize: int) =
    float targetFontSize / float inputFontSize

let private desiredCanvasForApparentFont (target: MermaidGeometry) (targetFontSize: int) (inputFontSize: int) =
    let scale = desiredApparentScale targetFontSize inputFontSize

    { WidthPx = int (Math.Ceiling(float target.WidthPx / scale))
      HeightPx = int (Math.Ceiling(float target.HeightPx / scale)) }

let private slideLabel (slide: ParsedSlide option) =
    match slide with
    | Some s ->
        match s.SlideTitle with
        | Some title -> $"logical slide {s.SlideNumber} ({title})"
        | None -> $"logical slide {s.SlideNumber}"
    | None ->
        "unknown slide"

let private tryGetPaddingForDesiredCanvas (desired: MermaidGeometry) (actualWidth: int, actualHeight: int) =
    let padX =
        if actualWidth < desired.WidthPx then
            int (Math.Ceiling(float (desired.WidthPx - actualWidth) / 2.0))
        else
            0

    let padY =
        if actualHeight < desired.HeightPx then
            int (Math.Ceiling(float (desired.HeightPx - actualHeight) / 2.0))
        else
            0

    [ padX; padY ]
    |> List.filter ((<) 0)
    |> List.sort
    |> List.tryHead

let private tryRefinePaddingForFit
        (desired: MermaidGeometry)
        (baseWidth: int, baseHeight: int)
        (currentPad: int)
        (padDelta: int)
        (paddedWidth: int, paddedHeight: int) =
    let widthDelta = paddedWidth - baseWidth
    let heightDelta = paddedHeight - baseHeight

    match widthDelta, heightDelta with
    | deltaWidth, deltaHeight when padDelta <= 0 || (deltaWidth <= 0 && deltaHeight <= 0) ->
        None
    | deltaWidth, deltaHeight ->
        [ if deltaWidth > 0 && paddedWidth < desired.WidthPx then
              yield float (desired.WidthPx - paddedWidth) * float padDelta / float deltaWidth
          if deltaHeight > 0 && paddedHeight < desired.HeightPx then
              yield float (desired.HeightPx - paddedHeight) * float padDelta / float deltaHeight ]
        |> List.filter (fun extra -> extra > 0.0)
        |> List.sort
        |> List.tryHead
        |> Option.map (fun extra -> currentPad + int (Math.Ceiling extra))

let private renderWithPaddingForApparentFont
        (info: MermaidMarkdownInfo)
        (mermaidText: string)
        (target: MermaidGeometry)
        (targetFontSize: int)
        (inputFontSize: int)
        (currentPad: int) =
    let desiredCanvas = desiredCanvasForApparentFont target targetFontSize inputFontSize
    let initial = addPngVariantToCache info mermaidText currentPad inputFontSize (Some(target.WidthPx, target.HeightPx))
    let initialSize = SlideImageRendering.getPngSize initial.Path

    match tryGetPaddingForDesiredCanvas desiredCanvas initialSize with
    | Some pad when pad > currentPad ->
        let firstPadded = addPngVariantToCache info mermaidText pad inputFontSize (Some(target.WidthPx, target.HeightPx))
        let firstPaddedSize = SlideImageRendering.getPngSize firstPadded.Path

        match tryRefinePaddingForFit desiredCanvas initialSize pad (pad - currentPad) firstPaddedSize with
        | Some refinedPad when refinedPad > pad ->
            let refined = addPngVariantToCache info mermaidText refinedPad inputFontSize (Some(target.WidthPx, target.HeightPx))
            refined, 0.0
        | _ ->
            firstPadded, 0.0
    | _ ->
        initial, fontSizeErrorPct targetFontSize inputFontSize target initialSize

let private renderMermaidPng
        (info: MermaidMarkdownInfo)
        (deckMeta: DeckMetaData option)
        (slide: ParsedSlide option)
        (placement: MermaidPlacement)
        (mmd: MermaidBlockData) =
    let slideText = slideLabel slide

    let targetFontSize =
        match mmd.FontSizePxOpt, deckMeta with
        | Some fontSize, _ -> fontSize
        | None, Some meta -> meta.GlobalMermaidFontSize
        | None, None -> DefaultParameters.deckDefaults.GlobalMermaidFontSize

    let geometryOpt = slide |> Option.bind (fun s -> geometryForPlacement s placement)
    let requestedPadding = mmd.PaddingPxOpt |> Option.defaultValue 0
    let baseResult = addPngVariantToCache info mmd.MermaidText requestedPadding targetFontSize (geometryToTuple geometryOpt)

    let finalResult =
        match mmd.FontSizePxOpt, deckMeta, geometryOpt with
        | _, _, None
        | None, None, _ ->
            { Path = baseResult.Path
              Created = baseResult.Created
              Iteration = 1
              TargetFontSize = targetFontSize
              InputFontSize = targetFontSize
              SizeErrorPctOpt = None }
        | Some _, _, Some target ->
            let actualSize = SlideImageRendering.getPngSize baseResult.Path
            let errPct = fontSizeErrorPct targetFontSize targetFontSize target actualSize

            { Path = baseResult.Path
              Created = baseResult.Created
              Iteration = 1
              TargetFontSize = targetFontSize
              InputFontSize = targetFontSize
              SizeErrorPctOpt = Some errPct }
        | None, Some meta, Some target ->
            let actualSize = SlideImageRendering.getPngSize baseResult.Path
            let scale = fitScale target actualSize

            if scale > 1.05 then
                let final, finalErrorPct =
                    renderWithPaddingForApparentFont info mmd.MermaidText target targetFontSize targetFontSize requestedPadding

                if finalErrorPct > DefaultParameters.mermaidPositiveSizeErrorTolerance * 100.0 then
                    failwithf "Mermaid autosizing produced an unexpected positive size error of %.1f%% after padding on %s." finalErrorPct slideText

                if final.Path <> baseResult.Path then
                    { Path = final.Path
                      Created = final.Created
                      Iteration = 2
                      TargetFontSize = targetFontSize
                      InputFontSize = targetFontSize
                      SizeErrorPctOpt = Some finalErrorPct }
                else
                    let errPct = fontSizeErrorPct targetFontSize targetFontSize target actualSize

                    if errPct > DefaultParameters.mermaidPositiveSizeErrorTolerance * 100.0 then
                        failwithf "Mermaid autosizing left an unexpected positive size error of %.1f%% without padding adjustment on %s." errPct slideText

                    { Path = baseResult.Path
                      Created = baseResult.Created
                      Iteration = 1
                      TargetFontSize = targetFontSize
                      InputFontSize = targetFontSize
                      SizeErrorPctOpt = Some errPct }
            elif scale < 0.95 then
                let desiredInputFontSize =
                    float targetFontSize / scale
                    |> Math.Ceiling
                    |> int

                let actualInputFontSize =
                    desiredInputFontSize
                    |> clampFontSize meta.GlobalMermaidMinScaledFontSize meta.GlobalMermaidMaxInputFontSize

                if actualInputFontSize > targetFontSize then
                    let final, finalErrorPct =
                        renderWithPaddingForApparentFont info mmd.MermaidText target targetFontSize actualInputFontSize requestedPadding

                    if finalErrorPct > DefaultParameters.mermaidPositiveSizeErrorTolerance * 100.0 then
                        failwithf "Mermaid autosizing produced an unexpected positive size error of %.1f%% after font adjustment on %s." finalErrorPct slideText

                    { Path = final.Path
                      Created = final.Created
                      Iteration = 2
                      TargetFontSize = targetFontSize
                      InputFontSize = actualInputFontSize
                      SizeErrorPctOpt = Some finalErrorPct }
                else
                    let errPct = fontSizeErrorPct targetFontSize targetFontSize target actualSize

                    { Path = baseResult.Path
                      Created = baseResult.Created
                      Iteration = 1
                      TargetFontSize = targetFontSize
                      InputFontSize = targetFontSize
                      SizeErrorPctOpt = Some errPct }
            else
                let errPct = fontSizeErrorPct targetFontSize targetFontSize target actualSize

                { Path = baseResult.Path
                  Created = baseResult.Created
                  Iteration = 1
                  TargetFontSize = targetFontSize
                  InputFontSize = targetFontSize
                  SizeErrorPctOpt = Some errPct }

    if finalResult.Created && mmd.FontSizePxOpt.IsNone && deckMeta.IsSome && geometryOpt.IsSome then
        printMermaidRenderSummary finalResult

    finalResult.Path

let private createMermaidLinkWithPlacement
        (info: MermaidMarkdownInfo)
        (deckMeta: DeckMetaData option)
        (slide: ParsedSlide option)
        (placement: MermaidPlacement)
        (mmd: MermaidBlockData)
    : ParseOutput =
    let pngPath = renderMermaidPng info deckMeta slide placement mmd
    MDLine $"![]({toMarkdownAbsolutePath pngPath})"

let createMermaidLink (info: MermaidMarkdownInfo) (mmd: MermaidBlockData) : ParseOutput =
    createMermaidLinkWithPlacement info None None NoMermaidGeometry mmd

let private createMermaidLinkForSlide (info: MermaidMarkdownInfo) (deck: Deck) (slide: ParsedSlide) placement (mmd: MermaidBlockData) : ParseOutput =
    createMermaidLinkWithPlacement info (Some (getMetadataForSlide deck slide.SlideNumber)) (Some slide) placement mmd

let replaceMermaidBlocksWithLinks (info: MermaidMarkdownInfo) (parsed: ParseOutput list) : ParseOutput list =
    parsed
    |> List.map (function
        | MermaidBlock mmd -> createMermaidLink info mmd
        | item -> item)

let private twoColumnMarkdown (col1: string list) (col2: string list) : string list =
    let colMark (s: string) =
        ":::" + if s = "" then "" else " " + s

    let column colContent =
        [ colMark "column" ] @ colContent @ [ colMark "" ]

    [ colMark "columns" ]
    @ column col1
    @ column col2
    @ [ colMark "" ]

let rec parseOutputToPandocMarkdown
        (paths: MermaidAssetPaths option)
        (mermaidInfo: MermaidMarkdownInfo option)
        (deck: Deck)
        (slide: ParsedSlide option)
        (placement: MermaidPlacement)
        (slideNumber: int)
        (item: ParseOutput)
    : string list =
    match item with
    | MDLine text ->
        match paths with
        | Some assetPaths -> [ PreprocessParsing.rewriteMarkdownImageReferences assetPaths text ]
        | None -> [ text ]
    | MDHeader _ -> []
    | MDSection _ -> []
    | MDRule -> [ "---" ]
    | VSpace (lineUnits, _) ->
        vSpaceBlankLines slideNumber deck lineUnits
    | MermaidBlock mmd ->
        match mermaidInfo with
        | Some info ->
            let rendered =
                match slide with
                | Some slideData -> createMermaidLinkForSlide info deck slideData placement mmd
                | None -> createMermaidLink info mmd

            match rendered with
            | MDLine line -> [ line ]
            | _ -> failwith "Mermaid link creation should produce a markdown image line."
        | None ->
            failwithf "Mermaid block on slide %d requires Mermaid markdown creation info." slideNumber
    | MetaData _ -> []

let mainPlaceHolderContentToPandocMarkdown
        (paths: MermaidAssetPaths option)
        (mermaidInfo: MermaidMarkdownInfo option)
        (deck: Deck)
        (slide: ParsedSlide)
        (placement: MermaidPlacement)
        (content: MainPlaceHolderContent)
    : string list =
    let effectivePlacement =
        match content with
        | MermaidHolder _ -> placement
        | TextHolder _
        | OtherContent _ -> NoMermaidGeometry

    let items =
        match content with
        | TextHolder po
        | MermaidHolder po
        | OtherContent po -> po

    items
    |> List.collect (parseOutputToPandocMarkdown paths mermaidInfo deck (Some slide) effectivePlacement slide.SlideNumber)

let placeHolderLayoutToPandocMarkdown
        (paths: MermaidAssetPaths option)
        (mermaidInfo: MermaidMarkdownInfo option)
        (deck: Deck)
        (slide: ParsedSlide)
        (layout: PlaceHolderLayout)
    : string list =
    match layout with
    | TwoColumn (lhs, rhs) ->
        let lhsMD = mainPlaceHolderContentToPandocMarkdown paths mermaidInfo deck slide LeftColumnPlacement lhs
        let rhsMD = mainPlaceHolderContentToPandocMarkdown paths mermaidInfo deck slide RightColumnPlacement rhs
        twoColumnMarkdown lhsMD rhsMD
    | OneColumn content ->
        mainPlaceHolderContentToPandocMarkdown paths mermaidInfo deck slide OneColumnPlacement content
    | Section title ->
        [ $"# {title}" ]

let parsedSlideToPandocMarkdown (paths: MermaidAssetPaths option) (mermaidInfo: MermaidMarkdownInfo option) (deck: Deck) (slide: ParsedSlide) : string list =
    match slide.Layout with
    | Section s ->
        [ ""; $"{s}" ]
    | _ ->
        let titleText =
            slide.SlideTitle
            |> Option.defaultWith (fun () -> failwithf "Logical slide %d is missing a slide title." slide.SlideNumber)

        "" :: $"## {titleText}" :: placeHolderLayoutToPandocMarkdown paths mermaidInfo deck slide slide.Layout

let deckToPandocMarkdown (paths: MermaidAssetPaths option) (mermaidInfo: MermaidMarkdownInfo option) (deck: Deck) : string =
    let firstSlide =
        deck.FirstSlide
        |> List.collect (parseOutputToPandocMarkdown paths mermaidInfo deck None NoMermaidGeometry 0)

    let slides =
        deck.Slides
        |> List.collect (parsedSlideToPandocMarkdown paths mermaidInfo deck)

    firstSlide @ slides
    |> String.concat "\n"

let private cacheMermaidContentPngs (info: MermaidMarkdownInfo) (deck: Deck) (slide: ParsedSlide) placement content =
    let effectivePlacement =
        match content with
        | MermaidHolder _ -> placement
        | TextHolder _
        | OtherContent _ -> NoMermaidGeometry

    let items =
        match content with
        | TextHolder po
        | MermaidHolder po
        | OtherContent po -> po

    let deckMeta = getMetadataForSlide deck slide.SlideNumber

    items
    |> List.iter (function
        | MermaidBlock mmd -> renderMermaidPng info (Some deckMeta) (Some slide) effectivePlacement mmd |> ignore
        | _ -> ())

let cacheDeckMermaidPngs (info: MermaidMarkdownInfo) (deck: Deck) =
    deck.Slides
    |> List.iter (fun slide ->
        match slide.Layout with
        | Section _ -> ()
        | OneColumn content ->
            cacheMermaidContentPngs info deck slide OneColumnPlacement content
        | TwoColumn (lhs, rhs) ->
            cacheMermaidContentPngs info deck slide LeftColumnPlacement lhs
            cacheMermaidContentPngs info deck slide RightColumnPlacement rhs)
