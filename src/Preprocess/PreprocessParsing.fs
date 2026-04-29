module PreprocessParsing

// Line-by-line markdown parser that produces `ParseOutput list` (lines, headers, section
// headers, rules, code blocks, Mermaid blocks, `@@` vertical-spacing markers, and
// metadata comments). Tracks fenced-block state across lines. Consumed by `PreprocessDeck`
// for slide assembly and by `MarkdownCreation` when emitting Pandoc input.

open System
open System.Globalization
open System.IO
open System.Text.RegularExpressions
open AppTypes
open ErrorHandling
open Utilities

type MermaidAssetPaths =
    { AssetDir: string
      SharedAssetDir: string option
      AssetCacheDir: string }

let private imageReferencePattern = Regex("!\[(?<alt>[^\]]*)\]\((?<target>[^)]+)\)", RegexOptions.Compiled)
let private vSpacePattern = Regex("^@@(?<amount>\d+(?:\.\d+)?)(?<isDefault>\*)?$", RegexOptions.Compiled)

let private failMarkdownParse userMessage systemMessage =
    raiseStandardError MarkdownParsingError (Some userMessage) systemMessage

/// Normalizes all newline variants to `\n`.
let normaliseNewlines (s: string) =
    s.Replace("\r\n", "\n").Replace("\r", "\n")

/// Detects if the line is a valid extended markdown vspace command (starting `@@`) and
/// parses the line units, producing a fresh GUID marker so post-processing can replace it
/// with a measured spacer paragraph in the generated PPTX.
let private tryParseVSpaceLine (line: string) =
    let trimmed = line.Trim()
    let m = vSpacePattern.Match trimmed

    if not m.Success then
        None
    else
        match Decimal.TryParse(m.Groups["amount"].Value, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture) with
        | true, amount when amount >= 0m ->
            let markerText = Guid.NewGuid().ToString("N")
            Some(amount, markerText)
        | _ ->
            let message = $"Invalid vertical spacing marker: {line}"
            failMarkdownParse message message

/// Case-insensitive prefix active pattern match - returns the remainder of the string if the prefix matches.
let (|StartsWith|_|) (prefix: string) (s: string) =
    if startsWithIgnoreCase prefix s then Some s[prefix.Length..] else None

/// Case-insensitive suffix active pattern match - returns the leading part of the string if the suffix matches.
let (|EndsWith|_|) (suffix: string) (s: string) =
    if endsWithIgnoreCase suffix s then Some s[..s.Length - suffix.Length-1] else None

/// Case-sensitive character match that returns the remainder of the string if 
/// the first character does not match the given character.
let (|MatchesNot|_|) (ch: char) (s: string) =
    if s.Length = 0 then Some ""
    elif s[0] <> ch then Some s[1..]
    else None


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

let private resolveAssetPath (paths: MermaidAssetPaths) (relPath: string) =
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
            resolveAssetPath paths path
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

/// Rewrites markdown image targets on one line to the absolute asset paths expected by Pandoc.
let rewriteMarkdownImageReferences (paths: MermaidAssetPaths) (line: string) =
    rewriteImageReferences paths line

/// Returns the raw markdown image targets referenced on one line.
let getImageReferenceTargets (line: string) =
    imageReferencePattern.Matches line
    |> Seq.cast<Match>
    |> Seq.map (fun m -> m.Groups["target"].Value)
    |> Seq.toList

/// Returns a local file path for a markdown image target when the target refers to a file rather than a URL or anchor.
/// Local paths are used by the pandoc executable to resolve image references: the images are inserted into the output 
/// presentation by Pandoc.
let tryGetLocalImageReferencePath (target: string) =
    let path, _, _ = splitMarkdownTarget target

    if String.IsNullOrWhiteSpace path || path.StartsWith("#", StringComparison.Ordinal) then
        None
    else
        match Uri.TryCreate(path, UriKind.Absolute) with
        | true, uri when uri.IsFile -> Some uri.LocalPath
        | true, _ -> None
        | false, _ -> Some path

