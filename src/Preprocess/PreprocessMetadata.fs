module PreprocessMetadata

// Parses YAML front-matter and per-slide HTML-comment metadata
// (`<!-- tree treewidth=33 -->` etc.) into structured `SlideMeta` and `DeckMetaOverrides`
// values. Active patterns dispatch on metadata keys; validation raises structured errors
// with the full `metaDataSyntax` help string. Consumed by `Preprocess.fs` for both
// deck-level and per-slide metadata extraction.

open System
open System.IO
open System.Text
open System.Text.RegularExpressions
open AppTypes
open ErrorHandling
open Utilities

/// Human-readable syntax help for supported slide metadata comments.
let metaDataSyntax =
    """Slide metadata syntax goes inside an HTML comment placed on a slide, for example:
<!-- tree treeindex=3 treewidth=33 --> // real HTML comments must be prefixed <!--! to avoid being treated as metadata

Supported metadata:
- `tree` enables a left tree/image panel on the slide.
- `treeindex=<n>` selects which source tree image index to use for that slide.
- `treepic=<name>` selects the tree picture by its file name, without `.jpg`. `lemia pictures` adds this to slides that need it.
- `treewidth=<n>` sets the tree panel width percentage.
- `treecrop=<n>` sets how the picture is made to fit the panel: 0 changes its shape, 100 crops it, and 50 (the default) does half of each.
- `colwidth=<n>` adjusts the main two-column slide split so the left column gets `<n>` percent.
- `startindex=<n>` resets the running tree image index from this slide onward.
- `lineheight=<n>` sets the text line-height multiple for the slide.
- `paragraphspace=<n>` sets the paragraph spacing before non-initial paragraphs in line units.
- `bulletspace=<f>` sets the fraction (0.0-1.0) of `paragraphspace` applied at text→bullet and bullet→bullet boundaries (bullet→text uses the full `paragraphspace`).
- `fontadjust=<n>` adjusts eligible text placeholder font sizes by `<n>` percent after autosizing.
- `fontadjustlhs=<n>` adjusts the left eligible text placeholder, or the sole eligible placeholder, by `<n>` percent after autosizing.
- `fontadjustrhs=<n>` adjusts the right eligible text placeholder, or the sole eligible placeholder, by `<n>` percent after autosizing.
- `codefontsize=<n>` sets the code and block-quote font size for the slide.
- `mermaidfontsize=<n>` sets the Mermaid font size.
- `mermaidminfontsize=<n>` sets the Mermaid minimum font size.
- `mermaidmaxfontsize=<n>` sets the Mermaid maximum font size.
- `mermaidwrapmult=<n>` percent multiplier on the autosize-chosen Mermaid wrappingWidth (100 = heuristic value, 50 = halved, 200 = doubled).
- `mermaidfontmult=<n>` percent multiplier on the autosize-chosen pass-2 input font size (100 = heuristic value).
- `mermaidsizeup` / `mermaidsizeup=no` enables (default) or disables the aspect-aware second Mermaid autosize pass for the slide.
- `mermaidlinear` renders the slide's Mermaid diagrams with the ELK `LINEAR_SEGMENTS` node placement strategy.
- `table<tableIndex>col<colIndex>=<n>` sets one table column width percentage, for example `table1col2=30`.
- `lhsbig` (two-column slides only) expands the left main placeholder upward to align with the title's top, and shrinks the title to span only the right main placeholder.
- `rhsbig` (two-column slides only) expands the right main placeholder upward to align with the title's top, and shrinks the title to span only the left main placeholder.
- `lhsbig` and `rhsbig` are mutually exclusive.
- `nopublish` tags the slide so that it can be left out of a published version of the deck, for example because it has answers.
- Before the first slide header, metadata is allowed only for the optional untitled first slide, and only `tree`, its `tree...=` settings, and `startindex=<n>` are supported there.

Examples:
- `<!-- tree -->`
- `<!-- tree treewidth=40 -->`
- `<!-- tree treeindex=2 treewidth=35 startindex=2 -->`
- `<!-- lineheight=0.9 paragraphspace=0.35 -->`
- `<!-- bulletspace=0.4 -->`
- `<!-- fontadjust=5 -->`
- `<!-- fontadjustlhs=-8 fontadjustrhs=4 -->`
- `<!-- codefontsize=15 -->`
- `<!-- mermaidfontsize=20 mermaidminfontsize=14 mermaidmaxfontsize=24 -->`
- `<!-- mermaidwrapmult=150 -->`
- `<!-- mermaidfontmult=120 mermaidsizeup=no -->`
- `<!-- mermaidlinear -->`
- `<!-- colwidth=45 -->`
- `<!-- table1col1=20 table1col2=50 table1col3=30 -->`
- `<!-- table2col1=25 table2col2=75 -->`
- `<!-- lhsbig -->`
- `<!-- rhsbig -->`
- `<!-- nopublish -->`"""

