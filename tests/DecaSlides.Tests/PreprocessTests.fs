module PreprocessTests

open System.IO
open AutosizeMermaid
open AppHelpers
open AppTypes
open SvgCache
open Expecto
open OtherLanguageClassify
open MarkdownCreation
open Preprocess
open SlideSvg
open TestHelpers

[<Tests>]
let parseMetaLineTests =
    testList "Preprocess.parseMetaLine" [
        testCase "parses tree, sizing, and table-column metadata" <| fun _ ->
            let md = parseMetaLine "tree treeindex=2 treewidth=35 colwidth=45 table1width=80 table1col2=30 textfontsize=24 codefontsize=15 fontadjust=5 fontadjustlhs=-8 fontadjustrhs=4 tablefontsize=18 captionfontsize=13 lineheight=0.9 paragraphspace=0.35 mermaidfontsize=20 mermaidminfontsize=14 mermaidmaxfontsize=28 startindex=4"

            Expect.equal md.Tree (Some { Index = Some 2; WidthPct = Some 35; Picture = None; CropPct = None }) "tree metadata should be parsed"
            Expect.equal md.ColAdjustWidthPct (Some 45) "column width should be parsed"
            Expect.equal md.TextFontSize (Some 24) "text font size should be parsed"
            Expect.equal md.CodeFontSize (Some 15) "code font size should be parsed"
            Expect.equal md.FontAdjustPct (Some 5) "font adjust should be parsed"
            Expect.equal md.FontAdjustLHSPct (Some -8) "lhs font adjust should be parsed"
            Expect.equal md.FontAdjustRHSPct (Some 4) "rhs font adjust should be parsed"
            Expect.equal md.TableFontSize (Some 18) "table font size should be parsed"
            Expect.equal md.CaptionFontSize (Some 13) "caption font size should be parsed"
            Expect.equal md.LineHeight (Some 0.9) "line height should be parsed"
            Expect.equal md.ParagraphSpace (Some 0.35) "paragraph spacing should be parsed"
            Expect.equal md.MermaidFontSize (Some 20) "mermaid font size should be parsed"
            Expect.equal md.MermaidMinFontSize (Some 14) "mermaid min font size should be parsed"
            Expect.equal md.MermaidMaxFontSize (Some 28) "mermaid max font size should be parsed"
            Expect.equal md.StartIndex (Some 4) "start index should be parsed"
            Expect.equal md.TableWidthAdjust [ { TableIndex = 1; WidthAdjust = 80 } ] "table width metadata should be parsed"
            Expect.equal md.TableColAdjust [ { TableIndex = 1; ColIndex = 2; ColAdjust = 30 } ] "table column metadata should be parsed"

        testCase "rejects repeated metadata keys" <| fun _ ->
            Expect.throws
                (fun () -> parseMetaLine "tree tree treewidth=40" |> ignore)
                "repeated metadata keys should fail"

        testCase "parses lhsbig and rhsbig as boolean flags" <| fun _ ->
            let lhs = parseMetaLine "lhsbig"
            Expect.isTrue lhs.LhsBig "lhsbig should set LhsBig"
            Expect.isFalse lhs.RhsBig "lhsbig alone should not set RhsBig"

            let rhs = parseMetaLine "rhsbig"
            Expect.isTrue rhs.RhsBig "rhsbig should set RhsBig"
            Expect.isFalse rhs.LhsBig "rhsbig alone should not set LhsBig"

        testCase "parses nopublish with other metadata, and rejects a misspelling" <| fun _ ->
            let md = parseMetaLine "nopublish colwidth=45"
            Expect.isTrue md.NoPublish "nopublish should set NoPublish"
            Expect.equal md.ColAdjustWidthPct (Some 45) "other metadata should still be parsed"
            Expect.isFalse (parseMetaLine "colwidth=45").NoPublish "slides are published by default"
            Expect.throws (fun () -> parseMetaLine "nopublsh" |> ignore) "a misspelt tag must not be ignored"

        testCase "rejects lhsbig and rhsbig together" <| fun _ ->
            Expect.throws
                (fun () -> parseMetaLine "lhsbig rhsbig" |> ignore)
                "specifying both lhsbig and rhsbig should fail"
    ]

