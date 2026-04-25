module HandleCodeBlocks

open System
open System.IO
open System.Xml.Linq
open BuildTypes
open DeckQualityHelpers
open ErrorHandling
open FSharpClassifier
open FSharpColorStyle
open MarkdownCreation
open OtherLanguageClassify
open PptxHelpers
open Utilities

let private textShapeNames =
    set [ "sp" ]

let private xmlNs = XNamespace.Xml

type private HandledCodeBlock =
    { Placeholder: string
      FenceSuffix: string
      Code: string }

let private isFSharpFenceSuffix (fenceSuffix: string) =
    let languageName = fenceSuffix.Trim()
    equalsIgnoreCase languageName "fsharp"
    || equalsIgnoreCase languageName "f#"

let private tryGetCodeBlockPlaceholder (fenceSuffix: string, lines: string list) =
    codeBlockPlaceholderText fenceSuffix lines

let private getShapeText (shape: XElement) =
    shape.Descendants(xname aNs "t")
    |> Seq.map _.Value
    |> String.concat ""

let private paragraphText (paragraph: XElement) =
    paragraph.Descendants(xname aNs "t")
    |> Seq.map _.Value
    |> String.concat ""

let private tryGetTemplateRunProps (paragraph: XElement) =
    paragraph.Descendants(xname aNs "rPr")
    |> Seq.tryHead
    |> Option.map XElement

let private tryGetTemplateParagraphProps (paragraph: XElement) =
    paragraph.Element(xname aNs "pPr")
    |> Option.ofObj
    |> Option.map XElement

let private tryGetTemplateEndParaRunProps (paragraph: XElement) =
    paragraph.Element(xname aNs "endParaRPr")
    |> Option.ofObj
    |> Option.map XElement

let private tryGetTemplateRunSize (templateRunPropsOpt: XElement option) =
    templateRunPropsOpt
    |> Option.bind (fun runProps ->
        match runProps.Attribute(XName.Get "sz") with
        | null -> None
        | attr -> Some attr.Value)

let private ensureEndParaRunSize (templateRunPropsOpt: XElement option) (endParaRPr: XElement) =
    if isNull (endParaRPr.Attribute(XName.Get "sz")) then
        match tryGetTemplateRunSize templateRunPropsOpt with
        | Some size -> endParaRPr.SetAttributeValue(XName.Get "sz", size)
        | None -> ()

let private setRunBooleanAttr (name: string) (enabled: bool) (runProps: XElement) =
    let attrName = XName.Get name

    if enabled then
        runProps.SetAttributeValue(attrName, 1)
    else
        let attr = runProps.Attribute attrName
        if not (isNull attr) then attr.Remove()

let private setRunColour (Colour colourHex) (runProps: XElement) =
    runProps.Elements(xname aNs "solidFill") |> Seq.toList |> List.iter (fun el -> el.Remove())
    runProps.Add(
        XElement(
            xname aNs "solidFill",
            XElement(
                xname aNs "srgbClr",
                XAttribute(XName.Get "val", colourHex)
            )
        )
    )

let private setRunTypeface (typeface: string) (runProps: XElement) =
    let setTypefaceElement localName =
        match runProps.Element(xname aNs localName) with
        | null ->
            runProps.Add(
                XElement(
                    xname aNs localName,
                    XAttribute(XName.Get "typeface", typeface)
                )
            )
        | el ->
            el.SetAttributeValue(XName.Get "typeface", typeface)

    setTypefaceElement "latin"
    setTypefaceElement "ea"
    setTypefaceElement "cs"

let private makeRunProps (templateRunPropsOpt: XElement option) (style: RunStyle) =
    let runProps =
        templateRunPropsOpt
        |> Option.map XElement
        |> Option.defaultWith (fun () -> XElement(xname aNs "rPr"))

    setRunBooleanAttr "b" style.Bold runProps
    setRunBooleanAttr "i" style.Italic runProps
    setRunColour style.Foreground runProps
    setRunTypeface "Consolas" runProps
    runProps

let private makeTextElement (text: string) =
    let textElement = XElement(xname aNs "t", text)
    textElement.SetAttributeValue(XName.Get("space", xmlNs.NamespaceName), "preserve")
    textElement

let private ensureParagraphProps (paragraph: XElement) =
    match paragraph.Element(xname aNs "pPr") with
    | null ->
        let pPr = XElement(xname aNs "pPr")
        paragraph.AddFirst pPr
        pPr
    | pPr -> pPr

let private ensureParagraphNoBullet (paragraph: XElement) =
    let pPr = ensureParagraphProps paragraph

    if isNull (pPr.Element(xname aNs "buNone")) then
        pPr.Add(XElement(xname aNs "buNone"))

let private ensureDefaultRunProps (paragraph: XElement) =
    let pPr = ensureParagraphProps paragraph

    match pPr.Element(xname aNs "defRPr") with
    | null ->
        let defRPr = XElement(xname aNs "defRPr")
        pPr.Add defRPr
        defRPr
    | defRPr ->
        defRPr

