module DecaSlides.Tests.SyntaxClassifierTests

open Expecto
open FSharpLexer
open FSharpClassifier
open FSharpColorStyle

let private renderTokens (tokens: Token list) =
    tokens
    |> List.map (function
        | Identifier s -> s
        | Operator s -> s
        | Bracket s -> s
        | NumberLit s -> s
        | CharLit s -> s
        | StringStart s -> s
        | StringEnd s -> s
        | StringFragment s -> s
        | InterpolationStart -> "{"
        | InterpolationEnd -> "}"
        | Comment s -> s
        | Whitespace s -> s
        | Newline -> "\n"
        | Unknown s -> s)
    |> String.concat ""

let private classifications (pairs: (Classification * Token) list) =
    pairs |> List.map (fun (cls, token) -> $"{cls}:{token}")

[<Tests>]
let lexerRoundTripTests =
    testList "Lexer.tokenise round-trip" [
        testCase "preserves source text apart from newline normalisation" <| fun _ ->
            let source = "module Sample\r\n\r\nlet add x y = x + y // sum\r\nlet text = $\"value = {add 1 2}\"\r\n"
            let tokens = tokenise source

            Expect.equal (renderTokens tokens) (source.Replace("\r\n", "\n")) "rendering tokens should reconstruct the source with normalised newlines"
    ]

[<Tests>]
let lexerFragmentTests =
    testList "Lexer.tokenise F# fragments" [
        testCase "handles nested comments, active patterns, and interpolated strings" <| fun _ ->
            let source = "let (|Foo|Bar|_|) input = (* outer (* inner *) outer *) match input with | Some value -> $\"{value + 1}\" | None -> \"missing\""
            let tokens = tokenise source

            Expect.equal tokens [
                Identifier "let"
                Whitespace " "
                Bracket "("
                Operator "|"
                Identifier "Foo"
                Operator "|"
                Identifier "Bar"
                Operator "|"
                Identifier "_"
                Operator "|"
                Bracket ")"
                Whitespace " "
                Identifier "input"
                Whitespace " "
                Operator "="
                Whitespace " "
                Comment "(* outer (* inner *) outer *)"
                Whitespace " "
                Identifier "match"
                Whitespace " "
                Identifier "input"
                Whitespace " "
                Identifier "with"
                Whitespace " "
                Operator "|"
                Whitespace " "
                Identifier "Some"
                Whitespace " "
                Identifier "value"
                Whitespace " "
                Operator "->"
                Whitespace " "
                StringStart "$\""
                InterpolationStart
                Identifier "value"
                Whitespace " "
                Operator "+"
                Whitespace " "
                NumberLit "1"
                InterpolationEnd
                StringEnd "\""
                Whitespace " "
                Operator "|"
                Whitespace " "
                Identifier "None"
                Whitespace " "
                Operator "->"
                Whitespace " "
                StringStart "\""
                StringFragment "missing"
                StringEnd "\""
            ] "lexer should keep the significant token structure for common F# syntax"

        testCase "handles records, array brackets, and numeric literals" <| fun _ ->
            let source = "type Shape = | Circle of float | Point\nlet sample = {| Count = 0x2Au; Values = [| 1; 2.5 |] |}"
            let tokens = tokenise source

            Expect.equal tokens [
                Identifier "type"
                Whitespace " "
                Identifier "Shape"
                Whitespace " "
                Operator "="
                Whitespace " "
                Operator "|"
                Whitespace " "
                Identifier "Circle"
                Whitespace " "
                Identifier "of"
                Whitespace " "
                Identifier "float"
                Whitespace " "
                Operator "|"
                Whitespace " "
                Identifier "Point"
                Newline
                Identifier "let"
                Whitespace " "
                Identifier "sample"
                Whitespace " "
                Operator "="
                Whitespace " "
                Bracket "{|"
                Whitespace " "
                Identifier "Count"
                Whitespace " "
                Operator "="
                Whitespace " "
                NumberLit "0x2Au"
                Operator ";"
                Whitespace " "
                Identifier "Values"
                Whitespace " "
                Operator "="
                Whitespace " "
                Bracket "[|"
                Whitespace " "
                NumberLit "1"
                Operator ";"
                Whitespace " "
                NumberLit "2.5"
                Whitespace " "
                Bracket "|]"
                Whitespace " "
                Bracket "|}"
            ] "lexer behaviour on representative F# fragments should stay stable"
    ]