/// Parses supported Mermaid fence attributes and returns them alongside the raw Mermaid body.
/// Rendering-specific front matter is added later so autosizing can choose the final variant.
let addMermaidAttributes (openingLine: string) (mermaidText: string) : {| Scale: float option; Font: int option; Text:string |} =
    let trimmed = openingLine.Trim()

    if not (startsWithIgnoreCase "```mermaid" trimmed) then
        let message = $"Expected mermaid fence, got: {openingLine}"
        failMarkdownParse message message

    let rest = trimmed.Substring("```mermaid".Length).Trim()

    let parseMermaidAttrs (s: string) : Map<string, string> =
        if s = "" then
            Map.empty
        else
            if not (s.StartsWith("{") && s.EndsWith("}")) then
                let message = $"Badly formatted mermaid attributes: {openingLine}"
                failMarkdownParse message message

            let inner = s.Substring(1, s.Length - 2).Trim()

            if inner = "" then
                Map.empty
            else
                inner.Split([|' '; '\t'|], StringSplitOptions.RemoveEmptyEntries)
                |> Array.map (fun part ->
                    let bits = part.Split('=')
                    if bits.Length <> 2 then
                        let message = $"Badly formatted mermaid attribute '{part}' in: {openingLine}"
                        failMarkdownParse message message
                    let key = bits.[0].Trim()
                    let value = bits.[1].Trim()
                    if key = "" || value = "" then
                        let message = $"Badly formatted mermaid attribute '{part}' in: {openingLine}"
                        failMarkdownParse message message
                    key, value)
                |> Map.ofArray

    let tryGetPositiveIntAttr attrName (attrs: Map<string, string>) =
        match Map.tryFind attrName attrs with
        | None -> None
        | Some v ->
            match Int32.TryParse v with
            | true, n when n > 0 -> Some n
            | _ ->
                let message = $"Invalid mermaid {attrName} '{v}' in: {openingLine}"
                failMarkdownParse message message

    let tryGetScaleAttr (attrs: Map<string, string>) =
        match Map.tryFind "scale" attrs with
        | None -> None
        | Some v ->
            match tryParseFloatInvariant v with
            | Some scale when scale >= 1.0 -> Some scale
            | Some _ ->
                let message = $"Mermaid scale must be 1.0 or greater in: {openingLine}. scale adds padding around the diagram, reducing its apparent size — values below 1.0 are not supported."
                failMarkdownParse message message
            | None ->
                let message = $"Invalid mermaid scale '{v}' in: {openingLine}. Expected a number >= 1.0."
                failMarkdownParse message message

    let validateAllowedMermaidAttrs (attrs: Map<string, string>) =
        let unknownAttrs =
            attrs
            |> Map.toList
            |> List.map fst
            |> List.filter (fun k -> k <> "fontSize" && k <> "scale")

        match unknownAttrs with
        | x :: _ ->
            let message = $"Unknown mermaid attribute '{x}' in: {openingLine}"
            failMarkdownParse message message
        | [] -> ()

    let attrs = parseMermaidAttrs rest
    let fontSize = tryGetPositiveIntAttr "fontSize" attrs
    let scaleOpt = tryGetScaleAttr attrs

    validateAllowedMermaidAttrs attrs

    {| Scale = scaleOpt; Font = fontSize; Text = mermaidText |}