let private setTypefaceElements (typeface: string) (runProps: XElement) =
    let setTypefaceElement localName =
        match runProps.Element(xname aNs localName) with
        | null ->
            runProps.Add(
                XElement(
                    xname aNs localName,
                    XAttribute(XName.Get "typeface", typeface)
                )
            )
        | el ->
            el.SetAttributeValue(XName.Get "typeface", typeface)

    setTypefaceElement "latin"
    setTypefaceElement "ea"
    setTypefaceElement "cs"

let private ensureCodeParagraphDefaults (paragraph: XElement) =
    let defRPr = ensureDefaultRunProps paragraph
    setTypefaceElements "Consolas" defRPr

let private cloneParagraphSpacing (propName: string) (templateParagraphPropsOpt: XElement option) =
    templateParagraphPropsOpt
    |> Option.bind (fun props ->
        match props.Element(xname aNs propName) with
        | null -> None
        | spacing -> Some(XElement spacing))

let private insertParagraphPropBeforeContent (pPr: XElement) (prop: XElement) =
    match pPr.Elements() |> Seq.tryFind (fun el ->
        let localName = el.Name.LocalName
        localName.StartsWith("bu", StringComparison.Ordinal) || localName = "tabLst" || localName = "defRPr") with
    | Some anchor -> anchor.AddBeforeSelf prop
    | None -> pPr.Add prop

let private setCodeParagraphSpacing (templateParagraphPropsOpt: XElement option) (isFirstLine: bool) (isLastLine: bool) (paragraph: XElement) =
    let pPr = ensureParagraphProps paragraph
    pPr.Elements(xname aNs "spcBef") |> Seq.toList |> List.iter (fun el -> el.Remove())
    pPr.Elements(xname aNs "spcAft") |> Seq.toList |> List.iter (fun el -> el.Remove())

    if isFirstLine then
        match cloneParagraphSpacing "spcBef" templateParagraphPropsOpt with
        | Some spacing -> insertParagraphPropBeforeContent pPr spacing
        | None -> ()

    if isLastLine then
        let spacingOpt =
            cloneParagraphSpacing "spcAft" templateParagraphPropsOpt
            |> Option.orElseWith (fun () -> cloneParagraphSpacing "spcBef" templateParagraphPropsOpt |> Option.map (fun spacing -> XElement(xname aNs "spcAft", spacing.Elements())))

        match spacingOpt with
        | Some spacing -> insertParagraphPropBeforeContent pPr spacing
        | None -> ()

let private makeRun (templateRunPropsOpt: XElement option) (style: RunStyle) (text: string) =
    XElement(
        xname aNs "r",
        makeRunProps templateRunPropsOpt style,
        makeTextElement text
    )

let private tokenText token =
    match token with
    | FSharpLexer.Identifier s -> s
    | FSharpLexer.Operator s -> s
    | FSharpLexer.Bracket s -> s
    | FSharpLexer.NumberLit s -> s
    | FSharpLexer.CharLit s -> s
    | FSharpLexer.StringStart s -> s
    | FSharpLexer.StringEnd s -> s
    | FSharpLexer.StringFragment s -> s
    | FSharpLexer.InterpolationStart -> "{"
    | FSharpLexer.InterpolationEnd -> "}"
    | FSharpLexer.Comment s -> s
    | FSharpLexer.Whitespace s -> s
    | FSharpLexer.Newline -> ""
    | FSharpLexer.Unknown s -> s

let private fsharpHighlightedLines (code: string) =
    let styledTokens = colourString code

    (([], []), styledTokens)
    ||> List.fold (fun (currentLine, allLines) (style, token) ->
        match token with
        | FSharpLexer.Newline -> [], List.rev currentLine :: allLines
        | _ -> (style, tokenText token) :: currentLine, allLines)
    |> fun (currentLine, allLines) -> List.rev (List.rev currentLine :: allLines)

let private tryHighlightedLines (fenceSuffix: string) (code: string) =
    if isFSharpFenceSuffix fenceSuffix then
        Some(fsharpHighlightedLines code)
    else
        OtherLanguageClassify.tryHighlight fenceSuffix code

