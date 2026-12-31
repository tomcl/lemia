module DefaultParameters

// Default values used when a deck or slide doesn't override them: typography
// (`typographyDefaults`), Mermaid rendering (`mermaidDefaults`, `mermaidSvgDefaults`),
// placeholder insets (`textPlaceholderInsetsEmu`), autosize (`textPlaceholderAutosizeDefaults`),
// debug flags (`debugDefaults`), and the composite resolved record `deckDefaults`. Imported
// throughout the codebase by modules that need a fallback. Constants are grouped into named
// records rather than a flat list so related defaults stay together.

open AppTypes

//--------------------------------------------------------------------------//
// Default-record types
//--------------------------------------------------------------------------//

type TypographyDefaults =
    { /// Body text font size in points.
      BodyFontSize: int
      /// Code and non-code block-quote font size in points.
      CodeFontSize: int
      /// Ratio used when deriving smaller related font sizes (e.g. sublist text).
      SubListDownscale: float
      /// Line spacing multiple applied to autosized text placeholders.
      LineSpacingMultiple: float
      /// Paragraph spacing before non-initial paragraphs, in line units.
      ParagraphSpacingLines: float
      /// Fraction of `ParagraphSpacingLines` used when entering a bullet
      /// (text→bullet or bullet→bullet boundaries). Bullet→text uses the full value.
      BulletSpacingFraction: float }

type MermaidDefaults =
    { /// Mermaid font size in pixels before any scaling.
      FontSizePx: int
      /// Minimum Mermaid font size permitted after scaling.
      MinScaledFont: int
      /// Maximum Mermaid input font size used during autosizing retries.
      MaxInputFont: int
      /// Acceptable positive Mermaid font-size error tolerance.
      PositiveSizeErrorTolerance: float
      /// Mermaid layout engine name passed through front matter.
      /// "dagre" or "elk" are common choices.
      LayoutType: string
      /// Base wrapping width (in SVG px) used as the reference value for the
      /// aspect-aware autosize heuristic. Pass 1 renders without explicitly setting
      /// `wrappingWidth`, so this only governs pass-2 wrap calculations.
      WrappingWidth: float
      /// Lower bound on the autosize-chosen wrappingWidth, as a fraction of `WrappingWidth`.
      MinWrappingWidthFactor: float
      /// Upper bound on the autosize-chosen wrappingWidth, as a fraction of `WrappingWidth`.
      MaxWrappingWidthFactor: float
      /// Aspect-ratio mismatch tolerance before pass 2 is triggered (e.g. 0.15 = 15%).
      AspectTolerance: float }

type MermaidSvgDefaults =
    { /// Approximate line-height multiple used when post-processing wrapped Mermaid SVG text.
      WrappedLineHeight: float
      /// Baseline offset used when post-processing wrapped Mermaid SVG text.
      WrappedBaselineOffset: float
      /// Default text fill for Mermaid edge labels.
      EdgeLabelTextFill: string
      /// Default background fill for Mermaid edge labels.
      EdgeLabelBackgroundFill: string }

type TextPlaceholderInsetsEmu =
    { Top: int64
      Bottom: int64
      Left: int64
      Right: int64 }

type TextPlaceholderAutosizeDefaults =
    { /// Minimum text size allowed during placeholder autosizing, in points.
      MinFontPts: float
      /// Whether to honour explicit slide text font sizes during autosize when set.
      AllowExplicitFontSizes: bool }

type DebugDefaults =
    { /// Tracing for text placeholder math measurement.
      MathMeasurement: bool
      /// Tracing for text placeholder paragraph measurement.
      ParagraphMeasurement: bool
      /// Verbose autosize diagnostics including fit/cliff bounds and line counts.
      AutosizeDiagnostics: bool }

//--------------------------------------------------------------------------//
// Default values
//--------------------------------------------------------------------------//

