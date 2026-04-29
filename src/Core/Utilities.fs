module Utilities

// General-purpose helpers reused across the build pipeline: logging (`log`), process
// execution (`run`), file I/O (`readUtf8`, `writeUtf8NoBom`), path helpers, build-stamp
// routines (`needsRebuild`, `writeStampFile`, `latestWriteTimeUtc`), and a few list/string
// extras (`equalsIgnoreCase`, `splitBeforeBy`, `List.tryMax`). Use unqualified — `open
// Utilities` is in nearly every module.

open System
open System.Globalization
open System.IO
open System.Text
open System.Diagnostics
open System.Security.Cryptography
open ErrorHandling

/// Platforms the build supports as first-class targets. Linux is treated like macOS
/// for tool resolution since it shares the POSIX layout.
type Platform =
    | Windows
    | MacOS
    | Linux

/// Resolves the platform we should behave as. Honours `DECASLIDES_FORCE_PLATFORM`
/// (`windows` | `macos` | `linux`) so a Windows dev box can exercise the macOS code
/// path; otherwise reflects the actual OS.
let currentPlatform : Platform =
    let overrideValue =
        Environment.GetEnvironmentVariable "DECASLIDES_FORCE_PLATFORM"
        |> Option.ofObj
        |> Option.map (fun s -> s.Trim().ToLowerInvariant())
        |> Option.filter (String.IsNullOrEmpty >> not)

    match overrideValue with
    | Some "windows" -> Windows
    | Some "macos" | Some "osx" | Some "darwin" -> MacOS
    | Some "linux" -> Linux
    | Some other ->
        let message = $"Unknown DECASLIDES_FORCE_PLATFORM value '{other}'. Expected one of: windows, macos, linux."
        raisePresentationBuildError (UnknownError message)
    | None ->
        if OperatingSystem.IsWindows() then Windows
        elif OperatingSystem.IsMacOS() then MacOS
        else Linux

let isWindowsPlatform () = currentPlatform = Windows
let isMacOSPlatform () = currentPlatform = MacOS

/// Walks the OS PATH variable looking for an executable. Pure-managed equivalent of
/// `which` / `where`. Returns the first match or `None`. Honours platform-specific
/// extension conventions: on Windows we try `.exe`, `.cmd`, `.bat` if missing.
let tryFindOnPath (executable: string) : string option =
    let pathVar = Environment.GetEnvironmentVariable "PATH"

    if String.IsNullOrEmpty pathVar then
        None
    else
        let separator = Path.PathSeparator
        let directories = pathVar.Split([| separator |], StringSplitOptions.RemoveEmptyEntries)

        let extensions =
            match currentPlatform with
            | Windows ->
                if Path.HasExtension executable then [ "" ]
                else [ ""; ".exe"; ".cmd"; ".bat" ]
            | _ -> [ "" ]

        directories
        |> Array.tryPick (fun dir ->
            let trimmed = dir.Trim()
            if trimmed = "" then None
            else
                extensions
                |> List.tryPick (fun ext ->
                    let candidate = Path.Combine(trimmed, executable + ext)
                    if File.Exists candidate then Some candidate else None))

/// Resolves a tool path using the standard precedence:
/// 1. `envOverride` env var, if set, used verbatim (escape hatch).
/// 2. Each path in `candidates` checked for existence in order.
/// 3. `pathExecutable` walked through OS PATH.
/// Returns the resolved path or `None` so callers can decide whether to fail or warn.
let tryResolveToolPath (envOverride: string) (candidates: string list) (pathExecutable: string) : string option =
    let fromEnv =
        Environment.GetEnvironmentVariable envOverride
        |> Option.ofObj
        |> Option.filter (String.IsNullOrWhiteSpace >> not)

    match fromEnv with
    | Some explicit -> Some explicit
    | None ->
        match candidates |> List.tryFind File.Exists with
        | Some hit -> Some hit
        | None -> tryFindOnPath pathExecutable

/// Parses a float using invariant culture (dot as decimal separator), returning None on failure.
let tryParseFloatInvariant (s: string) : float option =
    match Double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture) with
    | true, v -> Some v
    | false, _ -> None

module List =
    let tryMax (values: 'a list) =
        match values with
        | [] -> None
        | x :: xs ->
            (x, xs)
            ||> List.fold max
            |> Some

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
        Directory.CreateDirectory dir |> ignore

let log (enable: bool) (stringToPrint: string) =
    if enable then
        Console.WriteLine stringToPrint

/// Returns `true` when the strings are equal, ignoring case.
let equalsIgnoreCase (left: string) (right: string) =
    String.Equals(left, right, StringComparison.OrdinalIgnoreCase)

/// Returns `true` when the string 's' starts with the specified prefix 'prefix', ignoring case.
let startsWithIgnoreCase (prefix: string) (s: string)  =
    s.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)

/// Returns `true` when the string 's' ends with the specified suffix 'suffix', ignoring case.
let endsWithIgnoreCase (suffix: string) (s: string)  =
    s.EndsWith(suffix, StringComparison.OrdinalIgnoreCase)

let getDerivedDirectoryName (fileStem: string) = fileStem + "_"

let combineRootAndRelativePath (rootPath: string) (relativePath: string) =
    if String.IsNullOrWhiteSpace relativePath then
        rootPath
    else
        Path.Combine(rootPath, relativePath)

