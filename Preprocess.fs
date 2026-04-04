module Preprocess
open System
open System.IO
open System.Text
open System.Security.Cryptography
open System.Diagnostics
open System.Drawing

let magickCmd = "magick" // ImageMagick added to system Path


let getPngSize (path: string) =
    use img = Image.FromFile(path)
    img.Width, img.Height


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

    if File.Exists outputPng then
        outputPng
    else
        let args = $""" "{inputPng}" -bordercolor white -border {pad} "{outputPng}" """
        run magickCmd args
        outputPng

type ParseOutput =
    | MDLine of line:string
    | MermaidBlock of mermaidText:string * hash:string

let normaliseNewlines (s: string) =
    s.Replace("\r\n", "\n").Replace("\r", "\n")

let getHash256 (text: string) : string =
    use sha = SHA256.Create()
    let bytes = Encoding.UTF8.GetBytes(text)
    let hash = sha.ComputeHash(bytes)
    hash
    |> Array.map (fun b -> b.ToString("x2"))
    |> String.concat ""

let private writeUtf8NoBom (path: string) (text: string) =
    let enc = UTF8Encoding(false)
    File.WriteAllText(path, text, enc)

let private ensureDir (dir: string) =
    if not (String.IsNullOrWhiteSpace dir) then
        Directory.CreateDirectory(dir) |> ignore

let addAttributes (openingLine: string) (mermaidText: string) : string =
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

    let fontSize =
        match Map.tryFind "fontSize" attrs with
        | None -> None
        | Some v ->
            match Int32.TryParse(v) with
            | true, n when n > 0 -> Some n
            | _ -> failwithf "Invalid mermaid fontSize '%s' in: %s" v openingLine

    let unknownAttrs =
        attrs
        |> Map.toList
        |> List.map fst
        |> List.filter (fun k -> k <> "fontSize")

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

/// Parse markdown into a sequence of:
/// - MDLine line
/// - MermaidLines(mermaidText, hash)
///
/// Mermaid fences are expected to be:
/// ```mermaid
/// ...
/// ```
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
                    let mermaidText =
                        mermaidAcc
                        |> List.rev
                        |> String.concat "\n"
                        |> addAttributes line
                    let hash = getHash256 mermaidText
                    loop (MermaidBlock(mermaidText, hash) :: acc) rs
                | l :: rs ->
                    collectMermaid (l :: mermaidAcc) rs

            collectMermaid [] rest
            

        | line :: rest ->
            loop (MDLine line :: acc) rest

    loop [] lines

let addPNGToDirIfNeeded
    (run: string -> string -> unit)
    (mmdcCmd: string)
    (pngDir: string)
    (mermaidText: string)
    (hash: string)
    (pad: int)
    : unit =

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
    if pad <> 0 then addPadding run magickCmd pngPath pad |> ignore



/// Update PNG cache dir from parse output, and return markdown
/// with Mermaid blocks replaced by image references.
let updateMermaidPNGDir
    (run: string -> string -> unit)
    (mmdcCmd: string)
    (pngDir: string)
    (parsed: ParseOutput list)
    : string =

    ensureDir pngDir

    let mermaids =
        parsed
        |> List.choose (function
            | MermaidBlock(text, hash) -> Some (text, hash)
            | MDLine _ -> None)

    for (text, hash) in mermaids do
        addPNGToDirIfNeeded run mmdcCmd pngDir text hash 0

    parsed
    |> List.map (function
        | MDLine line ->
            line
        | MermaidBlock(_, hash) ->
            $"![]({hash}.png)"
    )
    |> String.concat "\n"

/// Full wrapper:
/// - parse markdown
/// - update hashed SVG directory
/// - write rendered markdown with Mermaid replaced by image refs
let preprocessMarkdownWithMermaid
        (run: string -> string -> unit)
        (mmdcCmd: string)
        (pngDir: string)
        (inputMdPath: string)
        (outputMdPath: string)
    : unit =
    ensureDir (Path.GetDirectoryName outputMdPath)

    File.ReadAllText(inputMdPath, Encoding.UTF8)
    |> parseMarkdown
    |> updateMermaidPNGDir run mmdcCmd pngDir
    |> writeUtf8NoBom outputMdPath
    


