module Program

open Expecto

[<EntryPoint>]
let main argv =
    testList "DecaSlides.Tests" [
        PreprocessTests.parseMetaLineTests
        PreprocessTests.deckMetadataTests
        PreprocessTests.preprocessMarkdownTests
        PathLogicTests.pathLogicTests
        SlideMappingTests.slideMappingTests
        DeckQualityDetectTests.deckQualityDetectTests
        DecaSlides.Tests.HandleCodeBlocksTests.handleCodeBlocksTests
        DecaSlides.Tests.TextPlaceholderMeasurementTests.textPlaceholderMeasurementTests
        DecaSlides.Tests.SyntaxClassifierTests.lexerRoundTripTests
        DecaSlides.Tests.SyntaxClassifierTests.lexerFragmentTests
        DecaSlides.Tests.SyntaxClassifierTests.elaborateContextTests
        DecaSlides.Tests.SyntaxClassifierTests.classifierTests
        TreePictureTests.treePictureTests
        DeckCompareTests.identityTests
        DeckCompareTests.compareTests
    ]
    |> runTestsWithCLIArgs [] argv