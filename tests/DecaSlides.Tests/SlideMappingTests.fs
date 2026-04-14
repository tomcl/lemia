module SlideMappingTests

open System.IO
open BuildTypes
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
                    { emptyPreprocessResult with
                        SlidePositions = [
                            1, { SectionslidesBefore = 0; TitleText = None }
                            2, { SectionslidesBefore = 1; TitleText = Some "Intro" }
                        ]
                        SlideMetadata = [
                            1, { SlideMetadata.empty with StartIndex = Some 3 }
                            2, { SlideMetadata.empty with Tree = Some { Index = Some 2; WidthPct = Some 40 } }
                        ] }

                let state = postProcessState unzipDir parseOutput

                match tryResolveOutputSlideMetadata state with
                | Ok resolved ->
                    Expect.equal (resolved.ParseOutput.SlideMetadata |> List.map fst) [ 1; 2 ] "logical slide metadata should resolve to output slide numbers"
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
                        SlidePositions = [
                            1, { SectionslidesBefore = 0; TitleText = Some "Intro" }
                        ]
                        SlideMetadata = [ 1, SlideMetadata.empty ] }

                let state = postProcessState unzipDir parseOutput

                match tryResolveOutputSlideMetadata state with
                | Error(Some 1, message) ->
                    Expect.stringContains message "Unexpected extra output slide" "extra trailing output slides should be treated as mapping errors"
                | other ->
                    failtestf "Expected an extra-slide mapping error, got %A" other
            )
    ]
