module Preprocess
open System
open System.Globalization
open System.IO
open System.Text
open System.Text.RegularExpressions
open System.Security.Cryptography
open SixLabors.ImageSharp
open SixLabors.ImageSharp.PixelFormats
open SixLabors.ImageSharp.Processing
open Optics
open BuildTypes
open Utilities

type MermaidAssetPaths =
    { AssetDir: string
      SharedAssetDir: string option
      AssetCacheDir: string }

let private imageReferencePattern = Regex("!\[(?<alt>[^\]]*)\]\((?<target>[^)]+)\)", RegexOptions.Compiled)
let private vSpacePattern = Regex("^@@(?<amount>\d+(?:\.\d+)?)(?<isDefault>\*)?$", RegexOptions.Compiled)

let metaDataSyntax =
    """Slide metadata syntax goes inside an HTML comment placed on a slide, for example:
<!-- tree treeindex=3 treewidth=33 -->

Supported metadata:
- `tree` enables a left tree/image panel on the slide.
- `treeindex=<n>` selects which source tree image index to use for that slide.
- `treewidth=<n>` sets the tree panel width percentage.
- `colwidth=<n>` adjusts the main two-column slide split so the left column gets `<n>` percent.
- `startindex=<n>` resets the running tree image index from this slide onward.
- `mermaidfontsize=<n>` sets the Mermaid font size.
- `mermaidminfontsize=<n>` sets the Mermaid minimum font size.
- `mermaidmaxfontsize=<n>` sets the Mermaid maximum font size.
- `table<tableIndex>col<colIndex>=<n>` sets one table column width percentage, for example `table1col2=30`.
- Before the first slide header, metadata is allowed only for the optional untitled first slide, and only `tree`, `treewidth=<n>`, and `startindex=<n>` are supported there.

Examples:
- `<!-- tree -->`
- `<!-- tree treewidth=40 -->`
- `<!-- tree treeindex=2 treewidth=35 startindex=2 -->`
- `<!-- mermaidfontsize=20 mermaidminfontsize=14 mermaidmaxfontsize=24 -->`
- `<!-- colwidth=45 -->`
- `<!-- table1col1=20 table1col2=50 table1col3=30 -->`
- `<!-- table2col1=25 table2col2=75 -->`"""

let private failMetadata fmt =
    Printf.ksprintf (fun msg -> failwithf "%s%s%s" msg Environment.NewLine metaDataSyntax) fmt

let normaliseNewlines (s: string) =
    s.Replace("\r\n", "\n").Replace("\r", "\n")

let private tryParseVSpaceLine (line: string) =
    let trimmed = line.Trim()
    let m = vSpacePattern.Match trimmed

    if not m.Success then
        None
    else
        match Decimal.TryParse(m.Groups["amount"].Value, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture) with
        | true, amount when amount >= 0m ->
            let isDefault = m.Groups["isDefault"].Success
            let lineUnits = if isDefault then 1m + amount else amount
            Some(lineUnits, isDefault)
        | _ ->
            failwithf "Invalid vertical spacing marker: %s" line

/// matches a string starting with a given prefix, returning the remainder of the string after the prefix if it matches.
/// Case insensitive.
let (|StartsWith|_|) (prefix: string) (s: string) =
    if startsWithIgnoreCase prefix s then Some s[prefix.Length..] else None

/// matches a string ending with a given suffix, returning the remainder of the string before the suffix if it matches.
/// Case insensitive.
let (|EndsWith|_|) (suffix: string) (s: string) =
    if endsWithIgnoreCase suffix s then Some s[..s.Length - suffix.Length-1] else None

/// Like StartsWith, but only matches if the first character does NOT match the given char.
/// The remainder of the string after the first character is returned if it matches.
/// Empty strings will match and return Some "".
/// Case sensitive.
let (|MatchesNot|_|) (ch: char) (s: string) =
    if s.Length = 0 then Some ""
    elif s[0] <> ch then Some s[1..] 
    else None

let private tryParseTableColKey (word: string) =
    let m = Regex.Match(word, "^table(?<table>\d+)col(?<col>\d+)$")

    if not m.Success then
        None
    else
        let tableText = m.Groups["table"].Value
        let colText = m.Groups["col"].Value

        match Int32.TryParse tableText, Int32.TryParse colText with
        | (true, tableIndex), (true, colIndex) when tableIndex > 0 && colIndex > 0 ->
            Some(tableIndex, colIndex)
        | _ ->
            failMetadata "Invalid table/column selector '%s'. Table and column indexes must be positive integers." word

let (|MatchTableCol|_|) (words: string list) : (TableCol * string list) option =
    let pairs = List.pairwise words

    pairs
    |> List.tryFindIndex (fun (k, _) -> tryParseTableColKey k |> Option.isSome)
    |> Option.map (fun idx ->
        let key, valueText = pairs.[idx]
        let tableIndex, colIndex =
            tryParseTableColKey key
            |> Option.defaultWith (fun () -> failMetadata "Invalid table column metadata key '%s'" key)

        match Int32.TryParse valueText with
        | true, colAdjust when colAdjust >= 0 && colAdjust <= 100 ->
            { TableIndex = tableIndex
              ColIndex = colIndex
              ColAdjust = colAdjust }, words[0..idx - 1] @ words[idx + 2..]
        | true, _ ->
            failMetadata "Value for metadata key '%s' must be between 0 and 100 in: %A" key words
        | _ ->
            failMetadata "Invalid value for metadata key '%s': %s" key valueText)