[<Tests>]
let deckMetadataTests =
    testList "AppHelpers.getMetadataForSlide" [
        testCase "overrides deck metadata with slide metadata when present" <| fun _ ->
            let slide =
                { SlideNumber = 2
                  SlideMeta =
                    Some
                        { SlideMeta.empty with
                            TextFontSize = Some 24
                            CodeFontSize = Some 15
                            TableFontSize = Some 16
                            LineHeight = Some 1.1
                            ParagraphSpace = Some 0.5
                            MermaidFontSize = Some 20
                            MermaidMinFontSize = Some 12
                            MermaidMaxFontSize = Some 28 }
                  SlideInfo = SlideInfo.empty
                  SlideTitle = Some "Intro"
                  Layout = OneColumn (TextHolder []) }

            let deck =
                { emptyPreprocessResult.Deck with
                    DeckMeta =
                        { emptyPreprocessResult.Deck.DeckMeta with
                            FooterText = "Deck footer"
                            GlobalTextFontSize = 18
                            GlobalCodeFontSize = 14
                            GlobalTableFontSize = 14
                            GlobalTextLineHeight = 0.9
                            GlobalTextParagraphSpacing = 0.35
                            GlobalMermaidFontSize = 17
                            GlobalMermaidMinScaledFontSize = 10
                            GlobalMermaidMaxInputFontSize = 22 }
                    Slides = [ slide ] }

            let md = getMetadataForSlide deck 2

            Expect.equal md.GlobalTextFontSize 24 "slide text font size should override the deck default"
            Expect.equal md.GlobalCodeFontSize 15 "slide code font size should override the deck default"
            Expect.equal md.GlobalTableFontSize 16 "slide table font size should override the deck default"
            Expect.equal md.GlobalTextLineHeight 1.1 "slide line height should override the deck default"
            Expect.equal md.GlobalTextParagraphSpacing 0.5 "slide paragraph spacing should override the deck default"
            Expect.equal md.GlobalMermaidFontSize 20 "slide mermaid font size should override the deck default"
            Expect.equal md.GlobalMermaidMinScaledFontSize 12 "slide mermaid min font size should override the deck default"
            Expect.equal md.GlobalMermaidMaxInputFontSize 28 "slide mermaid max font size should override the deck default"
            Expect.equal md.FooterText "Deck footer" "deck-only metadata should remain unchanged"
    ]