let private failMetadata userMessage systemMessage =
    raisePresentationBuildError (MetadataError (userMessage + Environment.NewLine + metaDataSyntax, systemMessage))

/// Normalizes all newline variants to `\n` before metadata processing.
let normaliseNewlines (s: string) =
    s.Replace("\r\n", "\n").Replace("\r", "\n")

let private tryParseTableColKey (word: string) =
    let m = System.Text.RegularExpressions.Regex.Match(word, "^table(?<table>\d+)col(?<col>\d+)$")

    if not m.Success then
        None
    else
        let tableText = m.Groups["table"].Value
        let colText = m.Groups["col"].Value

        match Int32.TryParse tableText, Int32.TryParse colText with
        | (true, tableIndex), (true, colIndex) when tableIndex > 0 && colIndex > 0 ->
            Some(tableIndex, colIndex)
        | _ ->
            let message = $"Invalid table/column selector '{word}'. Table and column indexes must be positive integers."
            failMetadata message message

let private tryParseTableWidthKey (word: string) =
    let m = System.Text.RegularExpressions.Regex.Match(word, "^table(?<table>\d+)width$")

    if not m.Success then
        None
    else
        let tableText = m.Groups["table"].Value

        match Int32.TryParse tableText with
        | true, tableIndex when tableIndex > 0 ->
            Some tableIndex
        | _ ->
            let message = $"Invalid table selector '{word}'. Table index must be a positive integer."
            failMetadata message message

let (|MatchTableWidth|_|) (words: string list) : (TableWidth * string list) option =
    let pairs = List.pairwise words

    pairs
    |> List.tryFindIndex (fun (k, _) -> tryParseTableWidthKey k |> Option.isSome)
    |> Option.map (fun idx ->
        let key, valueText = pairs.[idx]
        let tableIndex =
            tryParseTableWidthKey key
            |> Option.defaultWith (fun () ->
                let message = $"Invalid table width metadata key '{key}'"
                failMetadata message message)

        match Int32.TryParse valueText with
        | true, widthAdjust when widthAdjust >= 0 && widthAdjust <= 1000 ->
            { TableIndex = tableIndex
              WidthAdjust = widthAdjust }, words[0..idx - 1] @ words[idx + 2..]
        | true, _ ->
            let message = $"Value for metadata key '{key}' must be between 0 and 1000 in: {words}"
            failMetadata message message
        | _ ->
            let message = $"Invalid value for metadata key '{key}': {valueText}"
            failMetadata message message)

let (|MatchTableCol|_|) (words: string list) : (TableCol * string list) option =
    let pairs = List.pairwise words

    pairs
    |> List.tryFindIndex (fun (k, _) -> tryParseTableColKey k |> Option.isSome)
    |> Option.map (fun idx ->
        let key, valueText = pairs.[idx]
        let tableIndex, colIndex =
            tryParseTableColKey key
            |> Option.defaultWith (fun () ->
                let message = $"Invalid table column metadata key '{key}'"
                failMetadata message message)

        match Int32.TryParse valueText with
        | true, colAdjust when colAdjust >= 0 && colAdjust <= 100 ->
            { TableIndex = tableIndex
              ColIndex = colIndex
              ColAdjust = colAdjust }, words[0..idx - 1] @ words[idx + 2..]
        | true, _ ->
            let message = $"Value for metadata key '{key}' must be between 0 and 100 in: {words}"
            failMetadata message message
        | _ ->
            let message = $"Invalid value for metadata key '{key}': {valueText}"
            failMetadata message message)

