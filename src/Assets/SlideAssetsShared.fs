module SlideAssetsShared

// Path-resolution helpers shared by all three asset-source modules (`SlideAssetsPpt`,
// `SlideAssetsMermaid`, `SlideAssetsImages`). Computes lecture-local source dirs, the
// shared `assetCache/` mirror, and the `_/`-suffixed derived-subdirectory convention used
// to avoid collisions with sibling source files. No I/O — pure path arithmetic.

open System
open System.IO
open AppTypes
open Utilities

/// Returns the path to `path` relative to the `lectures` root.
let relToLectures (lecturesDir: string) (path: string) =
    Path.GetRelativePath(lecturesDir, path)

/// Returns the derived asset directory for a source file under `lectures`.
let assetDirFor (assetsDir: string) (lecturesDir: string) (path: string) =
    relToLectures lecturesDir path
    |> getRelativeDerivedDirectoryPath
    |> combineRootAndRelativePath assetsDir

/// Returns the deterministic asset path corresponding to a source file under `lectures`.
let assetPathFor (assetsDir: string) (lecturesDir: string) (path: string) =
    relToLectures lecturesDir path
    |> combineRootAndRelativePath assetsDir

/// Returns the collision bucket used when validating generated asset names for one source path.
let private collisionKey (path: string) =
    let ext = Path.GetExtension path
    let stem = Path.GetFileNameWithoutExtension path

    if equalsIgnoreCase ext ".png" || equalsIgnoreCase ext ".mmd" then
        Some("asset file", stem)
    elif equalsIgnoreCase ext ".md" || equalsIgnoreCase ext ".pptx" then
        Some("derived directory", stem)
    else
        None

/// Fails when multiple source files in the same directory map to the same asset name or derived asset directory.
let validateAssetCollisions (lecturesDir: string) =
    Directory.GetFiles(lecturesDir, "*", SearchOption.AllDirectories)
    |> Array.choose (fun path ->
        collisionKey path
        |> Option.map (fun (kind, stem) -> Path.GetDirectoryName path, kind, stem, path))
    |> Array.groupBy (fun (dir, kind, stem, _) -> dir.ToLowerInvariant(), kind, stem.ToLowerInvariant())
    |> Array.tryPick (fun (_, entries: (string * string * string * string) array) ->
        if entries.Length <= 1 then
            None
        else
            let dir, kind, stem, _ = entries.[0]
            let files = entries |> Array.map (fun (_, _, _, path) -> collapseParentSegmentsForDisplay path)

            Some(
                sprintf
                    "Asset source collision in %s: multiple files map to the same %s '%s'.%s%s. Rename or remove conflicting files."
                    (collapseParentSegmentsForDisplay dir)
                    kind
                    stem
                    Environment.NewLine
                    (files |> String.concat Environment.NewLine)
            )
    )
    |> function
        | Some message -> 
            printfn "%s" message
            failwith "Asset name collision detected. Please rename or remove conflicting files."
        | None -> ()