[<Tests>]
let preprocessMarkdownTests =
    testList "Preprocess.preprocessMarkdownWithMermaid" [
        testCase "collectBlocks is a separate explicit preprocessing stage for mermaid fences" <| fun _ ->
            let src = "## Intro
```mermaid
graph TD
    A --> B
```"

            let parsed = parseMarkdown src
            let collected = collectBlocks parsed

            Expect.equal parsed [
                MDHeader "## Intro"
                MermaidBlock { MermaidText = "```mermaid"; ScaleOpt = None; FontSizePxOpt = None }
                MDLine "graph TD"
                MDLine "    A --> B"
                MDLine "```"
            ] "raw parse should leave Mermaid fences expanded until the explicit collection stage"

            Expect.equal collected [
                MDHeader "## Intro"
                MermaidBlock { MermaidText = "graph TD\n    A --> B"; ScaleOpt = None; FontSizePxOpt = None }
            ] "collectBlocks should collapse Mermaid fences into a single MermaidBlock"

        testCase "collectBlocks keeps explicit Mermaid font and scale attributes separate from the body" <| fun _ ->
            let src = "## Intro
```mermaid{fontSize=24 scale=1.25}
graph TD
    A --> B
```"

            let collected = parseMarkdown src |> collectBlocks

            Expect.equal collected [
                MDHeader "## Intro"
                MermaidBlock { MermaidText = "graph TD\n    A --> B"; ScaleOpt = Some 1.25; FontSizePxOpt = Some 24 }
            ] "Mermaid fence attributes should be preserved for later rendering rather than being injected into the parsed body"

        testCase "collectBlocks collapses generic fenced code into CodeBlock values" <| fun _ ->
            let src = "## Intro
```
let x = 1
printfn \"%d\" x
```"

            let parsed = parseMarkdown src
            let collected = collectBlocks parsed

            Expect.equal parsed [
                MDHeader "## Intro"
                CodeBlock ("", [])
                MDLine "let x = 1"
                MDLine "printfn \"%d\" x"
                MDLine "```"
            ] "raw parse should leave generic code fences expanded until the explicit collection stage"

            Expect.equal collected [
                MDHeader "## Intro"
                CodeBlock ("", [ "let x = 1"; "printfn \"%d\" x" ])
            ] "collectBlocks should collapse generic fenced code into a CodeBlock"

        testCase "collectBlocks preserves generic code fence suffix for pandoc" <| fun _ ->
            let src = "## Intro
```fsharp
let x = 1
```"

            let parsed = parseMarkdown src
            let collected = collectBlocks parsed

            Expect.equal parsed [
                MDHeader "## Intro"
                CodeBlock ("fsharp", [])
                MDLine "let x = 1"
                MDLine "```"
            ] "raw parse should preserve the opening fence suffix"

            Expect.equal collected [
                MDHeader "## Intro"
                CodeBlock ("fsharp", [ "let x = 1" ])
            ] "collectBlocks should preserve the opening fence suffix for markdown recreation"

        testCase "preprocessMarkdown replaces F# code fences with deterministic placeholders" <| fun _ ->
            withTempDir "preprocess-fsharp-code" (fun root ->
                let paths = presentationPaths root
                let mdPath = Path.Combine(paths.LecturesDir, "topic", "lecture.md")
                let assetDir = Path.Combine(paths.AssetsDir, "topic", "lecture_")
                let sharedAssetDir = Path.Combine(paths.AssetsDir, "topic")

                Directory.CreateDirectory assetDir |> ignore
                Directory.CreateDirectory sharedAssetDir |> ignore

                writeAllText mdPath "## Intro
```fsharp
let x = 1
printfn \"%d\" x
```

```ocaml
print_endline \"leave me alone\"
```"

                let mermaidPaths: MermaidAssetPaths =
                    { AssetDir = assetDir
                      SharedAssetDir = Some sharedAssetDir
                      AssetCacheDir = paths.AssetCacheDir }

                let result = preprocessMarkdown (fun _ _ -> ()) "mmdc" mermaidPaths None mdPath
                let expectedPlaceholder = codeBlockPlaceholderText "fsharp" [ "let x = 1"; "printfn \"%d\" x" ]

                Expect.equal expectedPlaceholder.IsSome true "supported F# code fences should produce placeholders"
                Expect.stringContains result.Markdown expectedPlaceholder.Value "rendered markdown should contain the F# code placeholder"
                Expect.stringContains result.Markdown "```ocaml" "unsupported code fences should remain fenced markdown"
                Expect.stringContains result.Markdown "print_endline \"leave me alone\"" "unsupported code block content should be preserved")

        testCase "F# fence detection accepts Pandoc-style suffix variants" <| fun _ ->
            let codeLines = [ "let value = 42" ]

            Expect.isSome (codeBlockPlaceholderText "fsharp" codeLines) "plain fsharp fences should be supported"
            Expect.isSome (codeBlockPlaceholderText "FSharp" codeLines) "language matching should be case-insensitive"
            Expect.isSome (codeBlockPlaceholderText "csharp" codeLines) "handled non-F# languages should also use placeholders"
            Expect.equal (codeBlockPlaceholderText "{.fsharp .numberLines}" codeLines) None "Pandoc attribute fences should not be treated as the language name"
            Expect.equal (codeBlockPlaceholderText " {.FSharp .foo}" codeLines) None "only the direct suffix after the opening fence should count as the language"
            Expect.equal (codeBlockPlaceholderText "{#sample .fsharp}" codeLines) None "attribute lists containing fsharp should be ignored"
            Expect.equal (codeBlockPlaceholderText "ocaml" codeLines) None "other languages should still be ignored"

        testCase "OtherLanguageClassify exposes the shared handled-language decision" <| fun _ ->
            Expect.equal (tryGetHandledLanguage "csharp") (Some "csharp") "canonical handled-language ids should come from the repo manifest"
            Expect.equal (tryGetHandledLanguage "js") (Some "javascript") "built-in aliases should be honored"
            Expect.equal (tryGetHandledLanguage "fsharp") None "F# should remain handled by the custom classifier path"
            Expect.equal (isHandledLanguage "python") true "built-in supported languages should be reported as handled"
            Expect.equal (isHandledLanguage "ocaml") false "unsupported languages should not be reported as handled"

        testCase "reads YAML settings and slide metadata without external tools" <| fun _ ->
            withTempDir "preprocess" (fun root ->
                let paths = presentationPaths root
                let mdPath = Path.Combine(paths.LecturesDir, "topic", "lecture.md")
                let assetDir = Path.Combine(paths.AssetsDir, "topic", "lecture_")
                let sharedAssetDir = Path.Combine(paths.AssetsDir, "topic")

                Directory.CreateDirectory assetDir |> ignore
                Directory.CreateDirectory sharedAssetDir |> ignore

                writeAllText mdPath "---
title: Week 1 lecture
footer: Week 1
autocorrectwarnings: yes
autosize: false
textfontsize: 26
codefontsize: 17
tablefontsize: 18
captionfontsize: 13
lineheight: 1.1
paragraphspace: 0.5
mermaidfontsize: 20
mermaidminfontsize: 14
mermaidmaxfontsize: 24
treedir: customTreeDir
---
# Section
## Intro
First paragraph.

@@0.5

Second paragraph.
<!-- tree treeindex=2 treewidth=40 -->"

                let mermaidPaths: MermaidAssetPaths =
                    { AssetDir = assetDir
                      SharedAssetDir = Some sharedAssetDir
                      AssetCacheDir = paths.AssetCacheDir }

                let result = preprocessMarkdown (fun _ _ -> ()) "mmdc" mermaidPaths None mdPath
                let introSlide = result.Deck.Slides |> List.find (fun slide -> slide.SlideNumber = 2)
                let slidePositions = result.Deck |> deckSlidePositionsMap |> Map.toList

                Expect.equal result.Deck.DeckMeta.FooterText "Week 1" "footer should come from YAML"
                Expect.equal result.Deck.DeckMeta.AutoCorrectWarnings true "autocorrectwarnings should be parsed"
                Expect.equal result.Deck.DeckMeta.AutosizeEnabled false "autosize should be parsed"
                Expect.equal result.Deck.DeckMeta.GlobalTextFontSize 26 "textfontsize should be parsed"
                Expect.equal result.Deck.DeckMeta.GlobalCodeFontSize 17 "codefontsize should be parsed"
                Expect.equal result.Deck.DeckMeta.GlobalTableFontSize 18 "tablefontsize should be parsed"
                Expect.equal result.Deck.DeckMeta.GlobalCaptionFontSize 13 "captionfontsize should be parsed"
                Expect.equal result.Deck.DeckMeta.GlobalTextLineHeight 1.1 "lineheight should be parsed"
                Expect.equal result.Deck.DeckMeta.GlobalTextParagraphSpacing 0.5 "paragraphspace should be parsed"
                Expect.equal result.Deck.DeckMeta.GlobalMermaidFontSize 20 "mermaidfontsize should be parsed"
                Expect.equal result.Deck.DeckMeta.GlobalMermaidMinScaledFontSize 14 "mermaidminfontsize should be parsed"
                Expect.equal result.Deck.DeckMeta.GlobalMermaidMaxInputFontSize 24 "mermaidmaxfontsize should be parsed"
                Expect.equal slidePositions [
                    1, { SectionslidesBefore = 0; TitleText = None }
                    2, { SectionslidesBefore = 1; TitleText = Some "Intro" }
                ] "section and titled slides should be tracked"
                Expect.isTrue result.Deck.HasTitleSlide "YAML front matter should mark the deck as having a title slide"
                Expect.equal result.Deck.DeckMeta.Title (Some "Week 1 lecture") "deck metadata should resolve the title from YAML"
                Expect.equal (result.Deck.Slides |> List.length) 2 "deck should contain the logical slides from markdown headers"
                Expect.equal (introSlide.SlideMeta |> Option.bind _.Tree) (Some { Index = Some 2; WidthPct = Some 40; Picture = None; CropPct = None }) "slide metadata should keep tree settings"
                Expect.equal (introSlide.SlideMeta |> Option.bind _.MermaidFontSize) None "slide mermaid font size should default to none when not specified"
                let introContent =
                    match introSlide.Layout with
                    | OneColumn (TextHolder items) -> items
                    | layout -> failtestf "expected one-column text layout but got %A" layout

                match introContent |> List.tryFind (function | VSpace _ -> true | _ -> false) with
                | Some (VSpace(lineUnits, markerText)) ->
                    Expect.equal lineUnits 0.5m "paragraph spacing marker should preserve its authored size in placeholder content"
                    Expect.isTrue (System.String.IsNullOrWhiteSpace markerText |> not) "paragraph spacing marker should carry an explicit marker text for Pandoc round-tripping"
                | _ ->
                    failtest "expected placeholder content to retain one explicit vspace marker"
                Expect.equal (getYamlTreeDir mdPath) (Some "customTreeDir") "treeDir should be available from YAML")

        testCase "rendered markdown rewrites image references to absolute asset paths" <| fun _ ->
            withTempDir "preprocess-images" (fun root ->
                let paths = presentationPaths root
                let mdPath = Path.Combine(paths.LecturesDir, "topic", "lecture.md")
                let assetDir = Path.Combine(paths.AssetsDir, "topic", "lecture_")
                let sharedAssetDir = Path.Combine(paths.AssetsDir, "topic")
                let imagePath = Path.Combine(assetDir, "figure.png")

                Directory.CreateDirectory assetDir |> ignore
                Directory.CreateDirectory sharedAssetDir |> ignore
                File.WriteAllBytes(imagePath, [||])

                writeAllText mdPath "## Intro
![](figure.png)"

                let mermaidPaths: MermaidAssetPaths =
                    { AssetDir = assetDir
                      SharedAssetDir = Some sharedAssetDir
                      AssetCacheDir = paths.AssetCacheDir }

                let result = preprocessMarkdown (fun _ _ -> ()) "mmdc" mermaidPaths None mdPath
                let expectedPath = Path.GetFullPath(imagePath).Replace('\\', '/')

                Expect.stringContains result.Markdown expectedPath "rendered markdown should rewrite image references to absolute asset paths")

        testCase "addSVGToCacheIfNeeded includes font and scale in the cache filename and requests svg output" <| fun _ ->
            withTempDir "mermaid-cache-key" (fun root ->
                let cacheDir = Path.Combine(root, "assetCache")
                let mutable seenArgs = ""
                let mutable seenMmd = ""

                let info : MermaidMarkdownInfo =
                    { RunMermaid = fun (_: string) (args: string) ->
                        seenArgs <- args

                        let parts = args.Split('"')
                        let mmdPath = parts.[1]
                        let svgPath = parts.[3]
                        seenMmd <- File.ReadAllText mmdPath
                        Directory.CreateDirectory(Path.GetDirectoryName svgPath) |> ignore
                        writeAllText svgPath "<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"2048\" height=\"1024\" viewBox=\"0 0 2048 1024\"></svg>"
                      MermaidCmd = "mmdc"
                      MermaidCacheDir = cacheDir
                      LectureName = Some "lecture1"
                      DeckMeta = None
                      TemplateLayoutGeometry = None }

                let svgPath = addSVGToCacheIfNeeded info "graph TD\nA --> B" 40 1.00 1.00

                Expect.stringContains (Path.GetFileName svgPath) "_font=40_scale=1.00x1.00.svg" "cache filename should expose the render parameters"
                Expect.stringContains seenArgs "-e svg" "Mermaid renders should use svg output"
                Expect.isFalse (seenArgs.Contains "-s ") "Mermaid renders should not use the old PNG scale flag"
                Expect.isFalse (seenArgs.Contains "-w ") "geometry width should not be passed to Mermaid CLI"
                Expect.isFalse (seenArgs.Contains "-H ") "geometry height should not be passed to Mermaid CLI"
                Expect.stringContains seenMmd "layout: elk" "Mermaid front matter should request ELK layout"
                Expect.stringContains seenMmd "fontSize: 40px" "Mermaid front matter should carry the chosen font size"
                Expect.stringContains seenMmd "useMaxWidth: false" "Mermaid front matter should disable useMaxWidth"
                Expect.isFalse (seenMmd.Contains "padding:") "Mermaid front matter should not carry padding anymore")

        testCase "svgScale pads the svg viewport without scaling inner content" <| fun _ ->
            let scaled = svgScale "<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"200\" height=\"100\" viewBox=\"0 0 200 100\"><rect x=\"0\" y=\"0\" width=\"200\" height=\"100\"/></svg>" 1.50
            let size = svgViewportSize scaled

            Expect.equal size (XYSize.toXYSize(300.0, 150.0)) "scaling should enlarge the outer svg viewport"
            Expect.stringContains scaled "viewBox=\"-50 -25 300 150\"" "scaled SVG should pad symmetrically around the original content"

        testCase "preprocessMarkdown caches one-column Mermaid slides as svg and links the final svg" <| fun _ ->
            withTempDir "mermaid-layout" (fun root ->
                let paths = presentationPaths root
                let mdPath = Path.Combine(paths.LecturesDir, "topic", "lecture.md")
                let assetDir = Path.Combine(paths.AssetsDir, "topic", "lecture_")
                let sharedAssetDir = Path.Combine(paths.AssetsDir, "topic")
                let mutable runCount = 0
                let mutable seenArgs = []

                Directory.CreateDirectory assetDir |> ignore
                Directory.CreateDirectory sharedAssetDir |> ignore

                writeAllText mdPath "## Intro
```mermaid
graph TD
    A --> B
```"

                let mermaidPaths: MermaidAssetPaths =
                    { AssetDir = assetDir
                      SharedAssetDir = Some sharedAssetDir
                      AssetCacheDir = paths.AssetCacheDir }

                let run (_: string) (args: string) =
                    runCount <- runCount + 1
                    seenArgs <- args :: seenArgs

                    let parts = args.Split('"')
                    let svgPath = parts.[3]
                    Directory.CreateDirectory(Path.GetDirectoryName svgPath) |> ignore
                    writeAllText svgPath "<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"1922\" height=\"760\" viewBox=\"0 0 1922 760\"></svg>"

                let result = preprocessMarkdown run "mmdc" mermaidPaths None mdPath

                Expect.equal runCount 2 "pre-caching plus markdown generation should render the raw Mermaid SVG once and one final cached SVG variant"
                Expect.isTrue (seenArgs |> List.forall (fun args -> not (args.Contains "-w ") && not (args.Contains "-H "))) "Mermaid SVG renders should not pass geometry to Mermaid CLI"
                Expect.stringContains result.Markdown "lecture_1_" "the final markdown should link to the slide-prefixed cached SVG variant"
                Expect.stringContains result.Markdown "_font=" "the final markdown should include the cached Mermaid font size in the SVG variant name"
                Expect.stringContains result.Markdown "_scale=" "the final markdown should include the cached Mermaid scale in the SVG variant name")
    ]

