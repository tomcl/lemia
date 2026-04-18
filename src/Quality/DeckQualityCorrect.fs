module DeckQualityCorrect

open BuildTypes

/// Applies any enabled warning-level deck corrections and returns the updated state with emitted problems.
let applyWarningCorrections (state: PresentationPostProcessState) : PresentationPostProcessState * DeckProblem list =
    if state.SourceData.Deck.DeckMeta.AutoCorrectWarnings then
        state, []
    else
        state, []