/// returns an int option from an optional key, which if it exists is removed with its following value from the list of words.
/// the value must parse to a non-negative inetger, otherwise an exception is thrown.
/// The key is case-sensitive (but by this time all keys should have been normalised to lowercase). 
/// If the key is not this will on alwaysMatch, in which case the original list of words is returned unchanged.
let (|ProcessKey|_|) (alwaysMatch: bool) (maxKeyValue: int) (key: string) (words : string list) : (int option * string list) option =
    let pairs = List.pairwise words
    let keyCount = List.sumBy (fun (k,_v) -> if k = key then 1 else 0) pairs
    match keyCount, alwaysMatch with
    | 0, false -> None
    | 0, true -> Some (None, words)
    | 1, _ -> 
        if List.tryLast words = Some key then
            failMetadata "Metadata key '%s' found without value in: %A" key words
        else
            List.tryFindIndex (fun (k,_v) -> k = key) pairs
            |> Option.map (fun idx ->
                let k , v = pairs.[idx]
                match Int32.TryParse v with
                | true, n when n >= 0 && n <= maxKeyValue -> 
                    // return the parsed int and the list of words with the key and value removed
                    Some n, words[0..idx-1] @ words[idx+2..]
                | true, _ -> failMetadata "Value for metadata key '%s' must be between 0 and %d in: %A" key maxKeyValue words
                | _ -> failMetadata "Invalid value for metadata key '%s': %s" k v)
    | _ -> failMetadata "Metadata key '%s' found multiple times in: %A" key words

/// Matches only if key exists in words, returning the list with the key removed. 
let (|MatchBoolKey|_|) (key: string) (words : string  list) : string list option =
    let found, rest = List.partition (fun k -> k = key) words
    if found = [] then None else Some rest

/// Parses a metadata line like <!-- tree treeindex=3 treewidth=33 --> (without its delimiters)
/// into an authored SlideMeta value.
/// Throws an exception if the metadata is malformed or keys are repeated.
let parseMetaLine  (line: string) : SlideMeta =
    let failIfRepeated (key: string) (words: string list) =
        if (List.filter (fun w -> w = key) words).Length > 1 then
            failMetadata "Metadata key '%s' found multiple times in: %A" key words

    let failIfAnyRepeats (keys: string list) (words: string list) =
        keys |> List.iter (fun key -> failIfRepeated key words)
        words

    let words =
        line.Replace(",", " ")
            .Replace("=", " ")
            .ToLower()
            .Split([|' '; '\t'|], StringSplitOptions.RemoveEmptyEntries)
            |> Array.toList
            |> failIfAnyRepeats ["tree";"treeindex"; "treewidth"; "colwidth"; "startindex"; "mermaidfontsize"; "mermaidminfontsize"; "mermaidmaxfontsize"]
    let rec parse (acc: SlideMeta) (words: string list) =
        match words with
        | [] -> acc
        | MatchTableCol (tableCol, rest) ->
            if acc.TableColAdjust |> List.exists (fun tc -> tc.TableIndex = tableCol.TableIndex && tc.ColIndex = tableCol.ColIndex) then
                failMetadata "Metadata key 'table%dcol%d' found multiple times in: %A" tableCol.TableIndex tableCol.ColIndex words

            parse { acc with TableColAdjust = acc.TableColAdjust @ [ tableCol ] } rest
        | MatchBoolKey "tree" (
            ProcessKey true Int32.MaxValue "treeindex" (index, 
                ProcessKey true 100 "treewidth" (width,rest))) -> 
            parse {acc with Tree = Some {Index = index; WidthPct = width}} rest
        | ProcessKey false 100 "tablefontsize" (Some v, rest) -> 
            parse {acc with TableFontSize = Some v} rest
        | ProcessKey false 100 "textfontsize" (Some v, rest) -> 
            parse {acc with TextFontSize = Some v} rest
        | ProcessKey false 100 "mermaidfontsize" (Some v, rest) ->
            parse { acc with MermaidFontSize = Some v } rest
        | ProcessKey false 100 "mermaidminfontsize" (Some v, rest) ->
            parse { acc with MermaidMinFontSize = Some v } rest
        | ProcessKey false 100 "mermaidmaxfontsize" (Some v, rest) ->
            parse { acc with MermaidMaxFontSize = Some v } rest
        | ProcessKey false Int32.MaxValue "startindex" (Some v, rest) ->
            parse {acc with StartIndex = Some v} rest
        | ProcessKey false 100 "colwidth" (Some v, rest) -> 
            parse {acc with ColAdjustWidthPct = Some v} rest
        | _ -> failMetadata "Unknown or malformed metadata `%A` in line: `%s`" words line

    parse SlideMeta.empty words

let getPaddedName (inputPng: string) (pad: int) =
    inputPng.[.. inputPng.Length - 5] + $"_padded{pad}.png"

