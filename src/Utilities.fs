module Utilities

open System
open System.IO
open System.Text
open System.Diagnostics

/// Split a list into chunks at a delimiter, returning the delimiter as the first element of every chunk except possibly the first one. 
/// empty lists in the output are not allowed.
/// For example, SplitBefore (fun x -> x = ',') "a,b,c" would return ["a"; ","; "b"; ","; "c"].
let splitBeforeBy (isDelimiter: 'a -> bool) (input: 'a list) : 'a list list  =
    let rec loop (currentChunk: 'a list) (remaining: 'a list) : 'a list list =
        match remaining with
        | [] ->
            if List.isEmpty currentChunk then [] else [List.rev currentChunk]
        | x :: xs ->
            if isDelimiter x then
                let newChunk = [x]
                let restChunks = loop newChunk xs
                if List.isEmpty currentChunk then restChunks else (List.rev currentChunk) :: restChunks
            else
                loop (x :: currentChunk) xs
    loop [] input

/// Ensures that a directory exists when the supplied path is non-empty.
let ensureDir (dir: string) =
    if not (String.IsNullOrWhiteSpace dir) then
        Directory.CreateDirectory(dir) |> ignore

/// Deletes a directory if it exists, then recreates it as an empty directory.
let cleanDir (p: string) =
    if Directory.Exists p then
        Directory.Delete(p, true)
    Directory.CreateDirectory(p) |> ignore

/// delets all files in given directory, but leaves subdirectories intact
/// If directory doe snot exist, create it.
let deleteFilesOnly dir =
    ensureDir dir
    Directory.GetFiles(dir)
    |> Array.iter File.Delete

/// Returns all files under a directory recursively, or an empty array when the directory does not exist.
let getFilesRecursive (dir: string) =
    if Directory.Exists dir then
        Directory.GetFiles(dir, "*", SearchOption.AllDirectories)
    else
        [||]

/// Wraps a string in double quotes for command-line use.
let quote (s: string) = "\"" + s + "\""

/// Returns the latest UTC write time among the existing files in the sequence.
/// Missing and blank paths are ignored.
let latestWriteTimeUtc (paths: seq<string>) =
    paths
    |> Seq.filter (String.IsNullOrWhiteSpace >> not)
    |> Seq.filter File.Exists
    |> Seq.map File.GetLastWriteTimeUtc
    |> Seq.fold max DateTime.MinValue

/// Returns `true` when the output file is missing or older than any of the input files.
let needsRebuild (outputPath: string) (inputPaths: seq<string>) =
    not (File.Exists outputPath)
    || latestWriteTimeUtc inputPaths > File.GetLastWriteTimeUtc outputPath

/// Writes or updates a stamp file with the current UTC timestamp.
let writeStampFile (stampPath: string) =
    ensureDir (Path.GetDirectoryName stampPath)
    File.WriteAllText(stampPath, DateTime.UtcNow.ToString("O"))

/// Writes text using UTF-8 encoding without a byte-order mark.
let writeUtf8NoBom (path: string) (text: string) =
    let enc = UTF8Encoding(false)
    File.WriteAllText(path, text, enc)

/// Runs a command, writes captured output to the console, and fails if the command exits with a non-zero code.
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

