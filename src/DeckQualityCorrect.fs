module DeckQualityCorrect

open BuildTypes

let applyWarningCorrections (state: PresentationPostProcessState) : PresentationPostProcessState * DeckProblem list =
    if state.ParseOutput.AutoCorrectWarnings then
        state, []
    else
        state, []