/// pad is the number of pixels to add as padding on each side of the image. 
/// The total increase in dimensions will be 2*pad in width and height.
/// Adds padding to a PNG file using ImageMagick, saving it with a modified name.
/// The output file is named by appending `_padded{pad}` before the `.png` extension.
/// If the padded file already exists, it is returned without modification.
let addPadding
    (inputPng: string)
    (pad: int) =
    let outputPng = getPaddedName inputPng pad

    let w, h = SlideImageRendering.getPngSize inputPng

    let padX = (w * pad) / 200   // pad% horizontal
    let padY = (h * pad) / 200   // pad% vertical

    if File.Exists outputPng then
        outputPng
    else
        use src = Image.Load<Rgba32>inputPng
        use padded = new Image<Rgba32>(w + (2 * padX), h + (2 * padY), Color.White)

        padded.Mutate(fun ctx ->
            ctx.DrawImage(src, Point(padX, padY), 1.0f) |> ignore)

        padded.SaveAsPng outputPng
        outputPng


let getHash256 (text: string) : string =
    use sha = SHA256.Create()
    let bytes = Encoding.UTF8.GetBytes text
    let hash = sha.ComputeHash bytes
    hash
    |> Array.map (fun b -> b.ToString("x2"))
    |> String.concat ""

let private toMarkdownAbsolutePath (path: string) =
    Path.GetFullPath(path).Replace('\\', '/')

let private isExternalOrAbsoluteReference (path: string) =
    path.StartsWith("#", StringComparison.Ordinal)
    || path.StartsWith("/", StringComparison.Ordinal)
    || path.StartsWith("\\", StringComparison.Ordinal)
    || Path.IsPathRooted path
    || Uri.TryCreate(path, UriKind.Absolute) |> fst

let private splitMarkdownTarget (target: string) =
    let trimmed = target.Trim()

    if trimmed.StartsWith("<", StringComparison.Ordinal) then
        let closeIndex = trimmed.IndexOf('>')

        if closeIndex > 0 then
            let path = trimmed.Substring(1, closeIndex - 1)
            let suffix = trimmed.Substring(closeIndex + 1)
            path, suffix, true
        else
            trimmed, "", false
    else
        let whitespaceIndex = trimmed.IndexOfAny([| ' '; '\t' |])

        if whitespaceIndex >= 0 then
            let path = trimmed.Substring(0, whitespaceIndex)
            let suffix = trimmed.Substring whitespaceIndex
            path, suffix, false
        else
            trimmed, "", false

let private chooseAssetPath (paths: MermaidAssetPaths) (relPath: string) =
    let localPath = Path.Combine(paths.AssetDir, relPath)

    match paths.SharedAssetDir with
    | Some sharedDir when not (File.Exists localPath) ->
        let sharedPath = Path.Combine(sharedDir, relPath)
        if File.Exists sharedPath then sharedPath else localPath
    | _ ->
        localPath

let private rewriteImageTarget (paths: MermaidAssetPaths) (target: string) =
    let path, suffix, isWrappedInAngles = splitMarkdownTarget target

    if String.IsNullOrWhiteSpace path || isExternalOrAbsoluteReference path then
        target
    else
        let absolutePath =
            chooseAssetPath paths path
            |> toMarkdownAbsolutePath

        let renderedPath =
            if isWrappedInAngles then $"<{absolutePath}>"
            else absolutePath

        renderedPath + suffix

let private rewriteImageReferences (paths: MermaidAssetPaths) (line: string) =
    imageReferencePattern.Replace(
        line,
        MatchEvaluator(fun m ->
            let altText = m.Groups["alt"].Value
            let target = m.Groups["target"].Value
            let rewrittenTarget = rewriteImageTarget paths target
            $"![{altText}]({rewrittenTarget})"))

let getImageReferenceTargets (line: string) =
    imageReferencePattern.Matches line
    |> Seq.cast<Match>
    |> Seq.map (fun m -> m.Groups["target"].Value)
    |> Seq.toList

let tryGetLocalImageReferencePath (target: string) =
    let path, _, _ = splitMarkdownTarget target

    if String.IsNullOrWhiteSpace path || path.StartsWith("#", StringComparison.Ordinal) then
        None
    else
        match Uri.TryCreate(path, UriKind.Absolute) with
        | true, uri when uri.IsFile -> Some uri.LocalPath
        | true, _ -> None
        | false, _ -> Some path

let addAttributes (openingLine: string) (mermaidText: string) : {| Pad: int option; Font: int option; Text:string |} =
    let trimmed = openingLine.Trim()

    if not (startsWithIgnoreCase "```mermaid" trimmed) then
        failwithf "Expected mermaid fence, got: %s" openingLine

    let rest = trimmed.Substring("```mermaid".Length).Trim()

    let parseAttributes (s: string) : Map<string,string> =
        if s = "" then
            Map.empty
        else
            if not (s.StartsWith("{") && s.EndsWith("}")) then
                failwithf "Badly formatted mermaid attributes: %s" openingLine

            let inner = s.Substring(1, s.Length - 2).Trim()

            if inner = "" then
                Map.empty
            else
                inner.Split([|' '; '\t'|], StringSplitOptions.RemoveEmptyEntries)
                |> Array.map (fun part ->
                    let bits = part.Split('=')
                    if bits.Length <> 2 then
                        failwithf "Badly formatted mermaid attribute '%s' in: %s" part openingLine
                    let key = bits.[0].Trim()
                    let value = bits.[1].Trim()
                    if key = "" || value = "" then
                        failwithf "Badly formatted mermaid attribute '%s' in: %s" part openingLine
                    key, value)
                |> Map.ofArray

    let attrs = parseAttributes rest

    let getAttr (attrName: string) =
        match Map.tryFind attrName attrs with
        | None -> None
        | Some v ->
            match Int32.TryParse v with
            | true, n when n > 0 -> Some n
            | _ -> failwithf "Invalid mermaid {attrName} '%s' in: %s" v openingLine

    let fontSize = getAttr "fontSize"
    let paddingOpt = getAttr "padding"


    let unknownAttrs =
        attrs
        |> Map.toList
        |> List.map fst
        |> List.filter (fun k -> k <> "fontSize" && k <> "padding")

    match unknownAttrs with
    | x :: _ ->
        failwithf "Unknown mermaid attribute '%s' in: %s" x openingLine
    | [] ->
        ()

    match fontSize with
    | None ->
        mermaidText
    | Some n ->
        let header = $"""---
config:
  theme: base
  themeVariables:
    fontSize: {n}px
---
"""
        header + "\n" + mermaidText
    |> (fun mmText -> {| Pad=paddingOpt; Font=fontSize; Text=mmText |})





