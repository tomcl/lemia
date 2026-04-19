module PreprocessTests

open System.IO
open BuildTypes
open Expecto
open MarkdownCreation
open Preprocess
open SlideSvg
open TestHelpers

[<Tests>]
let parseMetaLineTests =
    testList "Preprocess.parseMetaLine" [
        testCase "parses tree, sizing, and table-column metadata" <| fun _ ->
            let md = parseMetaLine "tree treeindex=2 treewidth=35 colwidth=45 table1col2=30 textfontsize=24 tablefontsize=18 mermaidfontsize=20 mermaidminfontsize=14 mermaidmaxfontsize=28 startindex=4"

            Expect.equal md.Tree (Some { Index = Some 2; WidthPct = Some 35 }) "tree metadata should be parsed"
            Expect.equal md.ColAdjustWidthPct (Some 45) "column width should be parsed"
            Expect.equal md.TextFontSize (Some 24) "text font size should be parsed"
            Expect.equal md.TableFontSize (Some 18) "table font size should be parsed"
            Expect.equal md.MermaidFontSize (Some 20) "mermaid font size should be parsed"
            Expect.equal md.MermaidMinFontSize (Some 14) "mermaid min font size should be parsed"
            Expect.equal md.MermaidMaxFontSize (Some 28) "mermaid max font size should be parsed"
            Expect.equal md.StartIndex (Some 4) "start index should be parsed"
            Expect.equal md.TableColAdjust [ { TableIndex = 1; ColIndex = 2; ColAdjust = 30 } ] "table column metadata should be parsed"

        testCase "rejects repeated metadata keys" <| fun _ ->
            Expect.throws
                (fun () -> parseMetaLine "tree tree treewidth=40" |> ignore)
                "repeated metadata keys should fail"
    ]

[<Tests>]
let deckMetadataTests =
    testList "BuildTypes.getMetadataForSlide" [
        testCase "overrides deck metadata with slide metadata when present" <| fun _ ->
            let slide =
                { SlideNumber = 2
                  SlideMeta =
                    Some
                        { SlideMeta.empty with
                            TextFontSize = Some 24
                            TableFontSize = Some 16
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
                            GlobalTableFontSize = 14
                            GlobalMermaidFontSize = 17
                            GlobalMermaidMinScaledFontSize = 10
                            GlobalMermaidMaxInputFontSize = 22 }
                    Slides = [ slide ] }

            let md = getMetadataForSlide deck 2

            Expect.equal md.GlobalTextFontSize 24 "slide text font size should override the deck default"
            Expect.equal md.GlobalTableFontSize 16 "slide table font size should override the deck default"
            Expect.equal md.GlobalMermaidFontSize 20 "slide mermaid font size should override the deck default"
            Expect.equal md.GlobalMermaidMinScaledFontSize 12 "slide mermaid min font size should override the deck default"
            Expect.equal md.GlobalMermaidMaxInputFontSize 28 "slide mermaid max font size should override the deck default"
            Expect.equal md.FooterText "Deck footer" "deck-only metadata should remain unchanged"
    ]

