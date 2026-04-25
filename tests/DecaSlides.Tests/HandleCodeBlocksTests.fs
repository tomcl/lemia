module DecaSlides.Tests.HandleCodeBlocksTests

open System.IO
open System.Xml.Linq
open BuildTypes
open Expecto
open HandleCodeBlocks
open MarkdownCreation
open PptxHelpers
open TestHelpers

let private createSlideXmlWithBody (slidePath: string) (titleText: string) (bodyParagraphs: string list) =
    let bodyXml =
        bodyParagraphs
        |> List.map (fun text ->
            let escaped = System.Security.SecurityElement.Escape text
            $"""
      <a:p>
        <a:r>
          <a:rPr lang="en-US" dirty="0" smtClean="0"><a:latin typeface="Consolas" /></a:rPr>
          <a:t>{escaped}</a:t>
        </a:r>
        <a:endParaRPr lang="en-US" dirty="0" />
      </a:p>""")
        |> String.concat ""

    let escapedTitle = System.Security.SecurityElement.Escape titleText
    let xml =
        $"""<?xml version="1.0" encoding="UTF-8" standalone="yes"?>
<p:sld xmlns:a="http://schemas.openxmlformats.org/drawingml/2006/main" xmlns:p="http://schemas.openxmlformats.org/presentationml/2006/main">
  <p:cSld>
    <p:spTree>
      <p:nvGrpSpPr>
        <p:cNvPr id="1" name="" />
        <p:cNvGrpSpPr />
        <p:nvPr />
      </p:nvGrpSpPr>
      <p:grpSpPr />
      <p:sp>
        <p:nvSpPr>
          <p:cNvPr id="2" name="Title 1" />
          <p:cNvSpPr />
          <p:nvPr>
            <p:ph type="title" />
          </p:nvPr>
        </p:nvSpPr>
        <p:spPr />
        <p:txBody>
          <a:bodyPr />
          <a:lstStyle />
          <a:p>
            <a:r>
              <a:t>{escapedTitle}</a:t>
            </a:r>
          </a:p>
        </p:txBody>
      </p:sp>
      <p:sp>
        <p:nvSpPr>
          <p:cNvPr id="3" name="Content Placeholder 2" />
          <p:cNvSpPr />
          <p:nvPr>
            <p:ph type="body" idx="1" />
          </p:nvPr>
        </p:nvSpPr>
        <p:spPr />
        <p:txBody>
          <a:bodyPr />
          <a:lstStyle />{bodyXml}
        </p:txBody>
      </p:sp>
    </p:spTree>
  </p:cSld>
</p:sld>
"""

    writeAllText slidePath xml

let private applyCodeBlockToSingleSlide (fenceSuffix: string) (codeLines: string list) =
    let unzipDir = Path.Combine(Path.GetTempPath(), $"decaslides-codeblock-{System.Guid.NewGuid():N}")
    let slidePath = Path.Combine(unzipDir, "ppt", "slides", "slide1.xml")
    let placeholder = codeBlockPlaceholderText fenceSuffix codeLines |> Option.defaultWith (fun () -> failwith "expected placeholder")

    createSlideXmlWithBody slidePath "Intro" [ placeholder ]

    let parseOutput =
        { emptyPreprocessResult with
            Deck =
                { emptyPreprocessResult.Deck with
                    Slides =
                        [ { SlideNumber = 1
                            SlideTitle = Some "Intro"
                            SlideMeta = None
                            SlideInfo = { SlideInfo.empty with SlidePosition = { SectionslidesBefore = 0; TitleText = Some "Intro" } }
                            Layout = OneColumn (TextHolder [ CodeBlock (fenceSuffix, codeLines) ]) } ] } }

    try
        let state = postProcessState unzipDir parseOutput |> applyCodeBlocksInAllSlides
        XDocument.Load(getSlidePath state.UnzipDir 1)
    finally
        if Directory.Exists unzipDir then
            Directory.Delete(unzipDir, true)