let private addPNGToCacheIfNeeded
    (run: string -> string -> unit)
    (mmdcCmd: string)
    (cacheDir: string)
    (mermaidText: string)
    (hash: string)
    (pad: int)
        : string =

    ensureDir cacheDir

    let pngPath = Path.Combine(cacheDir, hash + ".png")

    if not (File.Exists pngPath) then
        let mmdPath = Path.Combine(cacheDir, hash + ".mmd")
        writeUtf8NoBom mmdPath mermaidText

        let args = $"""-i "{mmdPath}" -o "{pngPath}" -e png -s 3"""
        run mmdcCmd args

        if not (File.Exists pngPath) then
            failwithf "Mermaid CLI did not generate expected PNG: %s" pngPath

        if File.Exists mmdPath then
            File.Delete mmdPath

    if pad <> 0 then addPadding pngPath pad else pngPath


let private writeMermaidAsset
    (run: string -> string -> unit)
    (mmdcCmd: string)
    (paths: MermaidAssetPaths)
    (mermaidText: string)
    (hash: string)
    (pad: int)
    (assetFileName: string)
    : {| AssetRef: string; ImageSize: XYSize |} =

    ensureDir paths.AssetDir

    let png = addPNGToCacheIfNeeded run mmdcCmd paths.AssetCacheDir mermaidText hash pad
    let assetPath = Path.Combine(paths.AssetDir, assetFileName)

    if needsRebuild assetPath [ png ] then
        File.Copy(png, assetPath, true)

    {| AssetRef = toMarkdownAbsolutePath assetPath; ImageSize = SlideImageRendering.getPngSize png |> XYSize.toXYSize |}

/// Pandoc presentationa can start with a YAML block, which we allow to contain global metadata for the presentation. 
/// the blokc has  simplified syntax. it is delimited by `---` lines, and the content inside is parsed per line.
/// each line is expected to be a simple key: value pair, where the key is a single word 
/// and the value is the rest of the line after the first colon, trimmed.
/// This function extracts the lines of that block, if it exists, as a map of keys/values, without the delimiters.
/// All keys are lowercased.
let private getYamlFrontMatterMap (src: string) : Map<string,string> =
    let isYamlDelimiter (line: string) : bool =
            line = "---"
    
    src
    |> normaliseNewlines
    |> fun s -> s.Split('\n') 
    |> Array.map (fun l -> l.Trim())
    |> Array.filter (fun line -> line.StartsWith "<!-" |> not) // ignore HTML comments, as they may contain colons and other things that would break the simple YAML parsing, and front matter should be before any content including comments.
    |> Array.toList
    |> List.takeWhile (fun line -> not <| line.StartsWith "#") // stop if we hit a markdown header, as front matter should be before any content
    |> List.skipWhile (isYamlDelimiter >> not)
    |> splitBeforeBy (fun line -> line = "---")
    |> function | [(_hdr :: yamlBlock) ; _rest ] ->
                    yamlBlock
                    |> List.map (fun s -> s.Split ":")
                    |> List.collect (function | [| key; value |] -> [key.Trim().ToLower(), value.Trim()]
                                              | _ -> [])
                    |> Map.ofList
                | _ -> Map.empty // anything else is not a valid YAML block.

let private tryFindYamlString (yaml: Map<string, string>) (key: string) : string option =
    Map.tryFind key yaml

let private tryFindYamlInt (yaml: Map<string, string>) (key: string) : int option =
    match Map.tryFind key yaml with
    | Some v ->
        match Int32.TryParse v with
        | true, n -> Some n
        | _ -> failwithf "Invalid integer value for YAML key '%s': %s" key v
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
        | _ -> failwithf "Invalid boolean value for YAML key '%s': %s" key v
    | None ->
        None

let private tryFindYamlBool (yaml: Map<string, string>) (key: string) : bool =
    tryFindYamlBoolOpt yaml key |> Option.defaultValue false

