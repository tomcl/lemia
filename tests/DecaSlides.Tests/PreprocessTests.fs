module PreprocessTests

open System.IO
open BuildTypes
open Expecto
open Preprocess
open TestHelpers

[<Tests>]
let parseMetaLineTests =
    testList "Preprocess.parseMetaLine" [
        testCase "parses tree, sizing, and table-column metadata" <| fun _ ->
            let md = parseMetaLine "tree treeindex=2 treewidth=35 colwidth=45 table1col2=30 textfontsize=24 tablefontsize=18 startindex=4"

            Expect.equal md.Tree (Some { Index = Some 2; WidthPct = Some 35 }) "tree metadata should be parsed"
            Expect.equal md.ColAdjust (Some 45) "column width should be parsed"
            Expect.equal md.TextFontSize (Some 24) "text font size should be parsed"
            Expect.equal md.TableFontSize (Some 18) "table font size should be parsed"
            Expect.equal md.StartIndex (Some 4) "start index should be parsed"
            Expect.equal md.TableColAdjust [ { TableIndex = 1; ColIndex = 2; ColAdjust = 30 } ] "table column metadata should be parsed"

        testCase "rejects repeated metadata keys" <| fun _ ->
            Expect.throws
                (fun () -> parseMetaLine "tree tree treewidth=40" |> ignore)
                "repeated metadata keys should fail"
    ]

[<Tests>]
let preprocessMarkdownTests =
    testList "Preprocess.preprocessMarkdownWithMermaid" [
        testCase "reads YAML settings and slide metadata without external tools" <| fun _ ->
            withTempDir "preprocess" (fun root ->
                let paths = presentationPaths root
                let mdPath = Path.Combine(paths.LecturesDir, "topic", "lecture.md")
                let assetDir = Path.Combine(paths.AssetsDir, "topic", "lecture_")
                let sharedAssetDir = Path.Combine(paths.AssetsDir, "topic")

                Directory.CreateDirectory assetDir |> ignore
                Directory.CreateDirectory sharedAssetDir |> ignore

                writeAllText mdPath "---
footer: Week 1
autocorrectwarnings: yes
textfontsize: 26
tablefontsize: 18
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

                let result = preprocessMarkdownWithMermaid (fun _ _ -> ()) "mmdc" mermaidPaths mdPath
                let introMetadata = result.SlideMetadata |> List.find (fun (slide, _) -> slide = 2) |> snd

                Expect.equal result.FooterText (Some "Week 1") "footer should come from YAML"
                Expect.equal result.AutoCorrectWarnings true "autocorrectwarnings should be parsed"
                Expect.equal result.GlobalTextFontSize (Some 26) "textfontsize should be parsed"
                Expect.equal result.GlobalTableFontSize (Some 18) "tablefontsize should be parsed"
                Expect.equal result.SlidePositions [
                    1, { SectionslidesBefore = 0; TitleText = None }
                    2, { SectionslidesBefore = 1; TitleText = Some "Intro" }
                ] "section and titled slides should be tracked"
                Expect.equal introMetadata.Tree (Some { Index = Some 2; WidthPct = Some 40 }) "slide metadata should keep tree settings"
                Expect.equal introMetadata.ParagraphVSpace [
                    { BoundaryIndex = 1; Region = Sole; LineUnits = 0.5m }
                ] "paragraph spacing markers should become slide metadata"
                Expect.equal (getYamlTreeDir mdPath) (Some "customTreeDir") "treeDir should be available from YAML")
    ]