/// Collapses supported fenced blocks and their body lines into structured `ParseOutput` entries.
let collectBlocks (metaL: ParseOutput list) : ParseOutput list =
    let rec loop acc remaining =
        match remaining with
        | [] -> List.rev acc
        | MermaidBlock { MermaidText = openingLine } :: rest ->
            let isBlockBodyLine l =
                match l with
                | MDLine s when s = "```" -> false
                | MDLine _ -> true
                | b -> raisePresentationBuildError (UnknownError $"Unexpected line in mermaid block content: {b}")

            let afterMMD = List.skipWhile isBlockBodyLine rest
            let mmdBlockText =
                List.takeWhile isBlockBodyLine rest
                |> List.collect (function | MDLine s -> [ s ] | l -> raisePresentationBuildError (UnknownError $"Unexpected line in mermaid block content: {l}"))
                |> String.concat "\n"

            match afterMMD with
            | [] -> raiseStandardErrorSameMessage MarkdownParsingError "Unterminated ```mermaid block in markdown."
            | _ :: rs ->
                let mm = addMermaidAttributes openingLine mmdBlockText
                let mmDetails =
                    { MermaidText = mm.Text
                      ScaleOpt = mm.Scale
                      FontSizePxOpt = mm.Font }
                loop (MermaidBlock mmDetails :: acc) rs
        | CodeBlock (fenceSuffix, []) :: rest ->
            let isBlockBodyLine l =
                match l with
                | MDLine s when s = "```" -> false
                | MDLine _ -> true
                | b -> raisePresentationBuildError (UnknownError $"Unexpected line in code block content: {b}")

            let afterCode = List.skipWhile isBlockBodyLine rest
            let codeLines =
                List.takeWhile isBlockBodyLine rest
                |> List.collect (function | MDLine s -> [ s ] | l -> raisePresentationBuildError (UnknownError $"Unexpected line in code block content: {l}"))

            match afterCode with
            | [] -> raiseStandardErrorSameMessage MarkdownParsingError "Unterminated ``` block in markdown."
            | _ :: rs ->
                loop (CodeBlock (fenceSuffix, codeLines) :: acc) rs
        | line :: rest ->
            loop (line :: acc) rest

    loop [] metaL

/// Parses markdown source into raw `ParseOutput`, recognizing headers, metadata comments, spacing markers, and Mermaid fences.
/// Supported fenced blocks are left expanded in the returned line-oriented output and can be collapsed later via `collectBlocks`.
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
                    if trimmed = "```" then addPlainLine None else addPlainLine state.Fence
                | Some _ ->
                    if trimmed = "```" then addPlainLine None else addPlainLine state.Fence
                | None ->
                    match trimmed with
                    | "---" -> {| state with Lines = MDRule :: state.Lines |}
                    | StartsWith "```mermaid" _ as mermaidFence ->
                        let mmBlock =
                            { MermaidText = mermaidFence
                              ScaleOpt = None
                              FontSizePxOpt = None }
                        {| Fence = Some "mermaid"
                           Lines = MermaidBlock mmBlock :: state.Lines |}
                    | StartsWith "```" _ ->
                        let fenceSuffix = trimmed.Substring(3)
                        {| Fence = Some "code"
                           Lines = CodeBlock (fenceSuffix, []) :: state.Lines |}
                    | _ ->
                        match tryParseVSpaceLine line with
                        | Some(lineUnits, markerText) ->
                            {| state with Lines = VSpace(lineUnits, markerText) :: state.Lines |}
                        | None ->
                            match trimmed with
                            | StartsWith "#" (MatchesNot '#' _) ->
                                {| state with Lines = MDSection line :: state.Lines |}
                            | StartsWith "##" (MatchesNot '#' _) ->
                                {| state with Lines = MDHeader line :: state.Lines |}
                            | StartsWith "<!--!" _ ->                               
                                {| state with Lines = state.Lines |}
                            | StartsWith "<!--" (EndsWith "-->" s) 
                            | StartsWith "%%" s ->
                                {| state with Lines = (PreprocessMetadata.parseMetaLine s |> MetaData) :: state.Lines |}
                            | _ ->
                                addPlainLine None)

    if parsed.Fence = Some "mermaid" then
        raiseStandardErrorSameMessage MarkdownParsingError "Unterminated ```mermaid block in markdown."

    parsed.Lines
    |> List.rev