let private deckMetaOverridesFromYaml (yaml: Map<string, string>) : DeckMetaOverrides =
    { DeckMetaOverrides.empty with
        AuthorOverride = tryFindYamlString yaml "author"
        TitleOverride = tryFindYamlString yaml "title"
        SubtitleOverride = tryFindYamlString yaml "subtitle"
        FooterTextOverride = tryFindYamlString yaml "footer"
        GlobalTextFontSizeOverride = tryFindYamlInt yaml "textfontsize"
        GlobalTextSubListFontSizeOverride = tryFindYamlInt yaml "textsublistfontsize"
        GlobalTableFontSizeOverride = tryFindYamlInt yaml "tablefontsize"
        GlobalMermaidFontSizeOverride = tryFindYamlInt yaml "mermaidfontsize"
        GlobalMermaidMinScaledFontSizeOverride = tryFindYamlInt yaml "mermaidminfontsize"
        GlobalMermaidMaxInputFontSizeOverride = tryFindYamlInt yaml "mermaidmaxfontsize"
        AutoCorrectWarningsOverride = tryFindYamlBoolOpt yaml "autocorrectwarnings" }

let getYamlTreeDir inputMdPath =
    File.ReadAllText(inputMdPath, Encoding.UTF8)
    |> getYamlFrontMatterMap
    |> Map.tryFind "treedir"
    |> Option.filter (fun treeDir -> not (String.IsNullOrWhiteSpace treeDir))
                    
                
/// Create Pandoc Markdown syntax for two columns, given the content of each column as a list of ParseOutput.
/// the returned value is a list of ParseOutput representing the full markdown for the two columns, 
/// including the necessary column markers.
let twoColumnMD (col1: ParseOutput list) (col2: ParseOutput list) : ParseOutput list =
    let colMark (s:string) = 
        ":::" + if s = "" then "" else " " + s
        |> MDLine
    let column colContent = 
        [ colMark "column" ] @ colContent @ [ colMark "" ]
    [
        [ colMark "columns" ]
        column col1
        column col2
        [ colMark "" ]
    ] 
    |> List.concat

let processSlideContent (content: ParseOutput list) : ParseOutput list =
    content
    |> splitBeforeBy _.IsHeader
    |> List.map (function
        | [] -> [] // should not happen, as splitBeforeBy should not produce empty lists
        | MDSection h :: rest -> 
            MDSection h :: List.filter (function |MetaData _ -> true | _ -> false) rest // delete content below section headers except metadata.
        | (MDHeader h :: slideBody) as slide  ->
            slideBody
            |> splitBeforeBy (function  | MDRule -> true | _ -> false)
            |> fun cols ->
                match cols.Length with 
                | 2 -> 
                    // one MDRule => create Pandown two column syntax. The rule is removed.
                    MDHeader h :: twoColumnMD cols[0] (List.tail cols[1]) 
                | 0 -> slide // no change if no rules
                | _ -> slide // more than one column is not supported, so just return the slide unmodified
        | chunk -> chunk) // this could be the first "title" slide with no header.
        |> List.concat // flatten the list of lists back into a single list of ParseOutput                        


/// Collect the mermaid headers with the subsequent mermaid block lines,
/// replacing them in the output with MermaidBlock values containing the full mermaid text and its hash.
/// Note that mermaid block text will always be parsed as MDlines first, 
/// so this function looks for MermaidBlock values as markers of the start of a mermaid block, 
/// then collects the following MDLines until it finds the closing ``` line.
let collectMermaidBlocks (metaL: ParseOutput list) : ParseOutput list =
    let rec loop acc remaining =
        match remaining with
        | [] -> List.rev acc
        | MermaidBlock{MermaidText=openingLine} :: rest ->
            /// is the line a mermaid content line true or the closing ``` false?
            /// Note that headers here are errors - they are not valid Mermaid.
            let isMMDLine l = 
                match l with
                | MDLine s when s = "```" -> false
                | MDLine s -> true
                | b -> failwithf "Unexpected Line in mermaid block content: %A" b
            let afterMMD = 
                List.skipWhile isMMDLine rest
            let mmdBlockText = 
                List.takeWhile isMMDLine rest
                |> List.collect (function | MDLine s -> [s] 
                                          | l -> failwithf "Unexpected Line in mermaid block content: %A" l)
                |> String.concat "\n"
            match afterMMD with
            | [] -> failwith "Unterminated ```mermaid block in markdown."
            | _ :: rs  ->
                let mm = addAttributes openingLine mmdBlockText
                let mmDetails = {
                    MermaidText=mm.Text;
                    Hash = getHash256 mm.Text;
                    FontSizePxOpt = mm.Font;
                    PaddingPxOpt = mm.Pad
                    }
                loop (MermaidBlock mmDetails :: acc) rs               
        | line :: rest -> loop (line :: acc) rest
    loop [] metaL