[<Tests>]
let preprocessMarkdownTests =
    testList "Preprocess.preprocessMarkdownWithMermaid" [
        testCase "collectMermaidBlocks is a separate explicit preprocessing stage" <| fun _ ->
            let src = "## Intro
```mermaid
graph TD
    A --> B
```"

            let parsed = parseMarkdown src
            let collected = collectMermaidBlocks parsed

            Expect.equal parsed.ParseOutput [
                MDHeader "## Intro"
                MermaidBlock { MermaidText = "```mermaid"; ScaleOpt = None; FontSizePxOpt = None }
                MDLine "graph TD"
                MDLine "    A --> B"
                MDLine "```"
            ] "raw parse should leave Mermaid fences expanded until the explicit collection stage"

            Expect.equal collected.ParseOutput [
                MDHeader "## Intro"
                MermaidBlock { MermaidText = "graph TD\n    A --> B"; ScaleOpt = None; FontSizePxOpt = None }
            ] "collectMermaidBlocks should collapse Mermaid fences into a single MermaidBlock"

        testCase "collectMermaidBlocks keeps explicit Mermaid font and scale attributes separate from the body" <| fun _ ->
            let src = "## Intro
```mermaid{fontSize=24 scale=1.25}
graph TD
    A --> B
```"

            let collected = parseMarkdown src |> collectMermaidBlocks

            Expect.equal collected.ParseOutput [
                MDHeader "## Intro"
                MermaidBlock { MermaidText = "graph TD\n    A --> B"; ScaleOpt = Some 1.25; FontSizePxOpt = Some 24 }
            ] "Mermaid fence attributes should be preserved for later path-2 rendering rather than being injected into the parsed body"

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
textfontsize: 26
tablefontsize: 18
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

                let result = preprocessMarkdown (fun _ _ -> ()) "mmdc" mermaidPaths mdPath
                let introSlide = result.Deck.Slides |> List.find (fun slide -> slide.SlideNumber = 2)
                let slidePositions = result.Deck |> deckSlidePositionsMap |> Map.toList

                Expect.equal result.Deck.DeckMeta.FooterText "Week 1" "footer should come from YAML"
                Expect.equal result.Deck.DeckMeta.AutoCorrectWarnings true "autocorrectwarnings should be parsed"
                Expect.equal result.Deck.DeckMeta.GlobalTextFontSize 26 "textfontsize should be parsed"
                Expect.equal result.Deck.DeckMeta.GlobalTableFontSize 18 "tablefontsize should be parsed"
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
                Expect.equal (introSlide.SlideMeta |> Option.bind _.Tree) (Some { Index = Some 2; WidthPct = Some 40 }) "slide metadata should keep tree settings"
                Expect.equal (introSlide.SlideMeta |> Option.bind _.MermaidFontSize) None "slide mermaid font size should default to none when not specified"
                Expect.equal introSlide.SlideInfo.ParagraphVSpace [
                    { BoundaryIndex = 1; Region = Sole; LineUnits = 0.5m }
                ] "paragraph spacing markers should become slide metadata"
                Expect.equal (getYamlTreeDir mdPath) (Some "customTreeDir") "treeDir should be available from YAML")

        testCase "exposes pass1 and pass2 markdown for comparison" <| fun _ ->
            withTempDir "preprocess-passes" (fun root ->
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
---
# Section
## Intro
First paragraph."

                let mermaidPaths: MermaidAssetPaths =
                    { AssetDir = assetDir
                      SharedAssetDir = Some sharedAssetDir
                      AssetCacheDir = paths.AssetCacheDir }

                let result = preprocessMarkdown (fun _ _ -> ()) "mmdc" mermaidPaths mdPath
                let outputDir = Path.Combine(root, "compare")
                let comparison = compareMarkdownPaths (fun _ _ -> ()) "mmdc" mermaidPaths mdPath outputDir

                Expect.equal comparison.Path2Markdown result.Markdown "comparison helper should expose the active pass2 markdown"
                Expect.stringContains comparison.Path2Markdown "## Intro" "pass2 should render slide headings from the Deck"
                Expect.isGreaterThan comparison.Path2Markdown.Length 0 "pass2 markdown should not be empty"
                Expect.isTrue (File.Exists comparison.Pass1Path) "pass1 markdown should be saved for inspection"
                Expect.isTrue (File.Exists comparison.Pass2Path) "pass2 markdown should be saved for inspection"
                Expect.isTrue (File.Exists comparison.SummaryPath) "comparison summary should be saved for inspection")

        testCase "pass2 rewrites markdown image references to absolute asset paths" <| fun _ ->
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

                let result = preprocessMarkdown (fun _ _ -> ()) "mmdc" mermaidPaths mdPath
                let expectedPath = Path.GetFullPath(imagePath).Replace('\\', '/')

                Expect.stringContains result.Markdown expectedPath "pass2 should rewrite markdown image references to absolute asset paths")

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
                      DeckMeta = None }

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

                let result = preprocessMarkdown run "mmdc" mermaidPaths mdPath

                Expect.equal runCount 1 "pre-caching plus markdown generation should reuse the same cached Mermaid SVG"
                Expect.isTrue (seenArgs |> List.forall (fun args -> not (args.Contains "-w ") && not (args.Contains "-H "))) "path-2 Mermaid SVG renders should not pass geometry to Mermaid CLI"
                Expect.stringContains result.Markdown "_font=16_scale=" "the final markdown should link to the cached SVG variant")
    ]

[<Tests>]
let pandocMarkdownTests =
    testList "MarkdownCreation.parseOutputToPandocMarkdown" [
        testCase "vspace blank lines use the effective slide text size" <| fun _ ->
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

            let rendered = parseOutputToPandocMarkdown None None deck None NoMermaidGeometry 1 (VSpace(1m, false))

            Expect.equal rendered [ ""; "" ] "slide-level text size should control blank-line expansion for vspace"
    ]
