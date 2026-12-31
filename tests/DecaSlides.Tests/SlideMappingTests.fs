module SlideMappingTests

open System.IO
open AppTypes
open Expecto
open TestHelpers
open TransformSlideHelpers
open DeckQualityDetect

[<Tests>]
let slideMappingTests =
    testList "TransformSlideHelpers.tryResolveOutputSlideMetadata" [
        testCase "maps section slides and titled slides onto output slide numbers" <| fun _ ->
            withTempDir "slide-map-ok" (fun root ->
                let unzipDir = Path.Combine(root, "deck")
                createSlideXml (Path.Combine(unzipDir, "ppt", "slides", "slide1.xml")) None
                createSlideXml (Path.Combine(unzipDir, "ppt", "slides", "slide2.xml")) (Some "Intro")

                let parseOutput =
                    let slide1Meta = { SlideMeta.empty with StartIndex = Some 3 }
                    let slide2Meta = { SlideMeta.empty with Tree = Some { Index = Some 2; WidthPct = Some 40; Picture = None; CropPct = None } }

                    { emptyPreprocessResult with
                        Deck =
                            { emptyPreprocessResult.Deck with
                                Slides =
                                    [ { SlideNumber = 1
                                        SlideTitle = None
                                        SlideMeta = Some slide1Meta
                                        SlideInfo = { SlideInfo.empty with SlidePosition = { SectionslidesBefore = 0; TitleText = None } }
                                        Layout = Section "Section" }
                                      { SlideNumber = 2
                                        SlideTitle = Some "Intro"
                                        SlideMeta = Some slide2Meta
                                        SlideInfo = { SlideInfo.empty with SlidePosition = { SectionslidesBefore = 1; TitleText = Some "Intro" } }
                                        Layout = OneColumn (OtherContent []) } ] }
                        ResolvedSlideData = [
                            1, { SlideMeta = Some slide1Meta; SlideInfo = { SlideInfo.empty with SlidePosition = { SectionslidesBefore = 0; TitleText = None } }; Layout = Section "Section" }
                            2, { SlideMeta = Some slide2Meta; SlideInfo = { SlideInfo.empty with SlidePosition = { SectionslidesBefore = 1; TitleText = Some "Intro" } }; Layout = OneColumn (OtherContent []) }
                        ] }

                let state = postProcessState unzipDir parseOutput

                match tryResolveOutputSlideMetadata state with
                | Ok resolved ->
                    Expect.equal (resolved.SourceData.ResolvedSlideData |> List.map fst) [ 1; 2 ] "logical slide metadata should resolve to output slide numbers"
                | Error other ->
                    failtestf "Expected successful slide mapping, got %A" other
            )

        testCase "fails when the last logical slide overflows into an extra output slide" <| fun _ ->
            withTempDir "slide-map-extra" (fun root ->
                let unzipDir = Path.Combine(root, "deck")
                createSlideXml (Path.Combine(unzipDir, "ppt", "slides", "slide1.xml")) (Some "Intro")
                createSlideXml (Path.Combine(unzipDir, "ppt", "slides", "slide2.xml")) (Some "Intro continued")

                let parseOutput =
                    { emptyPreprocessResult with
                        Deck =
                            { emptyPreprocessResult.Deck with
                                Slides =
                                    [ { SlideNumber = 1
                                        SlideTitle = Some "Intro"
                                        SlideMeta = None
                                        SlideInfo = { SlideInfo.empty with SlidePosition = { SectionslidesBefore = 0; TitleText = Some "Intro" } }
                                        Layout = OneColumn (OtherContent []) } ] }
                        ResolvedSlideData = [ 1, ResolvedOutputSlideData.empty ] }

                let state = postProcessState unzipDir parseOutput

                match tryResolveOutputSlideMetadata state with
                | Error(Some 1, message) ->
                    Expect.stringContains message "Unexpected extra output slide" "extra trailing output slides should be treated as mapping errors"
                | other ->
                    failtestf "Expected an extra-slide mapping error, got %A" other
            )
    ]