let (|ProcessKey|_|) (alwaysMatch: bool) (maxKeyValue: int) (key: string) (words : string list) : (int option * string list) option =
    let pairs = List.pairwise words
    let keyCount = List.sumBy (fun (k,_v) -> if k = key then 1 else 0) pairs
    match keyCount, alwaysMatch with
    | 0, false -> None
    | 0, true -> Some (None, words)
    | 1, _ ->
        if List.tryLast words = Some key then
            let message = $"Metadata key '{key}' found without value in: {words}"
            failMetadata message message
        else
            List.tryFindIndex (fun (k,_v) -> k = key) pairs
            |> Option.map (fun idx ->
                let k, v = pairs.[idx]
                match Int32.TryParse v with
                | true, n when n >= 0 && n <= maxKeyValue ->
                    Some n, words[0..idx-1] @ words[idx+2..]
                | true, _ ->
                    let message = $"Value for metadata key '{key}' must be between 0 and {maxKeyValue} in: {words}"
                    failMetadata message message
                | _ ->
                    let message = $"Invalid value for metadata key '{k}': {v}"
                    failMetadata message message)
    | _ ->
        let message = $"Metadata key '{key}' found multiple times in: {words}"
        failMetadata message message

let (|ProcessIntRangeKey|_|) (minKeyValue: int) (maxKeyValue: int) (alwaysMatch: bool) (key: string) (words : string list) : (int option * string list) option =
    let pairs = List.pairwise words
    let keyCount = List.sumBy (fun (k,_v) -> if k = key then 1 else 0) pairs
    match keyCount, alwaysMatch with
    | 0, false -> None
    | 0, true -> Some (None, words)
    | 1, _ ->
        if List.tryLast words = Some key then
            let message = $"Metadata key '{key}' found without value in: {words}"
            failMetadata message message
        else
            List.tryFindIndex (fun (k,_v) -> k = key) pairs
            |> Option.map (fun idx ->
                let k, v = pairs.[idx]
                match Int32.TryParse v with
                | true, n when n >= minKeyValue && n <= maxKeyValue ->
                    Some n, words[0..idx-1] @ words[idx+2..]
                | true, _ ->
                    let message = $"Value for metadata key '{key}' must be between {minKeyValue} and {maxKeyValue} in: {words}"
                    failMetadata message message
                | _ ->
                    let message = $"Invalid value for metadata key '{k}': {v}"
                    failMetadata message message)
    | _ ->
        let message = $"Metadata key '{key}' found multiple times in: {words}"
        failMetadata message message

let (|ProcessFloatKey|_|) (minKeyValue: float option) (maxKeyValue: float option) (alwaysMatch: bool) (key: string) (words : string list) : (float option * string list) option =
    let minVal = Option.defaultValue 0. minKeyValue
    let maxVal = Option.defaultValue Double.MaxValue maxKeyValue
    let pairs = List.pairwise words
    let keyCount = List.sumBy (fun (k,_v) -> if k = key then 1 else 0) pairs
    match keyCount, alwaysMatch with
    | 0, false -> None
    | 0, true -> Some (None, words)
    | 1, _ ->
        if List.tryLast words = Some key then
            let message = $"Metadata key '{key}' found without value in: {words}"
            failMetadata message message
        else
            List.tryFindIndex (fun (k,_v) -> k = key) pairs
            |> Option.map (fun idx ->
                let k, v = pairs.[idx]
                match tryParseFloatInvariant v with
                | Some f when f >= minVal && f <= maxVal ->
                    Some f, words[0..idx-1] @ words[idx+2..]
                | Some _ ->
                    let message = $"Value for metadata key '{k}' must be between {minVal} and {maxVal} in: {words}"
                    failMetadata message message
                | None ->
                    let message = $"Invalid value for metadata key '{k}': {v}"
                    failMetadata message message)
    | _ ->
        let message = $"Metadata key '{key}' found multiple times in: {words}"
        failMetadata message message

