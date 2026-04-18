module DefaultParameters

open BuildTypes

let defaultFontSize = 22

let fontSizeDownscale = 0.9

let mermaidMinScaledFont = 12
let mermaidMaxInputFont = 50

let fontSizeDecrement (fs: int) = (float fs*fontSizeDownscale) |> int

let deckDefaults : DeckMetaData =
    { Overrides = DeckMetaOverrides.empty
      Author = None
      Title = None
      Subtitle = None
      FooterText = ""
      GlobalTextFontSize = defaultFontSize
      GlobalTextSubListFontSize = fontSizeDecrement defaultFontSize
      GlobalTableFontSize = fontSizeDecrement (fontSizeDecrement defaultFontSize)
      GlobalMermaidFontSize = fontSizeDecrement defaultFontSize
      GlobalMermaidMinScaledFontSize = mermaidMinScaledFont
      GlobalMermaidMaxInputFontSize = mermaidMaxInputFont
      AutoCorrectWarnings = false }

let defaultMermaidFontSizePx = 16.0
