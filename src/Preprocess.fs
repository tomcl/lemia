module Preprocess
open System
open System.IO
open System.Text
open System.Security.Cryptography
open System.Diagnostics
open BuildTypes
open SlideImage

let magickCmd = "magick" // ImageMagick added to system Path




//// Runs a command and captures its output, printing it to the console. Throws an exception if the command fails.
let run cmd args =
    let psi = ProcessStartInfo()
    psi.FileName <- cmd
    psi.Arguments <- args
    psi.UseShellExecute <- false
    psi.RedirectStandardOutput <- true
    psi.RedirectStandardError <- true
    psi.CreateNoWindow <- true

     // printfn ">> %s %s" cmd args

    use p = new Process()
    p.StartInfo <- psi

    p.Start() |> ignore

    let stdout = p.StandardOutput.ReadToEnd()
    let stderr = p.StandardError.ReadToEnd()

    p.WaitForExit()

    if not (String.IsNullOrWhiteSpace stdout) then
        printfn "%s" stdout

    if not (String.IsNullOrWhiteSpace stderr) then
        eprintfn "%s" stderr

    if p.ExitCode <> 0 then
        failwithf "Command failed with exit code %d: %s %s" p.ExitCode cmd args

let getPaddedName (inputPng: string) (pad: int) =
    inputPng.[.. inputPng.Length - 5] + $"_padded{pad}.png"

/// pad is the number of pixels to add as padding on each side of the image. 
/// The total increase in dimensions will be 2*pad in width and height.
/// Adds padding to a PNG file using ImageMagick, saving it with a modified name.
/// The output file is named by appending `_padded{pad}` before the `.png` extension.
/// If the padded file already exists, it is returned without modification.
let addPadding
    (run: string -> string -> unit)
    (magickCmd: string)
    (inputPng: string)
    (pad: int) =
    let outputPng = getPaddedName inputPng pad

    let w, h = getPngSize inputPng

    let padX = (w * pad) / 200   // pad% horizontal
    let padY = (h * pad) / 200   // pad% vertical

    if File.Exists outputPng then
        outputPng
    else
        let args = $""" "{inputPng}" -bordercolor white -border {padX}x{padY} "{outputPng}" """
        run magickCmd args
        outputPng
let getHash256 (text: string) : string =
    use sha = SHA256.Create()
    let bytes = Encoding.UTF8.GetBytes(text)
    let hash = sha.ComputeHash(bytes)
    hash
    |> Array.map (fun b -> b.ToString("x2"))
    |> String.concat ""

let writeUtf8NoBom (path: string) (text: string) =
    let enc = UTF8Encoding(false)
    File.WriteAllText(path, text, enc)

let ensureDir (dir: string) =
    if not (String.IsNullOrWhiteSpace dir) then
        Directory.CreateDirectory(dir) |> ignore



let addPNGToDirIfNeeded
    (run: string -> string -> unit)
    (mmdcCmd: string)
    (pngDir: string)
    (mermaidText: string)
    (hash: string)
    (pad: int)
    : string =

    ensureDir pngDir

    let pngPath = Path.Combine(pngDir, hash + ".png")

    if not (File.Exists pngPath) then
        let mmdPath = Path.Combine(pngDir, hash + ".mmd")
        writeUtf8NoBom mmdPath mermaidText

        let args = $"""-i "{mmdPath}" -o "{pngPath}" -e png -s 3"""
        printfn "Generating Mermaid PNG: %s" pngPath
        run mmdcCmd args

        if not (File.Exists pngPath) then
            failwithf "Mermaid CLI did not generate expected PNG: %s" pngPath

        if File.Exists mmdPath then
            File.Delete mmdPath
    if pad <> 0 then addPadding run magickCmd pngPath pad  else pngPath
    |> Path.GetFileName // return just the filename

let normaliseNewlines (s: string) =
    s.Replace("\r\n", "\n").Replace("\r", "\n")



let addAttributes (openingLine: string) (mermaidText: string) : int option * string =
    let trimmed = openingLine.Trim()

    if not (trimmed.StartsWith("```mermaid")) then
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
            match Int32.TryParse(v) with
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
    |> (fun mmText -> paddingOpt, mmText)

/// Parse markdown into a sequence of:
/// - MDLine line
/// - MermaidLines(mermaidText, hash)
///
/// Mermaid fences are expected to be:
/// ```mermaid
/// ...
/// ```

let private tryParseHeader (line: string) : string option =
    let trimmed = line.TrimStart()
    if trimmed.StartsWith("## ") || trimmed.StartsWith("# ") then Some line
    else None