/// Match `key=name`, where the name can be any word. Matches with None if the key is not there.
let (|ProcessNameKey|_|) (key: string) (words : string list) : (string option * string list) option =
    match List.tryFindIndex ((=) key) words with
    | None -> Some(None, words)
    | Some idx when idx + 1 < words.Length -> Some(Some(Regex.Replace(words[idx + 1], @"\.jpe?g$", "")), words[0..idx - 1] @ words[idx + 2..])
    | Some _ ->
        let message = $"Metadata key '{key}' found without value in: {words}"
        failMetadata message message

let (|MatchBoolKey|_|) (key: string) (words : string list) : string list option =
    let found, rest = List.partition (fun k -> k = key) words
    if found = [] then None else Some rest

/// Match `key=yes|no|true|false|on|off|1|0` (after the `=` has been split into separate words).
/// Bare `key` (no value) means true, matching the convention of `MatchBoolKey`.
let (|ProcessBoolKey|_|) (key: string) (words : string list) : (bool * string list) option =
    let pairs = List.pairwise words
    let pairIdx = pairs |> List.tryFindIndex (fun (k, _) -> k = key)

    let valueAfterKey idx =
        let _, v = pairs.[idx]
        match v.Trim().ToLowerInvariant() with
        | "true" | "yes" | "on" | "1" -> Some true
        | "false" | "no" | "off" | "0" -> Some false
        | _ -> None

    match pairIdx with
    | Some idx ->
        match valueAfterKey idx with
        | Some b -> Some(b, words[0..idx - 1] @ words[idx + 2..])
        | None ->
            // The `key` is followed by something that isn't a bool literal — could be the
            // start of the next metadata token. Treat as bare presence (true).
            let i = List.findIndex (fun w -> w = key) words
            Some(true, words[0..i - 1] @ words[i + 1..])
    | None ->
        if List.tryLast words = Some key then
            let i = List.findIndex (fun w -> w = key) words
            Some(true, words[0..i - 1])
        else
            None