/// Parse markdown into a sequence of ParseOutput.
/// Lines are individually parsed as metadata, headings, mermaid block starts, or normal lines.
/// Mermaid blocks are then recognised as: start line (```mermaid with optional attributes), content lines, end line (```).
let parseMarkdown (src: string) : ParseOutput list =
    let lines =
        src
        |> normaliseNewlines
        |> fun s -> s.Split('\n') |> Array.toList
    let parsed =
        ({| Fence = None; Lines = [] |}, lines)
        ||> List.fold (fun state line ->
                let trimmed = line.Trim()
                let addPlainLine nextFence =
                    {| Fence = nextFence
                       Lines = MDLine line :: state.Lines |}

                match state.Fence with
                | Some "mermaid" ->
                    if trimmed = "```" then addPlainLine None
                    else addPlainLine state.Fence
                | Some _ ->
                    if trimmed = "```" then addPlainLine None
                    else addPlainLine state.Fence
                | None ->
                    match trimmed with
                    | "---" -> {| state with Lines = MDRule :: state.Lines |}
                    | StartsWith "```mermaid" _ as mermaidFence ->
                        let mmBlock = { 
                            MermaidText = mermaidFence
                            Hash = ""
                            FontSizePxOpt = None
                            PaddingPxOpt = None
                            }
                        {| Fence = Some "mermaid"
                           Lines = MermaidBlock mmBlock :: state.Lines |}
                    | StartsWith "```" _ ->
                        addPlainLine (Some "code")
                    | _ ->
                        match tryParseVSpaceLine line with
                        | Some(lineUnits, isDefault) ->
                            {| state with Lines = VSpace(lineUnits, isDefault) :: state.Lines |}
                        | None ->
                            match trimmed with
                            | StartsWith "#" (MatchesNot '#' _) ->
                                {| state with Lines = MDSection line :: state.Lines |}
                            | StartsWith "##" (MatchesNot '#' _) ->
                                {| state with Lines = MDHeader line :: state.Lines |}
                            | StartsWith "<!--" (EndsWith "-->" s) ->
                                {| state with Lines = (parseMetaLine s |> MetaData) :: state.Lines |}
                            | _ ->
                                addPlainLine None)
    if parsed.Fence = Some "mermaid" then failwith "Unterminated ```mermaid block in markdown."
    parsed.Lines
    |> List.rev
    |> collectMermaidBlocks
    

let private validateLeadingSlideMetadata (md: SlideMeta) =
   if  {md with Tree = None; StartIndex = None} <> SlideMeta.empty
   then
        failwith "Metadata before the first slide header only supports 'tree', 'treewidth', and 'startindex'."


/// Extract slide metadata comments from the parsed markdown.
/// there should be at most one metadata comment per slide, and it should come after the header for the slide,
/// except that a metadata comment before the first header applies to an optional untitled first slide.
let private slideCommentMetadataFromParsed (parsed: ParseOutput list) : (int * SlideMeta) list =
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
    | [] -> slideLines |> List.map (function | (n, MetaData md) -> n, md 
                                             | _ -> failwith "What? Expected MetaData")
    | (n,md) :: _ -> failwithf $"Multiple metadata comments found for slide {n}"

type private SlideBlockItem =
    | BlockText of string
    | BlockOther

type private SlideBlockKind =
    | Eligible
    | Table
    | Ineligible

type private SlideUnit =
    | Block of SlideBlockKind
    | Marker of lineUnits: decimal * isDefault: bool

type private SlideBoundaryState =
    { ActiveDefault: decimal option
      PendingMarker: (decimal * bool) option
      PrevKind: SlideBlockKind option
      PrevEligibleIndex: int option
      EligibleCount: int
      Tweaks: ParagraphVSpace list }

let private isColumnMarkerLine (line: string) =
    let trimmed = line.Trim()
    trimmed = ":::" || startsWithIgnoreCase "::: " trimmed

let private tableSeparatorPattern =
    Regex("^\|?(?:\s*:?-{3,}:?\s*\|)+\s*:?-{3,}:?\s*\|?$", RegexOptions.Compiled)

let private isTableBlock (lines: string list) =
    let nonBlank = lines |> List.map _.Trim() |> List.filter ((<>) "")

    match nonBlank with
    | header :: separator :: _ when header.Contains "|" && tableSeparatorPattern.IsMatch separator ->
        true
    | _ ->
        false

let private classifySlideBlock (items: SlideBlockItem list) =
    match items with
    | [] ->
        Ineligible
    | _ when items |> List.exists (function | BlockOther -> true | _ -> false) ->
        Eligible
    | _ ->
        let lines =
            items
            |> List.choose (function | BlockText line -> Some line | BlockOther -> None)

        if lines |> List.forall isColumnMarkerLine then Ineligible
        elif isTableBlock lines then Table
        else Eligible

let private slideItemsByNumber (parsed: ParseOutput list) =
    let folder (currentSlide, acc) item =
        match item with
        | MDHeader _ | MDSection _ ->
            let nextSlide = currentSlide + 1
            nextSlide, (nextSlide, item) :: acc
        | _ ->
            if currentSlide = 0 then
                currentSlide, acc
            else
                currentSlide, (currentSlide, item) :: acc

    ((0, []), parsed)
    ||> List.fold folder
    |> snd
    |> List.rev
    |> List.groupBy fst
    |> List.map (fun (slideNumber, items) -> slideNumber, items |> List.map snd)

let private slideUnitsFromItems (items: ParseOutput list) =
    let flushBlock current acc =
        match current with
        | [] -> acc
        | _ -> Block(classifySlideBlock (List.rev current)) :: acc

    let rec loop current acc remaining =
        match remaining with
        | [] ->
            flushBlock current acc |> List.rev
        | VSpace(lineUnits, isDefault) :: rest ->
            loop [] (Marker(lineUnits, isDefault) :: flushBlock current acc) rest
        | MDLine line :: rest when String.IsNullOrWhiteSpace line ->
            loop [] (flushBlock current acc) rest
        | MDLine line :: rest ->
            loop (BlockText line :: current) acc rest
        | MermaidBlock _ :: rest ->
            loop (BlockOther :: current) acc rest
        | MDRule :: rest ->
            loop [] (Block Ineligible :: flushBlock current acc) rest
        | MDHeader _ :: rest
        | MDSection _ :: rest
        | MetaData _ :: rest ->
            loop [] (flushBlock current acc) rest

    loop [] [] items

