module DefaultParameters

open BuildTypes

let defaultFontSize = 20

let fontSizeDownscale = 0.9

let mermaidMinScaledFont = 12
let mermaidMaxInputFont = 50
let defaultTreeWidthPct = 33
let mermaidPositiveSizeErrorTolerance = 0.01
let mermaidLayoutType = "elk"

let fontSizeDecrement (fs: int) = (float fs*fontSizeDownscale) |> int

let deckDefaults : DeckMetaData =
    { Overrides = DeckMetaOverrides.empty
      SourceMdPath = None
      SlideNumberingStart = 1
      Author = None
      Title = None
      Subtitle = None
      FooterText = ""
      GlobalTextFontSize = defaultFontSize
      GlobalTextSubListFontSize = fontSizeDecrement defaultFontSize
      GlobalTableFontSize = 16
      GlobalMermaidFontSize = 20
      GlobalMermaidMinScaledFontSize = mermaidMinScaledFont
      GlobalMermaidMaxInputFontSize = mermaidMaxInputFont
      AutoCorrectWarnings = false }

let defaultMermaidFontSizePx = 20.0



let defaultRenderOptions: RenderOptions =
    { RenderSize = XYSize.toXYSize(3840.0, 216)
      WhiteThreshold = 250uy
      TrimPaddingPixels = 8 }

/// Default screen sizes in cm and resolution for calculating scaling factors in figure rendering.
let defaultScreenSizes : ScreenSizes = {
    ScreenSize = XYSize.toXYSize (25.4, 14.288)
    OneColHolderSize = XYSize.toXYSize (23.84, 9.43)
    TwoColHolderSize = XYSize.toXYSize (11.69, 9.43)
    ScreenPixelWidth = 2048
    }