/// Parses one HTML-comment metadata payload into structured slide metadata.
let parseMetaLine (line: string) : SlideMeta =
    let failIfRepeated (key: string) (words: string list) =
        if (List.filter (fun w -> w = key) words).Length > 1 then
            let message = $"Metadata key '{key}' found multiple times in: {words}"
            failMetadata message message

    let failIfAnyRepeats (keys: string list) (words: string list) =
        keys |> List.iter (fun key -> failIfRepeated key words)
        words

    let words =
        line.Replace(",", " ")
            .Replace("=", " ")
            .ToLower()
            .Split([|' '; '\t'|], StringSplitOptions.RemoveEmptyEntries)
            |> Array.toList
            |> failIfAnyRepeats ["tree";"treeindex"; "treewidth"; "treepic"; "treecrop"; "colwidth"; "startindex"; "lineheight"; "paragraphspace"; "bulletspace"; "fontadjust"; "fontadjustlhs"; "fontadjustrhs"; "textfontsize"; "codefontsize"; "tablefontsize"; "captionfontsize"; "mermaidfontsize"; "mermaidminfontsize"; "mermaidmaxfontsize"; "mermaidwrapmult"; "mermaidfontmult"; "mermaidsizeup"; "mermaidlinear"; "lhsbig"; "rhsbig"; "nopublish"]

    let rec parse (acc: SlideMeta) (words: string list) =
        match words with
        | [] -> acc
        | MatchTableWidth (tableWidth, rest) ->
            if acc.TableWidthAdjust |> List.exists (fun tw -> tw.TableIndex = tableWidth.TableIndex) then
                let message = $"Metadata key 'table{tableWidth.TableIndex}width' found multiple times in: {words}"
                failMetadata message message

            parse { acc with TableWidthAdjust = acc.TableWidthAdjust @ [ tableWidth ] } rest
        | MatchTableCol (tableCol, rest) ->
            if acc.TableColAdjust |> List.exists (fun tc -> tc.TableIndex = tableCol.TableIndex && tc.ColIndex = tableCol.ColIndex) then
                let message = $"Metadata key 'table{tableCol.TableIndex}col{tableCol.ColIndex}' found multiple times in: {words}"
                failMetadata message message

            parse { acc with TableColAdjust = acc.TableColAdjust @ [ tableCol ] } rest
        | MatchBoolKey "tree" (
            ProcessKey true Int32.MaxValue "treeindex" (index,
                ProcessKey true 100 "treewidth" (width,
                    ProcessKey true 100 "treecrop" (crop,
                        ProcessNameKey "treepic" (picture, rest))))) ->
            parse { acc with Tree = Some { Index = index; WidthPct = width; Picture = picture; CropPct = crop } } rest
        | ProcessKey false 100 "tablefontsize" (Some v, rest) ->
            parse { acc with TableFontSize = Some v } rest
        | ProcessKey false 100 "captionfontsize" (Some v, rest) ->
            parse { acc with CaptionFontSize = Some v } rest
        | ProcessKey false 100 "textfontsize" (Some v, rest) ->
            parse { acc with TextFontSize = Some v } rest
        | ProcessKey false 100 "codefontsize" (Some v, rest) ->
            parse { acc with CodeFontSize = Some v } rest
        | ProcessIntRangeKey -50 50 false "fontadjust" (Some v, rest) ->
            parse { acc with FontAdjustPct = Some v } rest
        | ProcessIntRangeKey -50 50 false "fontadjustlhs" (Some v, rest) ->
            parse { acc with FontAdjustLHSPct = Some v } rest
        | ProcessIntRangeKey -50 50 false "fontadjustrhs" (Some v, rest) ->
            parse { acc with FontAdjustRHSPct = Some v } rest
        | ProcessFloatKey (Some 0.8) (Some 2.0) false "lineheight" (Some v, rest) ->
            parse { acc with LineHeight = Some v } rest
        | ProcessFloatKey (Some 0.0) (Some 5.0) false "paragraphspace" (Some v, rest) ->
            parse { acc with ParagraphSpace = Some v } rest
        | ProcessFloatKey (Some 0.0) (Some 1.0) false "bulletspace" (Some v, rest) ->
            parse { acc with BulletSpace = Some v } rest
        | ProcessKey false 100 "mermaidfontsize" (Some v, rest) ->
            parse { acc with MermaidFontSize = Some v } rest
        | ProcessKey false 100 "mermaidminfontsize" (Some v, rest) ->
            parse { acc with MermaidMinFontSize = Some v } rest
        | ProcessKey false 100 "mermaidmaxfontsize" (Some v, rest) ->
            parse { acc with MermaidMaxFontSize = Some v } rest
        | ProcessIntRangeKey 10 1000 false "mermaidwrapmult" (Some v, rest) ->
            parse { acc with MermaidWrapMult = Some v } rest
        | ProcessIntRangeKey 10 1000 false "mermaidfontmult" (Some v, rest) ->
            parse { acc with MermaidFontMult = Some v } rest
        | ProcessBoolKey "mermaidsizeup" (b, rest) ->
            parse { acc with MermaidSizeUp = Some b } rest
        | MatchBoolKey "mermaidlinear" rest ->
            parse { acc with MermaidLinear = true } rest
        | ProcessKey false Int32.MaxValue "startindex" (Some v, rest) ->
            parse { acc with StartIndex = Some v } rest
        | ProcessKey false 100 "colwidth" (Some v, rest) ->
            parse { acc with ColAdjustWidthPct = Some v } rest
        | MatchBoolKey "lhsbig" rest ->
            parse { acc with LhsBig = true } rest
        | MatchBoolKey "rhsbig" rest ->
            parse { acc with RhsBig = true } rest
        | MatchBoolKey "nopublish" rest ->
            parse { acc with NoPublish = true } rest
        | _ ->
            let message = $"Unknown or malformed metadata `{words}` in line: `{line}`"
            failMetadata message message

    let parsed = parse SlideMeta.empty words

    if parsed.LhsBig && parsed.RhsBig then
        let message = $"Slide metadata cannot specify both 'lhsbig' and 'rhsbig' in line: `{line}`"
        failMetadata message message

    parsed