[<Tests>]
let pandocMarkdownTests =
    testList "MarkdownCreation.parseOutputToPandocMarkdown" [
        testCase "vspace renders as a standalone marker paragraph for post-processing" <| fun _ ->
            let slide =
                { SlideNumber = 1
                  SlideMeta = Some { SlideMeta.empty with TextFontSize = Some 9 }
                  SlideInfo = SlideInfo.empty
                  SlideTitle = Some "Intro"
                  Layout = OneColumn (TextHolder []) }

            let deck =
                { emptyPreprocessResult.Deck with
                    DeckMeta = { emptyPreprocessResult.Deck.DeckMeta with GlobalTextFontSize = 18 }
                    Slides = [ slide ] }

            let rendered = parseOutputToPandocMarkdown ForPandoc None None deck None NoMermaidGeometry 1 (VSpace(1m, "LEMIA_VSPACE_marker"))

            Expect.equal rendered [ ""; "LEMIA_VSPACE_marker"; "" ] "vspace should become a standalone marker paragraph in Pandoc markdown so postprocessing can replace it exactly"

            let renderedKey = parseOutputToPandocMarkdown ForCacheKey None None deck None NoMermaidGeometry 1 (VSpace(1.5m, "LEMIA_VSPACE_marker"))

            Expect.equal renderedKey [ ""; "@@1.5"; "" ] "vspace should become a deterministic @@<n> token in cache-key markdown"
    ]
