module StackedColumnTests

open System.Xml.Linq
open AppHelpers
open AppTypes
open Expecto
open PptxHelpers

let private column lines = OtherContent(lines |> List.map MDLine)
let private oneColumn lines = OneColumn(column lines)
let private table = [ "| A | B |"; "|---|---|"; "| 1 | 2 |" ]

[<Tests>]
let layoutNeedsStackingTests =
    testList "AppHelpers.layoutNeedsStacking" [
        let check name expected layout =
            testCase name <| fun _ -> Expect.equal (layoutNeedsStacking layout) expected name

        check "text above a table" true (oneColumn ([ "Text"; "" ] @ table))
        check "table then blank lines and spacing" false (OneColumn(OtherContent((table |> List.map MDLine) @ [ MDLine ""; VSpace(1.0m, "x") ])))
        check "table caption" true (oneColumn (table @ [ ""; "Table: My caption" ]))
        check "text only" false (oneColumn [ "Text"; ""; "* item" ])
        check "table only" false (oneColumn table)
        check "text and table in different columns" false (TwoColumn(column [ "Text" ], column table))
        check "text above a picture" true (oneColumn [ "Text"; ""; "![](a.png)" ])
        check "table without outer bars" true (oneColumn [ "A | B"; "---|---"; "1 | 2"; ""; "Text" ])
        check "table made with spaces" true (oneColumn [ "  A    B"; "---- ----"; "  1    2"; ""; "Text" ])
        check "text below a table" true (oneColumn (table @ [ ""; "Text" ]))
        check "text below a picture" true (oneColumn [ "![](a.png)"; ""; "Text" ])
        check "two tables" true (oneColumn (table @ [ "" ] @ table))
        check "right column only" true (TwoColumn(column [ "Text" ], column (table @ [ ""; "Text" ])))
    ]

let private tableShape (cell: string) =
    XElement.Parse(
        $"""
<p:graphicFrame xmlns:a="http://schemas.openxmlformats.org/drawingml/2006/main" xmlns:p="http://schemas.openxmlformats.org/presentationml/2006/main">
  <a:tbl><a:tblPr firstRow="1" /><a:tblGrid><a:gridCol w="1270000" /></a:tblGrid>
    <a:tr h="0"><a:tc><a:txBody><a:bodyPr /><a:p><a:r><a:t>A</a:t></a:r></a:p></a:txBody></a:tc></a:tr>
    <a:tr h="0"><a:tc><a:txBody><a:bodyPr /><a:p><a:r>{cell}</a:r></a:p></a:txBody></a:tc></a:tr>
  </a:tbl>
</p:graphicFrame>""")

/// Row heights in points, for 16pt text in a column 100pt wide.
let private rowHeights cell =
    PptxFlow.measureTableRowsEmu 16.0 (tableShape cell) |> List.map (fun (_, emu) -> float emu / 12700.0)

[<Tests>]
let tableRowTests =
    testList "PptxFlow.measureTableRowsEmu" [
        testCase "one-line rows have PowerPoint's height" <| fun _ ->
            for height in rowHeights "<a:t>1</a:t>" do
                Expect.floatClose { absolute = 0.6; relative = 0.0 } height 26.4 "row height at 16pt"

        testCase "a long cell makes its row higher" <| fun _ ->
            match rowHeights "<a:t>a longer cell which has to wrap</a:t>" with
            | [ header; row ] -> Expect.isGreaterThan row (header + 15.0) "wrapped row"
            | rows -> failtestf "expected two rows, got %A" rows

        testCase "code is measured as wide as Courier" <| fun _ ->
            // 9 characters: 79pt in Consolas, 86pt in Courier. The cell has room for 85.6pt.
            match rowHeights """<a:rPr><a:latin typeface="Courier" /></a:rPr><a:t>ADD R0,R1</a:t>""" with
            | [ header; row ] -> Expect.isGreaterThan row (header + 10.0) "wrapped row"
            | rows -> failtestf "expected two rows, got %A" rows
    ]

let private formulaHeight isInline (xml: string) =
    let el = XElement.Parse($"""<m:oMath xmlns:m="http://schemas.openxmlformats.org/officeDocument/2006/math">{xml}</m:oMath>""")
    (MathMeasurements.measureMath isInline 16.0 el).TotalHeight

let private run text = $"<m:r><m:t>{text}</m:t></m:r>"
let private sum upper = $"""<m:nary><m:sub>{run "i"}</m:sub><m:sup>{run upper}</m:sup><m:e>{run "x"}</m:e></m:nary>"""

[<Tests>]
let mathHeightTests =
    testList "MathMeasurements" [
        testCase "an invisible limit has no height" <| fun _ ->
            Expect.isLessThan (formulaHeight false (sum "\u200b")) (formulaHeight false (sum "n")) "sum without an upper limit"

        testCase "math in a line of text is lower than on its own" <| fun _ ->
            let fraction = $"""<m:f><m:num>{run "a"}</m:num><m:den>{run "b"}</m:den></m:f>"""
            for formula in [ sum "n"; fraction ] do
                Expect.isLessThan (formulaHeight true formula) (formulaHeight false formula) "inline"
    ]

let private pandocJson =
    """{"blocks":[
{"t":"Header","c":[2,["",[],[]],[{"t":"Str","c":"One"}]]},
{"t":"Para","c":[{"t":"Str","c":"Some"},{"t":"Space"},{"t":"Strong","c":[{"t":"Str","c":"bold"}]},{"t":"Math","c":[{"t":"InlineMath"},"x^2"]}]},
{"t":"Para","c":[{"t":"Image","c":[["",[],[]],[{"t":"Str","c":"alt"}],["a.png",""]]}]},
{"t":"Para","c":[{"t":"Str","c":"0123456789abcdef0123456789abcdef"}]},
{"t":"Div","c":[["",["notes"],[]],[{"t":"Para","c":[{"t":"Str","c":"note"}]}]]},
{"t":"Header","c":[2,["",[],[]],[{"t":"Str","c":"Two"}]]},
{"t":"Header","c":[3,["",[],[]],[{"t":"Str","c":"Sub"}]]},
{"t":"CodeBlock","c":[["",[],[]],"a = 1"]}]}"""

[<Tests>]
let missingTextTests =
    testList "MissingText" [
        testCase "reads the text and pictures of each slide" <| fun _ ->
            match MissingText.slidesFromPandocJson pandocJson with
            | [ one; two ] ->
                Expect.equal (one.Texts |> List.filter ((<>) "")) [ "One"; "Some bold" ] "no notes, math or spacing"
                Expect.equal one.Pictures 1 "pictures"
                Expect.equal one.SizedPictures 0 "sized pictures"
                Expect.equal one.Tables 0 "tables"
                Expect.equal two.Texts [ "Two"; "Sub"; "a = 1" ] "second slide"
            | slides -> failtestf "expected two slides, got %A" slides

        testCase "reports text that is not on the slide" <| fun _ ->
            Expect.equal (MissingText.missingTexts "Title“Here” – text" [ "\"Here\" -- text"; "Gone" ]) [ "Gone" ] "missing"

        testCase "reports text that is on the slide fewer times" <| fun _ ->
            Expect.equal (MissingText.missingTexts "same" [ "same"; "same" ]) [ "same" ] "repeated"
    ]