let private slideVSpaceFromItems (items: ParseOutput list) =
    let initialState =
        { ActiveDefault = None
          PendingMarker = None
          PrevKind = None
          PrevEligibleIndex = None
          EligibleCount = 0
          Tweaks = [] }

    let folder state unit =
        match unit with
        | Marker(lineUnits, isDefault) ->
            { state with PendingMarker = Some(lineUnits, isDefault) }
        | Block kind ->
            let nextEligibleCount =
                match kind with
                | Eligible -> state.EligibleCount + 1
                | _ -> state.EligibleCount

            let effectiveLineUnits =
                match state.PendingMarker with
                | Some(lineUnits, _) -> Some lineUnits
                | None -> state.ActiveDefault

            let tweaks =
                match state.PrevKind, state.PrevEligibleIndex, kind, state.PendingMarker, effectiveLineUnits with
                | prevKind, None, Eligible, Some(lineUnits, _), _ when prevKind <> Some Table ->
                    { BoundaryIndex = 0
                      Region = Sole
                      LineUnits = lineUnits }
                    :: state.Tweaks
                | Some Eligible, Some boundaryIndex, Eligible, _, Some lineUnits ->
                    { BoundaryIndex = boundaryIndex
                      Region = Sole
                      LineUnits = lineUnits }
                    :: state.Tweaks
                | _ ->
                    state.Tweaks

            let activeDefault =
                match state.PendingMarker, state.PrevKind with
                | Some(lineUnits, true), Some _ -> Some lineUnits
                | _ -> state.ActiveDefault

            let prevEligibleIndex =
                match kind with
                | Eligible -> Some nextEligibleCount
                | _ -> None

            { ActiveDefault = activeDefault
              PendingMarker = None
              PrevKind = Some kind
              PrevEligibleIndex = prevEligibleIndex
              EligibleCount = nextEligibleCount
              Tweaks = tweaks }

    let finalState =
        items
        |> slideUnitsFromItems
        |> List.fold folder initialState

    List.rev finalState.Tweaks, finalState.ActiveDefault

let private slideVSpaceFromParsed (parsed: ParseOutput list) =
    slideItemsByNumber parsed
    |> List.choose (fun (slideNumber, items) ->
        let tweaks, defaultLineUnits = slideVSpaceFromItems items

        if tweaks.IsEmpty && defaultLineUnits.IsNone then None
        else
            Some(slideNumber, tweaks, defaultLineUnits))

let private headingTitleText (line: string) =
    line.Trim().TrimStart('#').Trim()

let private slidePositionsFromParsed (parsed: ParseOutput list) : (int * SlidePosition) list =
    let folder (currentSlide, sectionsBefore, acc) item =
        match item with
        | MDSection _ ->
            let nextSlide = currentSlide + 1
            let pos =
                { SectionslidesBefore = sectionsBefore
                  TitleText = None }

            nextSlide, sectionsBefore + 1, (nextSlide, pos) :: acc
        | MDHeader line ->
            let nextSlide = currentSlide + 1
            let pos =
                { SectionslidesBefore = sectionsBefore
                  TitleText = Some(headingTitleText line) }

            nextSlide, sectionsBefore, (nextSlide, pos) :: acc
        | _ ->
            currentSlide, sectionsBefore, acc

    ((0, 0, []), parsed)
    ||> List.fold folder
    |> fun (_, _, positions) -> List.rev positions




let private classifyPlaceHolderContent (items: ParseOutput list) : MainPlaceHolderContent =
    let nonBlankItems =
        items
        |> List.filter (function
            | MDLine line when String.IsNullOrWhiteSpace line -> false
            | _ -> true)

    match nonBlankItems with
    | [ MermaidBlock mmd ] ->
        MermaidHolder (mmd, nonBlankItems)
    | _ when nonBlankItems |> List.forall (function | MDLine _ -> true | _ -> false) ->
        TextHolder items
    | _ ->
        OtherContent items

let private slideLayoutFromItems (slideNumber: int) (items: ParseOutput list) : PlaceHolderLayout =
    let removeInitialBlanks items =
        items
        |> List.skipWhile (function | MDLine s when String.IsNullOrWhiteSpace s -> true
                                    | _ -> false)


    match removeInitialBlanks items with
    | MDSection title :: rest when removeInitialBlanks rest = [] -> 
        Section title
    | MDSection line :: rest ->
        failwithf $"Section slide {slideNumber}:{line} contains unexpected content {rest} below the section heading." 
    | MDHeader hdr :: rest  ->
        match splitBeforeBy (function | MDRule -> true | _ -> false) rest with
        | [ lhsItems; (_rule :: rhsItems) ] ->
            TwoColumn(classifyPlaceHolderContent lhsItems, classifyPlaceHolderContent rhsItems)
        | [ bodyItems ] ->
            OneColumn(classifyPlaceHolderContent items)
        | [] ->
            OneColumn(OtherContent [])
        | chunks ->
            failwithf $"Slide {slideNumber}{hdr} contains more than one horizontal rule, which is not supported." 
    | _ ->
        failwithf $"Expected logical slide {slideNumber} to start with a slide or section header."