[<Tests>]
let elaborateContextTests =
    testList "Classifier.elaborateContext F# fragments" [
        testCase "learns type names, a simple union case, and active pattern names" <| fun _ ->
            let source = "type Shape = Circle of float\nlet (|Even|Odd|) value = if value % 2 = 0 then Even else Odd"
            let ctx = source |> tokenise |> fun tokens -> elaborateContext tokens Context.empty

            Expect.isTrue (ctx.NominalNames.Contains "Shape") "type name should be added to nominal context"
            Expect.isTrue (ctx.NominalNames.Contains "Circle") "single-case union form should be added to nominal context"
            Expect.isTrue (ctx.ActivePatterns.Contains "Even") "active pattern case should be added to active pattern context"
            Expect.isTrue (ctx.ActivePatterns.Contains "Odd") "second active pattern case should be added to active pattern context"

        testCase "learns later union cases even when earlier cases have named fields" <| fun _ ->
            let source = "type Shape = Circle of radius: float | Rectangle of width: float * height: float"
            let ctx = source |> tokenise |> fun tokens -> elaborateContext tokens Context.empty

            Expect.isTrue (ctx.NominalNames.Contains "Circle") "the first union case should be added to nominal context"
            Expect.isTrue (ctx.NominalNames.Contains "Rectangle") "later union cases should still be discovered after named fields"

        testCase "uses elaborated context from a prelude to recognise later fragments" <| fun _ ->
            let prelude = "type Shape = Circle of float\nlet (|Metric|Imperial|) unitName = failwith unitName"
            let fragment = "let classify shape unitName = match shape, unitName with | Circle, Metric -> 1 | _, Imperial -> 2"
            let ctx = prelude |> tokenise |> fun tokens -> elaborateContext tokens Context.empty
            let classes = fragment |> tokenise |> classify ctx |> classifications

            Expect.contains classes "ClsTypeOrCase:Identifier \"Circle\"" "union case from elaborated context should classify as nominal"
            Expect.contains classes "ClsTypeOrCase:Identifier \"Metric\"" "active pattern names from context should be recognised"
            Expect.contains classes "ClsTypeOrCase:Identifier \"Imperial\"" "all active pattern cases should carry through"
    ]

[<Tests>]
let classifierTests =
    testList "Classifier.classify with elaborateContext" [
        testCase "classifies enhanced-context fragments consistently" <| fun _ ->
            let prelude = "type Shape = Circle of float\nlet (|Even|Odd|) value = if value % 2 = 0 then Even else Odd"
            let fragment = "match shape, value with | Circle, Even -> printfn $\"{value}\" // ok\n| _, Odd -> \"done\""
            let ctx = prelude |> tokenise |> fun tokens -> elaborateContext tokens Context.empty
            let pairs = fragment |> tokenise |> classify ctx
            let classes = classifications pairs

            Expect.contains classes "ClsKeyword:Identifier \"match\"" "keywords should remain keywords"
            Expect.contains classes "ClsTypeOrCase:Identifier \"Circle\"" "union case from elaborated context should be classified as nominal"
            Expect.contains classes "ClsTypeOrCase:Identifier \"Even\"" "active pattern case should be classified as nominal"
            Expect.contains classes "ClsTypeOrCase:Identifier \"Odd\"" "second active pattern case should be classified as nominal"
            Expect.isTrue (List.contains (ClsString, StringStart "$\"") pairs) "string delimiters should classify as string"
            Expect.contains classes "ClsDefault:InterpolationStart" "interpolation boundaries should stay default"
            Expect.contains classes "ClsDefault:Identifier \"value\"" "identifiers inside interpolations should be classified normally"
            Expect.contains classes "ClsComment:Comment \"// ok\"" "comments should classify as comments"
            Expect.contains classes "ClsString:StringFragment \"done\"" "string content should classify as string"
    ]