let private tryParseTreeComment (line: string) : TreeSpec option =
    let trimmed = line.Trim()

    if not (trimmed.StartsWith("<!--") && trimmed.EndsWith("-->") && trimmed = line.Trim()) then
        None
    else
        let inner = trimmed.Substring(4, trimmed.Length - 7).Trim()
        if inner = "" then None else

        let parts =
            inner.Split([|' '; '\t'|], StringSplitOptions.RemoveEmptyEntries)
            |> Array.toList

        match parts with
        | [] -> None
        | cmd :: attrs when cmd.Equals("tree", StringComparison.OrdinalIgnoreCase) ->
            let folder (seen: Map<string,string>) (part: string) =
                let bits = part.Split('=')
                if bits.Length <> 2 then
                    failwithf "Badly formatted tree metadata attribute '%s' in: %s" part line
                let key = bits.[0].Trim().ToLowerInvariant()
                let value = bits.[1].Trim()
                if key = "" || value = "" then
                    failwithf "Badly formatted tree metadata attribute '%s' in: %s" part line
                if Map.containsKey key seen then
                    failwithf "Duplicate tree metadata attribute '%s' in: %s" key line
                Map.add key value seen

            let attrsMap = List.fold folder Map.empty attrs

            let unknownAttrs =
                attrsMap
                |> Map.toList
                |> List.map fst
                |> List.filter (fun k -> k <> "index" && k <> "width")

            match unknownAttrs with
            | x :: _ -> failwithf "Unknown tree metadata attribute '%s' in: %s" x line
            | [] -> ()

            let getIntAttr attrName =
                match Map.tryFind attrName attrsMap with
                | None -> None
                | Some v ->
                    match Int32.TryParse(v) with
                    | true, n -> Some n
                    | _ -> failwithf "Invalid tree %s '%s' in: %s" attrName v line

            let index =
                match getIntAttr "index" with
                | None -> None
                | Some n when n >= 0 -> Some n
                | Some n -> failwithf "Tree index must be >= 0, got %d in: %s" n line

            let widthPct =
                match getIntAttr "width" with
                | None -> None
                | Some n when n >= 1 && n <= 100 -> Some n
                | Some n -> failwithf "Tree width must be between 1 and 100, got %d in: %s" n line

            Some { Index = index; WidthPct = widthPct }
        | _ -> None

/// Parse markdown into a sequence of:
/// - MDLine line
/// - MDHeader headingText for lines beginning '# ' or '## '
/// - MermaidBlock(mermaidText, hash, paddingOpt)
/// - TreeMeta treeSpec for lines like <!-- tree index=3 width=33 -->
let parseMarkdown (src: string) : ParseOutput list =
    let lines =
        src
        |> normaliseNewlines
        |> fun s -> s.Split('\n') |> Array.toList

    let rec loop (acc: ParseOutput list) (remaining : string list) =
        match remaining with
        | [] ->
            List.rev acc

        | line :: rest when (line.Trim().StartsWith("```mermaid")) ->
            let rec collectMermaid (mermaidAcc: string list) (rem: string list) =
                match rem with
                | [] ->
                    failwith "Unterminated ```mermaid block in markdown."
                | l :: rs when l.Trim() = "```" ->
                    let paddingOpt,mermaidText =
                        mermaidAcc
                        |> List.rev
                        |> String.concat "\n"
                        |> addAttributes line
                    let hash = getHash256 mermaidText
                    loop (MermaidBlock(mermaidText, hash, paddingOpt) :: acc) rs
                | l :: rs ->
                    collectMermaid (l :: mermaidAcc) rs

            collectMermaid [] rest

        | line :: rest ->
            match tryParseTreeComment line, tryParseHeader line with
            | Some tree, _ -> loop (TreeMeta tree :: acc) rest
            | None, Some headingText -> loop (MDHeader headingText :: acc) rest
            | None, None -> loop (MDLine line :: acc) rest

    loop [] lines

let private slideMetadataFromParsed (parsed: ParseOutput list) : (int * SlideMetadata) list =
    let folder (currentSlideOpt, accRev: (int * SlideMetadata) list) item =
        match item with
        | MDHeader _ ->
            let nextSlide =
                match currentSlideOpt with
                | None -> 1
                | Some n -> n + 1
            let meta = SlideMetadata.empty
            Some nextSlide, (nextSlide, meta) :: accRev

        | TreeMeta tree ->
            match currentSlideOpt, accRev with
            | None, _ ->
                failwith "Tree metadata must appear after the first # or ## slide header."
            | Some slideNo, [] ->
                failwithf "Internal error while applying tree metadata to slide %d." slideNo
            | Some slideNo, (n, meta) :: tail when n = slideNo ->
                match meta.Tree with
                | Some _ -> failwithf "More than one tree metadata comment found on slide %d." slideNo
                | None ->
                    let updated = (n, { meta with Tree = Some tree })
                    Some slideNo, updated :: tail
            | Some slideNo, _ ->
                failwithf "Internal error while applying tree metadata to slide %d." slideNo

        | MDLine _
        | MermaidBlock _ ->
            currentSlideOpt, accRev

    parsed
    |> List.fold folder (None, [])
    |> snd
    |> List.rev


/// Update PNG cache dir from parse output, and return markdown
/// with Mermaid blocks replaced by image references.
let updateMermaidPNGDir
    (run: string -> string -> unit)
    (mmdcCmd: string)
    (pngDir: string)
    (parsed: ParseOutput list)
    : string =

    ensureDir pngDir

    parsed
    |> List.map (function
        | MermaidBlock(text, hash, pad) ->
            let hash' = addPNGToDirIfNeeded run mmdcCmd pngDir text hash (pad |> Option.defaultValue 0)
            Some $"![]({hash'})"
        | MDLine line -> Some line
        | MDHeader line -> Some line
        | TreeMeta _ -> None)
    |> List.choose id
    |> String.concat "\n"

/// Full wrapper:
/// - parse markdown
/// - update hashed PNG directory
/// - return rendered markdown with Mermaid replaced by image refs
/// - extract per-slide metadata
let preprocessMarkdownWithMermaid
        (run: string -> string -> unit)
        (mmdcCmd: string)
        (pngDir: string)
        (inputMdPath: string)
    : PreprocessResult =
    

    let parsed =
        File.ReadAllText(inputMdPath, Encoding.UTF8)
        |> parseMarkdown

    let markdown = updateMermaidPNGDir run mmdcCmd pngDir parsed
    let slideMetadata = slideMetadataFromParsed parsed

    

    { Markdown = markdown
      SlideMetadata = slideMetadata }