let typographyDefaults: TypographyDefaults =
    { BodyFontSize = 20
      CodeFontSize = 15
      SubListDownscale = 0.9
      LineSpacingMultiple = 0.9
      ParagraphSpacingLines = 0.5
      BulletSpacingFraction = 0.5 }

let mermaidDefaults: MermaidDefaults =
    { FontSizePx = 16
      MinScaledFont = 12
      MaxInputFont = int (1.6 * 16.0)
      PositiveSizeErrorTolerance = 0.01
      LayoutType = "elk"
      WrappingWidth = 200.0
      MinWrappingWidthFactor = 0.5
      MaxWrappingWidthFactor = 4.0
      AspectTolerance = 0.15 }

let mermaidSvgDefaults: MermaidSvgDefaults =
    { WrappedLineHeight = 1.20
      WrappedBaselineOffset = 0.85
      EdgeLabelTextFill = "#707070"
      EdgeLabelBackgroundFill = "#d9d9d9" }

let textPlaceholderInsetsEmu: TextPlaceholderInsetsEmu =
    { Top = 45720L
      Bottom = 45720L
      Left = 91440L
      Right = 91440L }

let textPlaceholderAutosizeDefaults: TextPlaceholderAutosizeDefaults =
    { MinFontPts = 12.0
      AllowExplicitFontSizes = true }

let debugDefaults: DebugDefaults =
    { MathMeasurement = false
      ParagraphMeasurement = false
      AutosizeDiagnostics = false }

/// Default left tree panel width percentage.
let defaultTreeWidthPct = 33

/// Relative line-height factor used when measuring display-math paragraphs.
let textPlaceholderDisplayMathLineHeightFactor = 1.5

/// Derives a smaller related font size by applying the configured downscale ratio.
let private fontSizeDecrement (fs: int) =
    float fs * typographyDefaults.SubListDownscale |> int

//--------------------------------------------------------------------------//
// Composite default records
//--------------------------------------------------------------------------//

/// Default deck metadata values used when a source deck does not override them.
let deckDefaults: DeckMetaData =
    { Overrides = DeckMetaOverrides.empty
      SourceMdPath = None
      SlideNumberingStart = 1
      Author = None
      Title = None
      Subtitle = None
      FooterText = ""
      SlideNumberPrefix = ""
      GlobalTreeCrop = 50
      GlobalTextFontSize = typographyDefaults.BodyFontSize
      GlobalCodeFontSize = typographyDefaults.CodeFontSize
      GlobalTextSubListFontSize = fontSizeDecrement typographyDefaults.BodyFontSize
      GlobalTableFontSize = 16
      GlobalCaptionFontSize = 15
      GlobalTextLineHeight = typographyDefaults.LineSpacingMultiple
      GlobalTextParagraphSpacing = typographyDefaults.ParagraphSpacingLines
      GlobalTextBulletSpacingFraction = typographyDefaults.BulletSpacingFraction
      GlobalMermaidFontSize = 14
      GlobalMermaidMinScaledFontSize = mermaidDefaults.MinScaledFont
      GlobalMermaidMaxInputFontSize = mermaidDefaults.MaxInputFont
      GlobalMermaidWrapMult = 100
      GlobalMermaidFontMult = 100
      GlobalMermaidSizeUp = true
      AutoCorrectWarnings = false
      AutosizeEnabled = true }

let defaultRenderOptions: RenderOptions =
    { RenderSize = XYSize.toXYSize (3840.0, 2160.0)
      WhiteThreshold = 250uy
      TrimPaddingPixels = 8 }

/// Default screen sizes in cm and resolution for calculating scaling factors in figure rendering.
let defaultScreenSizes: ScreenSizes =
    { ScreenSize = XYSize.toXYSize (25.4, 14.288)
      OneColHolderSize = XYSize.toXYSize (23.84, 9.43)
      TwoColHolderSize = XYSize.toXYSize (11.69, 9.43)
      ScreenPixelWidth = 2048 }
