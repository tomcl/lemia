module DeckQualityDetectTests

open System.IO
open BuildTypes
open Expecto
open TestHelpers
open DeckQualityDetect

[<Tests>]
let deckQualityDetectTests =
    testList "DeckQualityDetect.checkAndResolveOutputSlideMetadata" [
        testCase "throws a hard error when the last logical slide overflows into an extra output slide" <| fun _ ->
            withTempDir "deck-quality-extra-slide" (fun root ->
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
                                        Layout = OneColumn (OtherContent []) } ] } }

                let state = postProcessState unzipDir parseOutput
                let message =
                    try
                        checkAndResolveOutputSlideMetadata (Some "lectures/topic/lecture.md") state |> ignore
                        failtest "expected a hard overflow error"
                    with ex ->
                        ex.Message

                Expect.stringContains message "slide content overflow" "the failure should report slide overflow"
            )
    ]