let private paragraphsFromHighlightedLines (templateParagraph: XElement) (highlightedLines: (RunStyle * string) list list) =
    let templateRunPropsOpt = tryGetTemplateRunProps templateParagraph
    let templateParagraphPropsOpt = tryGetTemplateParagraphProps templateParagraph
    let templateEndParaRunPropsOpt = tryGetTemplateEndParaRunProps templateParagraph

    let totalLineCount = highlightedLines |> List.length

    let makeParagraph index lineTokens =
        let paragraph = XElement(xname aNs "p")

        match templateParagraphPropsOpt with
        | Some props -> paragraph.Add(XElement props)
        | None -> ()

        ensureCodeParagraphDefaults paragraph
        setCodeParagraphSpacing templateParagraphPropsOpt (index = 0) (index = totalLineCount - 1) paragraph

        match lineTokens with
        | [] ->
            ensureParagraphNoBullet paragraph
        | _ ->
            lineTokens
            |> List.iter (fun (style, text) ->
                if text <> "" then
                    paragraph.Add(makeRun templateRunPropsOpt style text))

        match templateEndParaRunPropsOpt with
        | Some endParaRPr ->
            let endPara = XElement endParaRPr
            ensureEndParaRunSize templateRunPropsOpt endPara
            paragraph.Add endPara
        | None ->
            let endPara = XElement(xname aNs "endParaRPr")
            ensureEndParaRunSize templateRunPropsOpt endPara
            paragraph.Add endPara

        paragraph

    highlightedLines |> List.mapi makeParagraph

let private replaceCodeBlockParagraphsInShape (shape: XElement) (replacements: Map<string, HandledCodeBlock>) =
    match shape.Element(xname pNs "txBody") with
    | null -> false
    | txBody ->
        let mutable changed = false
        let paragraphs = txBody.Elements(xname aNs "p") |> Seq.toList

        for paragraph in paragraphs do
            let text = paragraphText paragraph
            match replacements |> Map.tryFind text with
            | Some block ->
                match tryHighlightedLines block.FenceSuffix block.Code with
                | Some highlightedLines ->
                    let newParagraphs = paragraphsFromHighlightedLines paragraph highlightedLines
                    match newParagraphs with
                    | [] -> ()
                    | firstParagraph :: extraParagraphs ->
                        paragraph.AddBeforeSelf firstParagraph
                        extraParagraphs |> List.iter paragraph.AddBeforeSelf
                        paragraph.Remove()
                        changed <- true
                | None -> ()
            | None -> ()

        changed

let private tryResolveSlideNumberMap (state: PresentationPostProcessState) =
    let allOutputSlides = getOutputSlides state.UnzipDir
    let slidePositions =
        state.SourceData.Deck
        |> deckSlidePositionsMap
        |> Map.toList

    trimInitialOutputSlidesForLogicalDeck slidePositions allOutputSlides
    |> Result.bind (resolveLogicalSlidesToOutputSlides slidePositions)
    |> Result.map Map.ofList

let private handledCodeBlocksByLogicalSlide (deck: Deck) =
    let collectFromItems items =
        items
        |> List.choose (function
            | CodeBlock (fenceSuffix, lines) ->
                match tryGetCodeBlockPlaceholder (fenceSuffix, lines) with
                | Some placeholder ->
                    Some
                        (placeholder,
                         { Placeholder = placeholder
                           FenceSuffix = fenceSuffix
                           Code = String.concat "\n" lines })
                | None -> None
            | _ -> None)

    let collectFromContent = function
        | TextHolder items
        | MermaidHolder items
        | OtherContent items -> collectFromItems items

    deck.Slides
    |> List.choose (fun slide ->
        let replacements =
            match slide.Layout with
            | Section _ -> []
            | OneColumn content -> collectFromContent content
            | TwoColumn (lhs, rhs) -> collectFromContent lhs @ collectFromContent rhs

        if List.isEmpty replacements then None
        else Some(slide.SlideNumber, replacements |> Map.ofList))
    |> Map.ofList

let private applyCodeBlocksToSlide (slidePath: string) (replacements: Map<string, HandledCodeBlock>) =
    let slideDoc = XDocument.Load slidePath

    let changed =
        slideShapeElements textShapeNames slideDoc
        |> Seq.filter (fun shape ->
            let shapeText = getShapeText shape
            replacements |> Map.exists (fun placeholder _ -> shapeText.Contains placeholder))
        |> Seq.fold (fun changed shape -> replaceCodeBlockParagraphsInShape shape replacements || changed) false

    if changed then
        slideDoc.Save slidePath

    changed

let applyCodeBlocksInAllSlides (state: PresentationPostProcessState) =
    let codeBlocksByLogicalSlide = handledCodeBlocksByLogicalSlide state.SourceData.Deck

    if Map.isEmpty codeBlocksByLogicalSlide then
        state
    else
        match tryResolveSlideNumberMap state with
        | Error(_, message) ->
            raisePresentationBuildError (PptxProcessingFailed (Some message, 0, message))
        | Ok slideNumberMap ->
            codeBlocksByLogicalSlide
            |> Map.iter (fun logicalSlide replacements ->
                match slideNumberMap |> Map.tryFind logicalSlide with
                | Some outputSlideNumber ->
                    let slidePath = getSlidePath state.UnzipDir outputSlideNumber
                    if File.Exists slidePath && applyCodeBlocksToSlide slidePath replacements then
                        log state.Log $"Applied highlighted code blocks on slide {outputSlideNumber}"
                | None -> ())

            state