let private parseSimpleYamlLines (yamlBlock: string list) =
    yamlBlock
    |> List.map (fun s -> s.Split ":")
    |> List.collect (function | [| key; value |] -> [ key.Trim().ToLower(), value.Trim() ] | _ -> [])
    |> Map.ofList

/// Reads the leading simple YAML front matter block into a lowercase key/value map.
let getYamlFrontMatterMap (src: string) : Map<string,string> =
    let isYamlDelimiter (line: string) = line = "---"

    src
    |> normaliseNewlines
    |> fun s -> s.Split('\n')
    |> Array.map (fun l -> l.Trim())
    |> Array.filter (fun line -> line.StartsWith "<!-" |> not)
    |> Array.toList
    |> List.takeWhile (fun line -> not <| line.StartsWith "#")
    |> List.skipWhile (isYamlDelimiter >> not)
    |> splitBeforeBy (fun line -> line = "---")
    |> function
        | [ (_hdr :: yamlBlock); _rest ] -> parseSimpleYamlLines yamlBlock
        | _ -> Map.empty

let private tryFindYamlString (yaml: Map<string, string>) (key: string) : string option =
    Map.tryFind key yaml

let private tryFindYamlInt (yaml: Map<string, string>) (key: string) : int option =
    match Map.tryFind key yaml with
    | Some v ->
        match Int32.TryParse v with
        | true, n -> Some n
        | _ ->
            let message = $"Invalid integer value for YAML key '{key}': {v}"
            raisePresentationBuildError (MetadataError (message, message))
    | None ->
        None

let tryFindYamlFloat (minValue: float option) (maxValue: float option) (yaml: Map<string, string>) (key: string) : float option =
    let minVal = Option.defaultValue 0. minValue
    let maxVal = Option.defaultValue Double.MaxValue maxValue
    match Map.tryFind key yaml with
    | Some v ->
        match Double.TryParse v with
        | true, v when v < minVal || v > maxVal ->
            let message = $"Value for YAML key '{key}' must be between {minVal} and {maxVal}: {v}"
            raisePresentationBuildError (MetadataError (message, message))
        | true, v -> Some v
        | _ ->
            let message = $"Invalid float value for YAML key '{key}': {v}"
            raisePresentationBuildError (MetadataError (message, message))
    | None ->
        None

let private tryFindYamlBoolOpt (yaml: Map<string, string>) (key: string) : bool option =
    match Map.tryFind key yaml with
    | Some v ->
        match v.Trim().ToLowerInvariant() with
        | "true"
        | "yes"
        | "on"
        | "1" -> Some true
        | "false"
        | "no"
        | "off"
        | "0" -> Some false
        | _ ->
            let message = $"Invalid boolean value for YAML key '{key}': {v}"
            raisePresentationBuildError (MetadataError (message, message))
    | None ->
        None

let private tryFindYamlBool (yaml: Map<string, string>) (key: string) : bool =
    tryFindYamlBoolOpt yaml key |> Option.defaultValue false

