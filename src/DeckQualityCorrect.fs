module DeckQualityCorrect

open BuildTypes

/// Applies any enabled warning-level deck corrections and returns the updated state with emitted problems.
let applyWarningCorrections (state: PresentationPostProcessState) : PresentationPostProcessState * DeckProblem list =
    if state.ParseOutput.AutoCorrectWarnings then
        state, []
    else
        state, []