[<Tests>]
let handleCodeBlocksTests =
    testList "HandleCodeBlocks.applyCodeBlocksInAllSlides" [
        testCase "replaces F# placeholders in generated slides with highlighted code runs" <| fun _ ->
            let slideDoc = applyCodeBlockToSingleSlide "fsharp" [ "let x = 1"; "printfn \"%d\" x" ]
            let paragraphTexts =
                slideDoc.Descendants(xname aNs "p")
                |> Seq.map (fun paragraph ->
                    paragraph.Descendants(xname aNs "t")
                    |> Seq.map _.Value
                    |> String.concat "")
                |> Seq.toList
            let slideText = paragraphTexts |> String.concat "\n"

            Expect.contains paragraphTexts "let x = 1" "the first line of code should be inserted"
            Expect.contains paragraphTexts "printfn \"%d\" x" "the second line of code should be inserted"
            Expect.stringContains (slideDoc.ToString()) "<a:srgbClr val=\"0000C0\"" "keyword runs should receive syntax-highlight colours"
            Expect.stringContains (slideDoc.ToString()) "typeface=\"Consolas\"" "syntax-highlighted code runs should use Consolas"
            Expect.isFalse (slideText.Contains "LEMIA_CODEBLOCK_") "the placeholder text should be removed from the slide"

        testCase "replaces ColorCode-backed placeholders in generated slides with highlighted code runs" <| fun _ ->
            let slideDoc = applyCodeBlockToSingleSlide "csharp" [ "int value = 1;"; "// note" ]
            let paragraphTexts =
                slideDoc.Descendants(xname aNs "p")
                |> Seq.map (fun paragraph ->
                    paragraph.Descendants(xname aNs "t")
                    |> Seq.map _.Value
                    |> String.concat "")
                |> Seq.toList
            let slideText = paragraphTexts |> String.concat "\n"

            Expect.contains paragraphTexts "int value = 1;" "the first C# line should be inserted"
            Expect.contains paragraphTexts "// note" "the comment line should be inserted"
            Expect.stringContains (slideDoc.ToString()) "<a:srgbClr val=\"0000C0\"" "keyword runs from other supported languages should be colored"
            Expect.stringContains (slideDoc.ToString()) "typeface=\"Consolas\"" "other syntax-highlighted code runs should use Consolas"
            Expect.isFalse (slideText.Contains "LEMIA_CODEBLOCK_") "the placeholder text should be removed from the slide"

        testCase "preserves blank code lines as explicit no-bullet paragraphs" <| fun _ ->
            let slideDoc = applyCodeBlockToSingleSlide "fsharp" [ "let x = 1"; ""; "printfn \"%d\" x" ]
            let paragraphs = slideDoc.Descendants(xname aNs "p") |> Seq.toList
            let hasBlankCodeParagraph =
                paragraphs
                |> List.exists (fun paragraph ->
                    let text =
                        paragraph.Descendants(xname aNs "t")
                        |> Seq.map _.Value
                        |> String.concat ""
                    text = ""
                    && not (isNull (paragraph.Descendants(xname aNs "buNone") |> Seq.tryHead |> Option.toObj)))

            Expect.isTrue hasBlankCodeParagraph "blank lines in highlighted code should remain as explicit no-bullet paragraphs so later font sizing and measurement can keep them"

        testCase "keeps paragraph spacing only at the edges of a code block" <| fun _ ->
            let slideDoc = applyCodeBlockToSingleSlide "fsharp" [ "let x = 1"; "let y = 2"; "printfn \"%d\" (x + y)" ]
            let codeParagraphs =
                slideDoc.Descendants(xname aNs "p")
                |> Seq.filter (fun paragraph ->
                    let text =
                        paragraph.Descendants(xname aNs "t")
                        |> Seq.map _.Value
                        |> String.concat ""
                    text = "let x = 1" || text = "let y = 2" || text = "printfn \"%d\" (x + y)")
                |> Seq.toList

            let hasSpcBef (paragraph: XElement) = not (isNull (paragraph.Descendants(xname aNs "spcBef") |> Seq.tryHead |> Option.toObj))
            let hasSpcAft (paragraph: XElement) = not (isNull (paragraph.Descendants(xname aNs "spcAft") |> Seq.tryHead |> Option.toObj))

            Expect.equal codeParagraphs.Length 3 "the three code lines should become three generated paragraphs"
            Expect.isFalse (hasSpcAft codeParagraphs[0]) "the first code paragraph should not add block-ending spacing"
            Expect.isFalse (hasSpcBef codeParagraphs[1]) "interior code paragraphs should not keep paragraph-before spacing"
            Expect.isFalse (hasSpcAft codeParagraphs[1]) "interior code paragraphs should not add paragraph-after spacing"
            Expect.isFalse (hasSpcBef codeParagraphs[2]) "the last code paragraph should not regain inter-line paragraph-before spacing"
            Expect.isFalse (hasSpcAft codeParagraphs[2]) "the last code paragraph should not own trailing spacing because normalized placeholder formatting applies boundary spacing later"

        testCase "blank interior code paragraphs remain spacing-free special blocks" <| fun _ ->
            let slideDoc = applyCodeBlockToSingleSlide "fsharp" [ "let x = 1"; ""; "let y = 2" ]
            let blankParagraphOpt =
                slideDoc.Descendants(xname aNs "p")
                |> Seq.tryFind (fun paragraph ->
                    let text =
                        paragraph.Descendants(xname aNs "t")
                        |> Seq.map _.Value
                        |> String.concat ""
                    text = ""
                    && not (isNull (paragraph.Element(xname aNs "pPr")))
                    && not (isNull ((paragraph.Element(xname aNs "pPr")).Element(xname aNs "defRPr"))))

            match blankParagraphOpt with
            | None -> failtest "expected a blank generated code paragraph"
            | Some blankParagraph ->
                let pPr = blankParagraph.Element(xname aNs "pPr")
                Expect.isTrue (not (isNull (pPr.Element(xname aNs "buNone")))) "blank code paragraph should remain a no-bullet paragraph"
                Expect.isTrue (not (isNull ((pPr.Element(xname aNs "defRPr")).Element(xname aNs "latin")))) "blank code paragraph should carry default run font information"
                Expect.isTrue (isNull (pPr.Element(xname aNs "spcBef"))) "blank interior code paragraph should not carry paragraph-before spacing"
    ]