let private buildDeck (yaml: Map<string, string>) (parsed: ParseOutput list) (assetSummaries: (string * int) list) : Deck =
    let slideMetaMap =
        slideCommentMetadataFromParsed parsed
        |> List.choose (fun (slideNumber, slideMeta) ->
            if slideNumber > 0 then Some(slideNumber, slideMeta) else None)
        |> Map.ofList

    let slideSpacingMap =
        slideVSpaceFromParsed parsed
        |> List.map (fun (slideNumber, tweaks, defaultLineUnits) ->
            slideNumber, (tweaks, defaultLineUnits))
        |> Map.ofList

    let slidePositionMap =
        slidePositionsFromParsed parsed
        |> Map.ofList

    let slides =
        parsed
        |> List.filter (function | MetaData _ -> false | _ -> true)
        |> slideItemsByNumber
        |> List.map (fun (slideNumber, items) ->
            let paragraphVSpace, defaultParagraphVSpace =
                slideSpacingMap
                |> Map.tryFind slideNumber
                |> Option.defaultValue ([], None)

            { SlideNumber = slideNumber
              SlideMeta = slideMetaMap |> Map.tryFind slideNumber
              SlideTitle = items |> List.tryPick (function | MDHeader line -> Some(headingTitleText line) | _ -> None)
              SlideInfo =
                { ParagraphVSpace = paragraphVSpace
                  DefaultParagraphVSpace = defaultParagraphVSpace
                  SlidePosition = slidePositionMap |> Map.tryFind slideNumber |> Option.defaultValue ResolvedOutputSlideData.emptyPosition }
              Layout = slideLayoutFromItems slideNumber items
            })

    { Slides = slides
      HasTitleSlide = not (Map.isEmpty yaml)
      DeckMeta = DeckMetaData.applyOverrides (deckMetaOverridesFromYaml yaml) DefaultParameters.deckDefaults
      DeckInfo = DeckInfo.empty
      AssetSummaries = assetSummaries }

let resolvedOutputSlideDataMap (deck: Deck) : Map<int, ResolvedOutputSlideData> =
    deckResolvedOutputSlideDataMap deck

let slidePositionsMap (deck: Deck) : Map<int, SlidePosition> =
    deckSlidePositionsMap deck

let getMarkdownImageReferences (parsed: ParseOutput list) =
    parsed
    |> List.collect (function
        | MDLine line -> getImageReferenceTargets line
        | MDHeader line -> getImageReferenceTargets line
        | MDSection line -> getImageReferenceTargets line
        | MDRule
        | VSpace _
        | MermaidBlock _
        | MetaData _ -> [])





/// Update PNG cache dir from parse output, and return markdown
/// with Mermaid blocks replaced by image references.
let updateMermaidAssets
    (run: string -> string -> unit)
    (mmdcCmd: string)
    (paths: MermaidAssetPaths)
    (parsed: ParseOutput list)
    : string * (string * int) list *  (string * MermaidGenDetails) list =

    let getMmdDetails (imageSize: XYSize) (mmd: MermaidBlockInfo) : MermaidGenDetails =
        { MSize = imageSize
          MFontSize = mmd.FontSizePxOpt 
          MPadding = mmd.PaddingPxOpt |> Option.defaultValue 0}

    let mermaidCount, renderedLines, details =
        ((0, [], []), parsed |> processSlideContent)
        ||> List.fold (fun (mermaidIndex, acc, details) item ->
            match item with
            | MermaidBlock mmd ->
                let nextIndex = mermaidIndex + 1
                let indexText = nextIndex.ToString("000")
                let assetName = $"mermaid_{indexText}.png"
                let asset = writeMermaidAsset run mmdcCmd paths mmd.MermaidText mmd.Hash (mmd.PaddingPxOpt |> Option.defaultValue 0) assetName
                let item' = mmd.Hash, getMmdDetails asset.ImageSize mmd 
                nextIndex, Some $"![]({asset.AssetRef})":: acc, item' :: details
            | MDLine line -> mermaidIndex, Some(rewriteImageReferences paths line) :: acc, details
            | MDHeader line -> mermaidIndex, Some(rewriteImageReferences paths line):: acc, details
            | MDSection line -> mermaidIndex, Some(rewriteImageReferences paths line):: acc, details
            | MDRule -> mermaidIndex, Some "---" :: acc, details
            | VSpace _ -> mermaidIndex, Some "":: acc, details
            | MetaData _ -> mermaidIndex, None :: acc, details)


    let markdown =
        renderedLines
        |> List.rev
        |> List.choose id
        |> String.concat "\n"


    let assetSummaries =
        [
            if mermaidCount > 0 then
                "embedded Mermaid", mermaidCount
        ]

    markdown, assetSummaries, details

/// Full wrapper:
/// - parse markdown
/// - update hashed PNG directory
/// - return rendered markdown with Mermaid replaced by image refs
/// - extract per-slide metadata
let preprocessMarkdown
        (run: string -> string -> unit)
        (mmdcCmd: string)
        (paths: MermaidAssetPaths)
        (inputMdPath: string)
    : SourceData =
    let src = File.ReadAllText(inputMdPath, Encoding.UTF8)
    let yaml = getYamlFrontMatterMap src
    let parsed = src |> parseMarkdown
    let markdown, assetSummaries, mmdDetails = updateMermaidAssets run mmdcCmd paths parsed
    let deck = buildDeck yaml parsed assetSummaries

    { Deck = deck
      Markdown = markdown 

      ParsedMarkdown = parsed
      ResolvedSlideData = []
      MermaidBlockInfo = mmdDetails }




