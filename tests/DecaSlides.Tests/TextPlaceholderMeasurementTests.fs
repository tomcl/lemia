module DecaSlides.Tests.TextPlaceholderMeasurementTests

open System.IO
open System.Xml.Linq
open BuildTypes
open Expecto
open PptxHelpers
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

[<Tests>]
let textPlaceholderMeasurementTests =
    testList "TextPlaceholderMeasurement" [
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
  <a:r>
    <a:rPr sz="1800"><a:latin typeface="Consolas" /></a:rPr>
    <a:t xml:space="preserve">        return value;</a:t>
  </a:r>
</a:p>
"""

            let inheritedSources : XDocument list = []
            let availableWidthPts = 95.0
            let proseHeight, proseLines = measureTextBodyHeightAndLineCountPts 1.0 0.0 availableWidthPts inheritedSources proseTxBody
            let codeHeight, codeLines = measureTextBodyHeightAndLineCountPts 1.0 0.0 availableWidthPts inheritedSources codeTxBody

            Expect.equal proseLines 1 "the prose-style paragraph should fit on one line at this width"
            Expect.isGreaterThan codeLines 1 "indented Consolas code should wrap when indentation is preserved during measurement"
            Expect.isGreaterThan codeHeight proseHeight "preserving code indentation should increase measured height versus prose-style spacing"
    ]