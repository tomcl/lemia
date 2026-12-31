module DecaSlides.Tests.TextPlaceholderMeasurementTests

open System.IO
open System.Xml.Linq
open AppTypes
open Expecto
open PptxHelpers
open TextPlaceholderLayout
open TextPlaceholderMeasurement

let private createTxBody (paragraphsXml: string) =
    XElement.Parse(
        $"""
<p:txBody xmlns:a="http://schemas.openxmlformats.org/drawingml/2006/main" xmlns:p="http://schemas.openxmlformats.org/presentationml/2006/main">
  <a:bodyPr lIns="0" rIns="0" tIns="0" bIns="0" />
  <a:lstStyle />
  {paragraphsXml}
</p:txBody>
""")

let private resolveParagraphFontPts kind levelIndex =
    match kind with
    | Code -> 18.0
    | _ when levelIndex >= 2 -> 16.0
    | _ -> 18.0

[<Tests>]
let textPlaceholderMeasurementTests =
    testList "TextPlaceholderMeasurement" [
        testCase "layout normalizes body font family to policy body font" <| fun _ ->
            let txBody =
                createTxBody
                    """
<a:p>
  <a:r>
    <a:rPr sz="1800"><a:latin typeface="Arial" /></a:rPr>
    <a:t>normal text</a:t>
  </a:r>
</a:p>
"""

            let layout = createTextBodyLayout resolveParagraphFontPts 0.35 0.0 200.0 [] txBody
            let paragraph = layout.Paragraphs |> List.head

            Expect.equal paragraph.EffectiveFontKind Body "ordinary text should normalize to body font kind regardless of Arial template artifacts"

        testCase "layout treats numbered list items as text, and other indented paragraphs as block quotes" <| fun _ ->
            let paragraphKind bullet =
                createTxBody $"""<a:p><a:pPr marL="342900" lvl="0" indent="-342900">{bullet}</a:pPr><a:r><a:t>item</a:t></a:r></a:p>"""
                |> createTextBodyLayout resolveParagraphFontPts 0.35 0.0 200.0 []
                |> fun layout -> (List.head layout.Paragraphs).Kind

            Expect.equal (paragraphKind """<a:buAutoNum type="arabicPeriod" />""") Ordinary "a numbered item should have the size of other text"
            Expect.equal (paragraphKind "<a:buNone />") BlockQuote "an indented paragraph with no number is a block quote"

        testCase "layout preserves monospace code font kind" <| fun _ ->
            let txBody =
                createTxBody
                    """
<a:p>
  <a:pPr lvl="0" indent="0"><a:buNone /></a:pPr>
  <a:r>
    <a:rPr sz="1800"><a:latin typeface="Courier New" /></a:rPr>
    <a:t xml:space="preserve">    let x = 1</a:t>
  </a:r>
</a:p>
"""

            let layout = createTextBodyLayout resolveParagraphFontPts 0.35 0.0 200.0 [] txBody
            let paragraph = layout.Paragraphs |> List.head

            Expect.equal paragraph.EffectiveFontKind Monospace "monospace code paragraphs should normalize to monospace font kind"

        testCase "layout treats inline-monospace runs in prose as ordinary text" <| fun _ ->
            let txBody =
                createTxBody
                    """
<a:p>
  <a:pPr lvl="0" />
  <a:r>
    <a:rPr><a:latin typeface="Courier" /></a:rPr>
    <a:t>opcode</a:t>
  </a:r>
  <a:r>
    <a:rPr />
    <a:t> selects the operation</a:t>
  </a:r>
</a:p>
"""

            let layout = createTextBodyLayout resolveParagraphFontPts 0.35 0.0 200.0 [] txBody
            let paragraph = layout.Paragraphs |> List.head

            Expect.equal paragraph.Kind Ordinary "paragraphs that mix inline `code` runs with prose runs should not be classified as code blocks"
            Expect.equal paragraph.EffectiveFontKind Body "mixed inline-code-and-prose paragraphs should resolve to body font kind so they get text size, not code size"

        testCase "layout treats a single inline-monospace run without buNone as ordinary text" <| fun _ ->
            let txBody =
                createTxBody
                    """
<a:p>
  <a:pPr lvl="0" />
  <a:r>
    <a:rPr><a:latin typeface="Courier" /></a:rPr>
    <a:t>code</a:t>
  </a:r>
</a:p>
"""

            let layout = createTextBodyLayout resolveParagraphFontPts 0.35 0.0 200.0 [] txBody
            let paragraph = layout.Paragraphs |> List.head

            Expect.equal paragraph.Kind Ordinary "a Pandoc inline-code paragraph (no buNone) should stay ordinary even when its only run is monospace"

        testCase "layout removes inter-line spacing inside code blocks while preserving block-edge spacing" <| fun _ ->
            let txBody =
                createTxBody
                    """
<a:p>
  <a:pPr lvl="0" indent="0">
    <a:spcBef><a:spcPts val="1800" /></a:spcBef>
    <a:buNone />
  </a:pPr>
  <a:r>
    <a:rPr sz="1800"><a:latin typeface="Consolas" /></a:rPr>
    <a:t>let x = 1</a:t>
  </a:r>
</a:p>
<a:p>
  <a:pPr lvl="0" indent="0"><a:buNone /></a:pPr>
  <a:r>
    <a:rPr sz="1800"><a:latin typeface="Consolas" /></a:rPr>
    <a:t>let y = 2</a:t>
  </a:r>
</a:p>
"""

            let layout = createTextBodyLayout resolveParagraphFontPts 0.35 0.0 200.0 [] txBody

            Expect.equal layout.Paragraphs.Length 2 "expected two code paragraphs"
            Expect.equal layout.Paragraphs[0].SpacingBefore (Points 0.0) "the first paragraph should not introduce leading spacing"
            Expect.equal layout.Paragraphs[1].SpacingBefore (Points 0.0) "interior code paragraphs should not introduce paragraph spacing"

        testCase "layout keeps blank code paragraphs so measurement and normalization see them" <| fun _ ->
            let txBody =
                createTxBody
                    """
<a:p>
  <a:pPr>
    <a:buNone />
    <a:defRPr sz="1800"><a:latin typeface="Consolas" /></a:defRPr>
  </a:pPr>
  <a:r>
    <a:rPr sz="1800"><a:latin typeface="Consolas" /></a:rPr>
    <a:t>let x = 1</a:t>
  </a:r>
  <a:endParaRPr sz="1800" />
</a:p>
<a:p>
  <a:pPr>
    <a:buNone />
    <a:defRPr><a:latin typeface="Consolas" /></a:defRPr>
  </a:pPr>
  <a:endParaRPr />
</a:p>
<a:p>
  <a:pPr>
    <a:buNone />
    <a:defRPr sz="1800"><a:latin typeface="Consolas" /></a:defRPr>
  </a:pPr>
  <a:r>
    <a:rPr sz="1800"><a:latin typeface="Consolas" /></a:rPr>
    <a:t>let y = 2</a:t>
  </a:r>
  <a:endParaRPr sz="1800" />
</a:p>
"""

            let layout = createTextBodyLayout resolveParagraphFontPts 0.35 0.0 200.0 [] txBody
            let height, lineCount = measureTextBodyHeightAndLineCountPts resolveParagraphFontPts 1.0 0.35 0.0 200.0 [] txBody

            Expect.equal layout.Paragraphs.Length 3 "blank code paragraphs should stay in the layout model"
            Expect.equal layout.Paragraphs[1].Kind Code "blank monospace no-bullet paragraphs should be treated as code paragraphs"
            Expect.equal layout.Paragraphs[1].SpacingBefore (Points 0.0) "blank interior code paragraphs should not regain paragraph spacing"
            Expect.isGreaterThan height 0.0 "blank code paragraphs should contribute measurable height"
            Expect.equal lineCount 3 "blank code paragraphs should count as one code line during measurement"

        testCase "layout applies default paragraph spacing at code block edges" <| fun _ ->
            let txBody =
                createTxBody
                    """
<a:p>
  <a:r>
    <a:rPr sz="1800"><a:latin typeface="Calibri" /></a:rPr>
    <a:t>intro text</a:t>
  </a:r>
</a:p>
<a:p>
  <a:pPr>
    <a:buNone />
    <a:defRPr sz="1800"><a:latin typeface="Consolas" /></a:defRPr>
  </a:pPr>
  <a:r>
    <a:rPr sz="1800"><a:latin typeface="Consolas" /></a:rPr>
    <a:t>let x = 1</a:t>
  </a:r>
</a:p>
<a:p>
  <a:r>
    <a:rPr sz="1800"><a:latin typeface="Calibri" /></a:rPr>
    <a:t>after code</a:t>
  </a:r>
</a:p>
"""

            let layout = createTextBodyLayout resolveParagraphFontPts 0.35 0.0 200.0 [] txBody

            Expect.equal layout.Paragraphs.Length 3 "expected ordinary, code, ordinary paragraphs"
            Expect.equal layout.Paragraphs[1].Kind Code "the middle paragraph should be treated as code"
            Expect.equal layout.Paragraphs[1].SpacingBefore (LineUnits 0.35) "the first code paragraph in a block should get default paragraph spacing above it"
            Expect.equal layout.Paragraphs[2].SpacingBefore (LineUnits 0.35) "ordinary text after a code block should get default paragraph spacing above it"

        testCase "layout preserves explicit spacer paragraph height and clears following spacing" <| fun _ ->
            let txBody =
                createTxBody
                    """
<a:p>
  <a:r>
    <a:rPr sz="1800"><a:latin typeface="Calibri" /></a:rPr>
    <a:t>above</a:t>
  </a:r>
</a:p>
<a:p>
  <a:pPr>
    <a:spcAft><a:spcPts val="2400" /></a:spcAft>
    <a:buNone />
  </a:pPr>
  <a:endParaRPr sz="100" />
</a:p>
<a:p>
  <a:r>
    <a:rPr sz="1800"><a:latin typeface="Calibri" /></a:rPr>
    <a:t>below</a:t>
  </a:r>
</a:p>
"""

            let layout = createTextBodyLayout resolveParagraphFontPts 0.35 0.0 200.0 [] txBody

            Expect.equal layout.Paragraphs.Length 3 "expected ordinary, spacer, ordinary paragraphs"
            Expect.equal layout.Paragraphs[1].Kind SyntheticSpacer "the middle paragraph should be recognized as a synthetic spacer"
            Expect.equal layout.Paragraphs[1].SpacerHeight (Some (Points 24.0)) "spacer height should come from explicit spacing points"
            Expect.equal layout.Paragraphs[2].SpacingBefore (Points 0.0) "content following a spacer paragraph should not gain extra spacing again"

        testCase "synthetic spacer paragraphs keep a minimal end-paragraph font size" <| fun _ ->
            let paragraph =
                createTxBody """
<a:p>
  <a:pPr>
    <a:spcAft><a:spcPts val="2400" /></a:spcAft>
    <a:buNone />
  </a:pPr>
  <a:endParaRPr sz="100" />
</a:p>
"""
                |> fun txBody -> txBody.Elements(xname aNs "p") |> Seq.head

            let endPara = paragraph.Element(xname aNs "endParaRPr")
            let sz = endPara.Attribute(System.Xml.Linq.XName.Get "sz").Value

            Expect.equal sz "100" "synthetic spacer paragraphs should use a minimal end-paragraph font size so only spcAft contributes visible spacing"

        testCase "monospace code measurement preserves indentation width" <| fun _ ->
            let proseTxBody =
                createTxBody
                    """
<a:p>
  <a:r>
    <a:rPr sz="1800"><a:latin typeface="Calibri" /></a:rPr>
    <a:t>return value;</a:t>
  </a:r>
</a:p>
"""

            let codeTxBody =
                createTxBody
                    """
<a:p>
  <a:pPr lvl="0" indent="0"><a:buNone /></a:pPr>
  <a:r>
    <a:rPr sz="1800"><a:latin typeface="Consolas" /></a:rPr>
    <a:t xml:space="preserve">        return value;</a:t>
  </a:r>
</a:p>
"""

            let inheritedSources : XDocument list = []
            let availableWidthPts = 95.0
            let proseHeight, proseLines = measureTextBodyHeightAndLineCountPts resolveParagraphFontPts 1.0 0.0 0.0 availableWidthPts inheritedSources proseTxBody
            let codeHeight, codeLines = measureTextBodyHeightAndLineCountPts resolveParagraphFontPts 1.0 0.0 0.0 availableWidthPts inheritedSources codeTxBody

            Expect.equal proseLines 1 "the prose-style paragraph should fit on one line at this width"
            Expect.isGreaterThan codeLines 1 "indented Consolas code should wrap when indentation is preserved during measurement"
            Expect.isGreaterThan codeHeight proseHeight "preserving code indentation should increase measured height versus prose-style spacing"
    ]