let collapseParentSegmentsForDisplay (path: string) =
    if String.IsNullOrWhiteSpace path then
        path
    else
        let normalized = path.Replace(Path.AltDirectorySeparatorChar, Path.DirectorySeparatorChar)
        let root = Path.GetPathRoot normalized
        let remainder =
            if String.IsNullOrEmpty root then normalized
            else normalized.Substring(root.Length)

        let segments = remainder.Split([| Path.DirectorySeparatorChar |], StringSplitOptions.RemoveEmptyEntries)
        let collapsed = ResizeArray<string>()

        for segment in segments do
            match segment with
            | "." -> ()
            | ".." when collapsed.Count > 0 && collapsed.[collapsed.Count - 1] <> ".." ->
                collapsed.RemoveAt(collapsed.Count - 1)
            | _ ->
                collapsed.Add segment

        let collapsedPath = String.Join(string Path.DirectorySeparatorChar, collapsed)

        if String.IsNullOrEmpty root then
            collapsedPath
        elif String.IsNullOrEmpty collapsedPath then
            root
        else
            root.TrimEnd(Path.DirectorySeparatorChar) + string Path.DirectorySeparatorChar + collapsedPath

let getRelativeDerivedDirectoryPath (relativeFilePath: string) =
    let relativeDir = Path.GetDirectoryName relativeFilePath
    let derivedDirName = Path.GetFileNameWithoutExtension relativeFilePath |> getDerivedDirectoryName

    if String.IsNullOrWhiteSpace relativeDir then
        derivedDirName
    else
        Path.Combine(relativeDir, derivedDirName)

/// Deletes a directory if it exists, then recreates it as an empty directory.
let cleanDir (p: string) =
    if Directory.Exists p then
        Directory.Delete(p, true)
    Directory.CreateDirectory p |> ignore

/// delets all files in given directory, but leaves subdirectories intact
/// If directory doe snot exist, create it.
let deleteFilesOnly dir =
    ensureDir dir
    Directory.GetFiles dir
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
    let writeTimes =
        paths
        |> Seq.filter (String.IsNullOrWhiteSpace >> not)
        |> Seq.filter File.Exists
        |> Seq.map File.GetLastWriteTimeUtc
    (DateTime.MinValue, writeTimes)
    ||> Seq.fold max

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
    let enc = UTF8Encoding false
    File.WriteAllText(path, text, enc)

let private isFileLockedIoException (ex: IOException) =
    let sharingViolation = -2147024864
    let lockViolation = -2147024863
    ex.HResult = sharingViolation || ex.HResult = lockViolation

let ensureFileIsUnlockedOrFail (path: string) =
    if not (String.IsNullOrWhiteSpace path) && File.Exists path then
        try
            use _lockProbe = File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None)
            ()
        with
        | :? IOException as ex when isFileLockedIoException ex ->
            let displayPath = collapseParentSegmentsForDisplay path
            let userMessage =
                String.concat Environment.NewLine
                    [ "Cannot write PowerPoint output because the file is locked by PowerPoint."
                      "Close the presentation in PowerPoint and then run the build again."
                      $"Locked file: {displayPath}" ]

            raiseStandardError OutputFileLocked (Some userMessage) $"{displayPath} is locked"

let getFileHash256 (path: string) =
    use sha = SHA256.Create()
    use stream = File.OpenRead path
    sha.ComputeHash stream
    |> Array.map (fun b -> b.ToString("x2"))
    |> String.concat ""

let getStringHash256 (text: string) =
    use sha = SHA256.Create()
    text
    |> Encoding.UTF8.GetBytes
    |> sha.ComputeHash
    |> Array.map (fun b -> b.ToString("x2"))
    |> String.concat ""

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
        let userMessage =
            [ stdout; stderr ]
            |> List.filter (String.IsNullOrWhiteSpace >> not)
            |> String.concat Environment.NewLine
            |> function
                | "" -> None
                | text -> Some text

        raiseStandardError ExternalToolError userMessage $"Command failed with exit code {p.ExitCode}: {cmd} {args}"

/// Runs a command quietly and fails if the command exits with a non-zero code.
let runQuiet cmd args =
    let psi = ProcessStartInfo()
    psi.FileName <- cmd
    psi.Arguments <- args
    psi.UseShellExecute <- false
    psi.RedirectStandardOutput <- true
    psi.RedirectStandardError <- true
    psi.CreateNoWindow <- true

    use p = new Process()
    p.StartInfo <- psi

    p.Start() |> ignore

    let stdout = p.StandardOutput.ReadToEnd()
    let stderr = p.StandardError.ReadToEnd()

    p.WaitForExit()

    if p.ExitCode <> 0 then
        let output =
            [ stdout; stderr ]
            |> List.filter (String.IsNullOrWhiteSpace >> not)
            |> String.concat Environment.NewLine

        match output with
        | "" -> raiseStandardErrorSystemMessage ExternalToolError $"Command failed with exit code {p.ExitCode}: {cmd} {args}"
        | text -> raiseStandardError ExternalToolError (Some text) $"Command failed with exit code {p.ExitCode}: {cmd} {args}{Environment.NewLine}{text}"

