module PreprocessParsing

open System
open System.Globalization
open System.IO
open System.Text.RegularExpressions
open BuildTypes
open Utilities

type MermaidAssetPaths =
    { AssetDir: string
      SharedAssetDir: string option
      AssetCacheDir: string }

let private imageReferencePattern = Regex("!\[(?<alt>[^\]]*)\]\((?<target>[^)]+)\)", RegexOptions.Compiled)
let private vSpacePattern = Regex("^@@(?<amount>\d+(?:\.\d+)?)(?<isDefault>\*)?$", RegexOptions.Compiled)

/// Normalizes all newline variants to `\n`.
let normaliseNewlines (s: string) =
    s.Replace("\r\n", "\n").Replace("\r", "\n")

/// Detects if the line is a valid extended markdown vspace command (starting `@@`) and 
/// parses the line units and default marker if so.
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
/// Rendering-specific front matter is added later so path-2 autosizing can choose the final variant.
let addMermaidAttributes (openingLine: string) (mermaidText: string) : {| Scale: float option; Font: int option; Text:string |} =
    let trimmed = openingLine.Trim()

    if not (startsWithIgnoreCase "```mermaid" trimmed) then
        failwithf "Expected mermaid fence, got: %s" openingLine

    let rest = trimmed.Substring("```mermaid".Length).Trim()

    let parseMermaidAttrs (s: string) : Map<string, string> =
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

    let tryGetPositiveIntAttr attrName (attrs: Map<string, string>) =
        match Map.tryFind attrName attrs with
        | None -> None
        | Some v ->
            match Int32.TryParse v with
            | true, n when n > 0 -> Some n
            | _ -> failwithf "Invalid mermaid {attrName} '%s' in: %s" v openingLine

    let tryGetScaleAttr (attrs: Map<string, string>) =
        match Map.tryFind "scale" attrs with
        | None -> None
        | Some v ->
            match Double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture) with
            | true, scale when scale >= 1.0 -> Some scale
            | _ -> failwithf "Invalid mermaid scale '%s' in: %s" v openingLine

    let validateAllowedMermaidAttrs (attrs: Map<string, string>) =
        let unknownAttrs =
            attrs
            |> Map.toList
            |> List.map fst
            |> List.filter (fun k -> k <> "fontSize" && k <> "scale")

        match unknownAttrs with
        | x :: _ -> failwithf "Unknown mermaid attribute '%s' in: %s" x openingLine
        | [] -> ()

    let attrs = parseMermaidAttrs rest
    let fontSize = tryGetPositiveIntAttr "fontSize" attrs
    let scaleOpt = tryGetScaleAttr attrs

    validateAllowedMermaidAttrs attrs

    {| Scale = scaleOpt; Font = fontSize; Text = mermaidText |}

/// Converts two parsed content columns into explicit Pandoc column markers.
/// Only ued by legacy Path-1.
let private twoColumnMD (col1: ParseOutput list) (col2: ParseOutput list) : ParseOutput list =
    let colMark (s: string) =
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

/// Rewrites parsed slide bodies into the Markdown form expected by later Pandoc generation.
/// This is only used in legacy Path-1. Path-2 rewrites parsed slides to Layout - and from that
/// to Pandoc markdown.
let processSlideContent (content: ParseOutput list) : ParseOutput list =
    content
    |> splitBeforeBy _.IsHeader
    |> List.map (function
        | [] -> []
        | MDSection h :: rest ->
            MDSection h :: List.filter (function | MetaData _ -> true | _ -> false) rest
        | (MDHeader h :: slideBody) as slide ->
            slideBody
            |> splitBeforeBy (function | MDRule -> true | _ -> false)
            |> fun cols ->
                match cols.Length with
                | 2 -> MDHeader h :: twoColumnMD cols[0] (List.tail cols[1])
                | 0 -> slide
                | _ -> slide
        | chunk -> chunk)
    |> List.concat

/// Collapses Mermaid fence lines and their body lines into single `MermaidBlock` entries.
let collectMermaidBlocks (metaL: ParseOutput list) : ParseOutput list =
    let rec loop acc remaining =
        match remaining with
        | [] -> List.rev acc
        | MermaidBlock { MermaidText = openingLine } :: rest ->
            let isMMDLine l =
                match l with
                | MDLine s when s = "```" -> false
                | MDLine _ -> true
                | b -> failwithf "Unexpected Line in mermaid block content: %A" b

            let afterMMD = List.skipWhile isMMDLine rest
            let mmdBlockText =
                List.takeWhile isMMDLine rest
                |> List.collect (function | MDLine s -> [ s ] | l -> failwithf "Unexpected Line in mermaid block content: %A" l)
                |> String.concat "\n"

            match afterMMD with
            | [] -> failwith "Unterminated ```mermaid block in markdown."
            | _ :: rs ->
                let mm = addMermaidAttributes openingLine mmdBlockText
                let mmDetails =
                    { MermaidText = mm.Text
                      ScaleOpt = mm.Scale
                      FontSizePxOpt = mm.Font }
                loop (MermaidBlock mmDetails :: acc) rs
        | line :: rest ->
            loop (line :: acc) rest

    loop [] metaL

/// Parses markdown source into raw `ParseOutput`, recognizing headers, metadata comments, spacing markers, and Mermaid fences.
/// Mermaid fences are left expanded in the returned line-oriented output and can be collapsed later via `collectMermaidBlocks`.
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
                                {| state with Lines = (PreprocessMetadata.parseMetaLine s |> MetaData) :: state.Lines |}
                            | _ ->
                                addPlainLine None)

    if parsed.Fence = Some "mermaid" then failwith "Unterminated ```mermaid block in markdown."

    parsed.Lines
    |> List.rev

/// Returns the original markdown text for parse items that preserve a direct markdown line.
let tryGetMarkdownText = function
    | MDLine line
    | MDHeader line
    | MDSection line -> Some line
    | _ -> None

/// Serializes the path-1 parsed markdown stream back into markdown text after Mermaid blocks have been replaced by links.
let parseOutputToMarkdownPath1 (paths: MermaidAssetPaths) (processed: ParseOutput list) =
    processed
    |> List.choose (fun item ->
        item
        |> tryGetMarkdownText
        |> Option.map (rewriteMarkdownImageReferences paths)
        |> Option.orElseWith (fun () ->
            match item with
            | MDRule -> Some "---" //should never happen since rules will have been converted  to columns, but just in case...
            | VSpace _ -> Some "" // path-1 doe snot properly deal with vspace.
            | MetaData _ -> None
            | MermaidBlock _ -> failwith "Mermaid blocks should have been replaced by markdown image links before rendering."
            | _ -> failwithf "What?? Can't happen"))
    |> String.concat "\n"
