module DefaultParameters

open BuildTypes

//--------------------------------------------------------------------------//
// Typography defaults
//--------------------------------------------------------------------------//

// See also deckDefauls record below which contains some composite defaults that reference these typography defaults.
// Some of the composite defaults should probably be here.


/// Default body font size in points.
let defaultFontSize = 20

/// Default code and non-code block quote font size in points.
let defaultCodeFontSize = 15

/// Default ratio used when deriving smaller related font sizes.
let fontSizeDownscale = 0.9

// Mermaid rendering defaults

/// Default Mermaid font size in pixels before any scaling.
let defaultMermaidFontSizePx = 16

/// Minimum Mermaid font size permitted after scaling.
let mermaidMinScaledFont = 12

/// Maximum Mermaid input font size used during autosizing retries.
let mermaidMaxInputFont = int (1.6 * float defaultMermaidFontSizePx)

/// Default left tree panel width percentage.
let defaultTreeWidthPct = 33

/// Acceptable positive Mermaid font-size error tolerance.
let mermaidPositiveSizeErrorTolerance = 0.01

/// Mermaid layout engine name passed through front matter.
let mermaidLayoutType = "elk"

/// Base wrapping width used when generating Mermaid front matter.
let defaultMermaidWrappingWidth = 200.0

/// Reserved divisor for future dynamic wrapping-width adjustment.
let dynamicWrappingIncreaseDivisor =  0.0

/// Approximate line-height multiple used when post-processing wrapped Mermaid SVG text.
let mermaidSvgWrappedLineHeight = 1.20

/// Baseline offset used when post-processing wrapped Mermaid SVG text.
let mermaidSvgWrappedBaselineOffset = 0.85

/// Default text fill for Mermaid edge labels.
let mermaidEdgeLabelTextFill = "#707070"

/// Default background fill for Mermaid edge labels.
let mermaidEdgeLabelBackgroundFill = "#d9d9d9"

//--------------------------------------------------------------------------//
// PPTX text placeholder autosize defaults
//--------------------------------------------------------------------------//

/// Legacy decrement factor retained for text placeholder autosize tuning.
let textPlaceholderAutosizeDecrementFactor = 0.95

/// Minimum text size allowed during placeholder autosizing, in points.
let textPlaceholderAutosizeMinFontPts = 12.0

/// Default top inset assumed for PPTX text placeholders, in EMU.
let textPlaceholderDefaultTopInsetEmu = 45720L

/// Default bottom inset assumed for PPTX text placeholders, in EMU.
let textPlaceholderDefaultBottomInsetEmu = 45720L

/// Default left inset assumed for PPTX text placeholders, in EMU.
let textPlaceholderDefaultLeftInsetEmu = 91440L

/// Default right inset assumed for PPTX text placeholders, in EMU.
let textPlaceholderDefaultRightInsetEmu = 91440L

/// Default paragraph spacing before non-initial paragraphs, measured in line units.
let textPlaceholderDefaultParagraphSpacingLines = 0.5

/// Default line spacing multiple applied to autosized text placeholders.
let textPlaceholderDefaultLineSpacingMultiple = 0.9

/// Approximate relative line-height factor used when measuring inline math.
let textPlaceholderMathLineHeightFactor = 1.2

/// Approximate relative line-height factor used when measuring display-math paragraphs.
let textPlaceholderDisplayMathLineHeightFactor = 1.5

/// Debug-only tracing for text placeholder math measurement. Produces a lot of output and should normally remain disabled.
let textPlaceholderMathMeasurementDebug = false

/// Debug-only tracing for text placeholder paragraph measurement, useful for investigating code-block overflow and blank-line handling.
let textPlaceholderParagraphMeasurementDebug = false

/// Enables verbose autosize diagnostics including fit/cliff bounds and line counts.
let textPlaceholderAutosizeDebug = false

/// Enables honoring explicit slide text font sizes during autosize when set.
let allowExplicitFontSizes = true

/// Derives a smaller related font size by applying the configured downscale ratio.
let fontSizeDecrement (fs: int) = (float fs*fontSizeDownscale) |> int

//--------------------------------------------------------------------------//
// Composite default records
//--------------------------------------------------------------------------//

/// Default deck metadata values used when a source deck does not override them.
let deckDefaults : DeckMetaData =
    { Overrides = DeckMetaOverrides.empty
      SourceMdPath = None
      SlideNumberingStart = 1
      Author = None
      Title = None
      Subtitle = None
      FooterText = ""
      GlobalTextFontSize = defaultFontSize
      GlobalCodeFontSize = defaultCodeFontSize
      GlobalTextSubListFontSize = fontSizeDecrement defaultFontSize
      GlobalTableFontSize = 16
      GlobalTextLineHeight = textPlaceholderDefaultLineSpacingMultiple
      GlobalTextParagraphSpacing = textPlaceholderDefaultParagraphSpacingLines
      GlobalMermaidFontSize = 14
      GlobalMermaidMinScaledFontSize = mermaidMinScaledFont
      GlobalMermaidMaxInputFontSize = mermaidMaxInputFont
      AutoCorrectWarnings = false
      AutosizeEnabled = true }





let defaultRenderOptions: RenderOptions =
    { RenderSize = XYSize.toXYSize(3840.0, 2160.0)
      WhiteThreshold = 250uy
      TrimPaddingPixels = 8 }

/// Default screen sizes in cm and resolution for calculating scaling factors in figure rendering.
let defaultScreenSizes : ScreenSizes = {
    ScreenSize = XYSize.toXYSize (25.4, 14.288)
    OneColHolderSize = XYSize.toXYSize (23.84, 9.43)
    TwoColHolderSize = XYSize.toXYSize (11.69, 9.43)
    ScreenPixelWidth = 2048
    }
