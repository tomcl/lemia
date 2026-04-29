module FSharpColorStyle

// Defines the `Classification` discriminated union (semantic token kinds: keyword, type,
// string, comment, etc.) and the colour mapping used to render them in PPTX. Shared between
// `FSharpClassifier` and `OtherLanguageClassify` so both classifiers emit the same tag set.
// Knows nothing about parsing — just the closed enum and its colour assignment.


/// Semantic classification of a source token.
/// Owned by the classifier. Knows nothing about colours.
type Classification =
    | ClsKeyword
    | ClsPreprocessor    // directives, preprocessor symbols, macro-ish definitions
    | ClsTypeOrCase       // types, DU cases, active patterns
    | ClsString           // string and char literals (content + quotes)
    | ClsNumber           // numeric literals
    | ClsComment          // // and (* *) comments
    | ClsDefault          // values, fields, parameters, functions, 
                          // operators, brackets, punctuation, whitespace


/// RGB hex colour, no alpha. Stored without the leading '#' since
/// OOXML's <a:srgbClr val="..."/> wants six hex digits only.
type Colour = Colour of string

module Colour =
    let hex (Colour c) = c


/// Style applied to a single run in the output. Currently only carries
/// colour and weight/slant flags; extend as needed (underline, size, etc.).
type RunStyle = {
    Foreground: Colour
    Bold: bool
    Italic: bool
}

module RunStyle =
    let plain (c: Colour) = 
        { Foreground = c; Bold = false; Italic = false }
    
    let italic (c: Colour) = 
        { Foreground = c; Bold = false; Italic = true }
    
    let bold (c: Colour) = 
        { Foreground = c; Bold = true; Italic = false }


/// Colour palette for light backgrounds (white slides).
/// Values follow the VS Light+ theme, which is calibrated for
/// readability on white and projects well.
module LightPalette =
    let black    = Colour "1A1A1A"   // near-black, slightly softer than pure
    let blue     = Colour "0000C0"   // keywords
    let purple   = Colour "AF00DB"   // preprocessors / directives
    let teal     = Colour "267F99"   // types, DU cases, active patterns
    let crimson  = Colour "A31515"   // string and char literals
    let green    = Colour "098658"   // numeric literals
    let grey     = Colour "6A7380"   // comments (paired with italic)


/// Theme: mapping from semantic Classification to presentational RunStyle.
/// Pure function, testable in isolation, swappable for dark/print variants.
module LightTheme =
    open LightPalette
    
    let styleFor (cls: Classification) : RunStyle =
        match cls with
        | ClsKeyword    -> RunStyle.plain blue
        | ClsPreprocessor -> RunStyle.plain purple
        | ClsTypeOrCase -> RunStyle.plain teal
        | ClsString     -> RunStyle.plain crimson
        | ClsNumber     -> RunStyle.plain green
        | ClsComment    -> RunStyle.italic grey
        | ClsDefault    -> RunStyle.plain black

