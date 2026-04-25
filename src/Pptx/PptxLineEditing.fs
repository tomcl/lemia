module PptxLineEditing

open BuildTypes

let applyAllParagraphSpacingInPlace (_pptxPath: string) (state: PresentationPostProcessState) =
    state
