module TreePictureTests

open System.IO
open AppTypes
open Expecto
open SixLabors.ImageSharp
open TreePictures

let private pictures = [| for name in [ "a"; "b"; "c" ] -> $"dir/{name}.jpg" |]

let private choicesFor lectures =
    choosePictures pictures lectures |> List.map (fun u -> u.Lecture, u.LineNumber, u.Picture)

[<Tests>]
let treePictureTests =
    testList "tree pictures" [
        testCase "treepic and treecrop are parsed" <| fun _ ->
            let tree = (PreprocessMetadata.parseMetaLine "tree treepic=IMG_12.jpg treecrop=80 colwidth=40").Tree
            Expect.equal tree (Some { Index = None; WidthPct = None; Picture = Some "img_12"; CropPct = Some 80 }) "tree"

        testCase "tree lines in fenced blocks and disabled comments are ignored" <| fun _ ->
            let lines = [ "```"; "%% tree"; "```"; "<!--! tree -->"; "%% Tree"; "<!-- treewidth=50 tree  -->"; "%% colwidth=30" ]
            Expect.equal (findTreeLines lines |> List.map _.LineIndex) [ 4; 5 ] "lines"

        testCase "a slide gets the picture that is used least" <| fun _ ->
            let choices = choicesFor [ "L1", [ "%% tree treepic=a"; "%% tree" ]; "L2", [ "%% tree treepic=B" ] ]
            Expect.equal choices [ "L1", 1, "a"; "L1", 2, "c"; "L2", 1, "b" ] "choices"

        testCase "a picture is not repeated in a lecture while another is free, even if used more elsewhere" <| fun _ ->
            let choices =
                choicesFor [ "L1", [ "%% tree treepic=a"; "%% tree treepic=b"; "%% tree" ]
                             "L2", [ "%% tree treepic=c"; "%% tree treepic=c" ] ]
            Expect.contains choices ("L1", 3, "c") "c is the only one not in L1"

        testCase "treeindex counts as using its picture and is left alone" <| fun _ ->
            let uses = choosePictures pictures [ "L1", [ "%% tree treeindex=4" ] ]
            Expect.equal (uses |> List.map (fun u -> u.Picture, u.IsNew)) [ "b", false ] "index 4 of 3 is the second"

        testCase "a picture that does not exist is an error" <| fun _ ->
            Expect.throws (fun () -> choicesFor [ "L1", [ "%% tree treepic=zebra" ] ] |> ignore) "zebra"

        testCase "treepic goes after tree, and nothing else changes" <| fun _ ->
            for line, expected in
                [ "%% tree", "%% tree treepic=x"
                  "%%tree\r", "%%tree treepic=x\r"
                  "<!-- Tree treewidth=30 -->", "<!-- Tree treepic=x treewidth=30 -->"
                  "<!-- treewidth=50 tree  -->", "<!-- treewidth=50 tree treepic=x  -->" ] do
                Expect.equal (addPictureToLine "x" line) expected line

        testCase "choices are saved once and then stay, with line endings kept" <| fun _ ->
            let dir = Directory.CreateTempSubdirectory "lemia-pictures"
            try
                for name in [ "one"; "two" ] do
                    use image = new Image<PixelFormats.Rgb24>(30, 40)
                    image.SaveAsJpeg(Path.Combine(dir.FullName, name + ".jpg"))
                let md = Path.Combine(dir.FullName, "L1.md")
                File.WriteAllText(md, "## A\r\n%% tree\r\n\r\n## B\r\n%% tree\r\n")
                assignPictures dir.FullName [ md ] |> ignore
                let saved = File.ReadAllText md
                Expect.equal (saved.Replace(" treepic=one", "").Replace(" treepic=two", "")) "## A\r\n%% tree\r\n\r\n## B\r\n%% tree\r\n" "only treepic added"
                Expect.isTrue (saved.Contains "treepic=one" && saved.Contains "treepic=two") "both used"
                Expect.isFalse (assignPictures dir.FullName [ md ] |> List.exists _.IsNew) "nothing new the second time"
                Expect.equal (File.ReadAllText md) saved "unchanged"
            finally
                dir.Delete true

        testCase "treecrop shares the change of shape between cropping and stretching" <| fun _ ->
            let shown crop = SlideImageRendering.cropToFit crop (1500, 2000) (600, 1000)
            Expect.equal (shown 0) (Rectangle(0, 0, 1500, 2000)) "0 shows all of it"
            Expect.equal (shown 100) (Rectangle(150, 0, 1200, 2000)) "100 keeps its shape"
            Expect.equal (shown 50).Width 1342 "50 is half way, as a ratio"
            let wide = SlideImageRendering.cropToFit 100 (1500, 2000) (1000, 1000)
            Expect.equal wide (Rectangle(0, 250, 1500, 1500)) "a wide panel crops top and bottom"
    ]
