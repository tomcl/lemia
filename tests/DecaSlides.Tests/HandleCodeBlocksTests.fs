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
            Expect.isFalse (slideText.Contains "LEMIA_CODEBLOCK_") "the placeholder text should be removed from the slide"
    ]