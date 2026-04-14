module PathLogicTests

open System.IO
open Expecto
open TestHelpers
open TransformSlideHelpers

[<Tests>]
let pathLogicTests =
    testList "TransformSlideHelpers path logic" [
        testCase "srcDirFor keeps the trailing underscore collision suffix" <| fun _ ->
            withTempDir "src-dir" (fun root ->
                let paths = presentationPaths root
                let mdPath = Path.Combine(paths.LecturesDir, "topic", "lesson_.md")
                let expected = Path.Combine(paths.LecturesDir, "topic", "lesson__")

                Expect.equal (srcDirFor paths mdPath) expected "derived source directories should use the reserved trailing underscore"
            )

        testCase "tryResolveRef prefers the lecture-local asset over the shared fallback" <| fun _ ->
            withTempDir "resolve-local" (fun root ->
                let paths = presentationPaths root
                let mdPath = Path.Combine(paths.LecturesDir, "topic", "lecture.md")
                let localAsset = Path.Combine(paths.AssetsDir, "topic", "lecture_", "diagram.png")
                let sharedAsset = Path.Combine(paths.AssetsDir, "topic", "diagram.png")

                writeAllText localAsset "local"
                writeAllText sharedAsset "shared"

                match tryResolveRef paths "diagram.png" mdPath with
                | Ok(Some resolvedPath) ->
                    Expect.equal resolvedPath localAsset "lecture-local assets should win when both locations exist"
                | other ->
                    failtestf "Expected local asset path, got %A" other
            )

        testCase "tryResolveRef rejects references that escape allowed asset roots" <| fun _ ->
            withTempDir "resolve-escape" (fun root ->
                let paths = presentationPaths root
                let mdPath = Path.Combine(paths.LecturesDir, "topic", "lecture.md")

                match tryResolveRef paths "../../outside.png" mdPath with
                | Error message ->
                    Expect.stringContains message "escapes" "escaping references should be rejected"
                | other ->
                    failtestf "Expected an escaping-path error, got %A" other
            )
    ]
