module DefaultParameters

open BuildTypes

let defaultFontSize = 20

let fontSizeDownscale = 0.9

let defaultMermaidFontSizePx = 16
let mermaidMinScaledFont = 12
let mermaidMaxInputFont = int (1.6 * float defaultMermaidFontSizePx)
let defaultTreeWidthPct = 33
let mermaidPositiveSizeErrorTolerance = 0.01
let mermaidLayoutType = "elk"
let defaultMermaidWrappingWidth = 200.0
let dynamicWrappingIncreaseDivisor =  0.0
let mermaidSvgWrappedLineHeight = 1.20
let mermaidSvgWrappedBaselineOffset = 0.85
let mermaidEdgeLabelTextFill = "#707070"
let mermaidEdgeLabelBackgroundFill = "#d9d9d9"
let textPlaceholderAutosizeDecrementFactor = 0.95
let textPlaceholderAutosizeMinFontPts = 12.0
let textPlaceholderDefaultTopInsetEmu = 45720L
let textPlaceholderDefaultBottomInsetEmu = 45720L
let textPlaceholderDefaultParagraphSpacingPct = 20000
let textPlaceholderMathLineHeightFactor = 1.2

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
      GlobalMermaidFontSize = 14
      GlobalMermaidMinScaledFontSize = mermaidMinScaledFont
      GlobalMermaidMaxInputFontSize = mermaidMaxInputFont
      AutoCorrectWarnings = false }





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