/// Converts supported YAML front matter keys into deck metadata overrides.
let deckMetaOverridesFromYaml (yaml: Map<string, string>) : DeckMetaOverrides =
    { DeckMetaOverrides.empty with
        AuthorOverride = tryFindYamlString yaml "author"
        TitleOverride = tryFindYamlString yaml "title"
        SubtitleOverride = tryFindYamlString yaml "subtitle"
        FooterTextOverride = tryFindYamlString yaml "footer"
        SlideNumberPrefixOverride = tryFindYamlString yaml "slidenumberprefix"
        GlobalTreeCropOverride = tryFindYamlFloat (Some 0.0) (Some 100.0) yaml "treecrop" |> Option.map int
        GlobalTextFontSizeOverride = tryFindYamlInt yaml "textfontsize"
        GlobalCodeFontSizeOverride = tryFindYamlInt yaml "codefontsize"
        GlobalTextSubListFontSizeOverride = tryFindYamlInt yaml "textsublistfontsize"
        GlobalTableFontSizeOverride = tryFindYamlInt yaml "tablefontsize"
        GlobalCaptionFontSizeOverride = tryFindYamlInt yaml "captionfontsize"
        GlobalTextLineHeightOverride = tryFindYamlFloat (Some 0.8) (Some 2.0) yaml "lineheight"
        GlobalTextParagraphSpacingOverride = tryFindYamlFloat (Some 0.0) (Some 5.0) yaml "paragraphspace"
        GlobalTextBulletSpacingFractionOverride = tryFindYamlFloat (Some 0.0) (Some 1.0) yaml "bulletspace"
        GlobalMermaidFontSizeOverride = tryFindYamlInt yaml "mermaidfontsize"
        GlobalMermaidMinScaledFontSizeOverride = tryFindYamlInt yaml "mermaidminfontsize"
        GlobalMermaidMaxInputFontSizeOverride = tryFindYamlInt yaml "mermaidmaxfontsize"
        GlobalMermaidWrapMultOverride = tryFindYamlInt yaml "mermaidwrapmult"
        GlobalMermaidFontMultOverride = tryFindYamlInt yaml "mermaidfontmult"
        GlobalMermaidSizeUpOverride = tryFindYamlBoolOpt yaml "mermaidsizeup"
        AutoCorrectWarningsOverride = tryFindYamlBoolOpt yaml "autocorrectwarnings"
        AutosizeEnabledOverride = tryFindYamlBoolOpt yaml "autosize" }

/// Reads the optional `treedir` YAML value from a markdown source file.
let getYamlTreeDir inputMdPath =
    File.ReadAllText(inputMdPath, Encoding.UTF8)
    |> getYamlFrontMatterMap
    |> Map.tryFind "treedir"
    |> Option.filter (fun treeDir -> not (String.IsNullOrWhiteSpace treeDir))

let private validateLeadingSlideMetadata (md: SlideMeta) =
   if { md with Tree = None; StartIndex = None } <> SlideMeta.empty then
        let message = "Metadata before the first slide header only supports 'tree', its 'tree...=' settings, and 'startindex'."
        raisePresentationBuildError (MetadataError (message, message))

/// Extracts at most one slide metadata comment per slide from parsed markdown, validating the special pre-header case.
let slideCommentMetadataFromParsed (parsed: ParseOutput list) : (int * SlideMeta) list =
    let folder (currentSlide, beforeFirstHeader, acc) item =
        match item with
        | MDHeader _ | MDSection _ ->
            let nextSlide = currentSlide + 1
            nextSlide, false, acc
        | MetaData md when beforeFirstHeader ->
            validateLeadingSlideMetadata md
            currentSlide, true, (0, item) :: acc
        | MetaData _ ->
            currentSlide, false, (currentSlide, item) :: acc
        | _ ->
            currentSlide, beforeFirstHeader, acc

    let slideLines =
        ((0, true, []), parsed)
        ||> List.fold folder
        |> fun (_, _, items) -> items
        |> List.rev

    let duplicatedMetadataSlides =
        slideLines
        |> List.countBy fst
        |> List.filter (fun (_, count) -> count > 1)

    match duplicatedMetadataSlides with
    | [] ->
        slideLines |> List.map (function | (n, MetaData md) -> n, md | _ -> raisePresentationBuildError (UnknownError "Expected MetaData while collecting slide metadata."))
    | (n, _) :: _ ->
        let message = $"Multiple metadata comments found for slide {n}"
        raisePresentationBuildError (MetadataError (message, message))
