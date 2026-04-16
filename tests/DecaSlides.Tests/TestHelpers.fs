module TestHelpers

open System
open System.IO
open System.Text
open BuildTypes

let writeAllText (path: string) (contents: string) =
    let dir = Path.GetDirectoryName path

    if not (String.IsNullOrWhiteSpace dir) then
        Directory.CreateDirectory dir |> ignore

    File.WriteAllText(path, contents, UTF8Encoding false)

let withTempDir (name: string) (f: string -> unit) =
    let tempDir = Path.Combine(Path.GetTempPath(), $"decaslides-tests-{name}-{Guid.NewGuid():N}")
    Directory.CreateDirectory tempDir |> ignore

    try
        f tempDir
    finally
        if Directory.Exists tempDir then
            Directory.Delete(tempDir, true)

let presentationPaths (root: string) : PresentationPaths =
    let lecturesDir = Path.Combine(root, "lectures")
    let assetsDir = Path.Combine(root, "assets")
    let assetCacheDir = Path.Combine(root, "assetCache")
    let outDir = Path.Combine(root, "out")
    let tempDir = Path.Combine(root, "temp")
    let pictureDir = Path.Combine(root, "treeDir")
    let templateDir = Path.Combine(root, "template")
    let referenceTemplate = Path.Combine(templateDir, "reference.pptx")

    [ lecturesDir; assetsDir; assetCacheDir; outDir; tempDir; pictureDir; templateDir ]
    |> List.iter (fun dir -> Directory.CreateDirectory dir |> ignore)

    if not (File.Exists referenceTemplate) then
        File.WriteAllBytes(referenceTemplate, [||])

    { RepoRoot = root
      TempDir = tempDir
      PictureDir = pictureDir
      AssetsDir = assetsDir
      AssetCacheDir = assetCacheDir
      LecturesDir = lecturesDir
      OutDir = outDir
      ReferenceTemplate = referenceTemplate }

let emptyPreprocessResult : PreprocessResult =
    { Markdown = ""
      ParsedMarkdown = []
      MermaidBlockInfo = []
      SlidePositions = []
      SlideMetadata = []
      FooterText = None
      GlobalTextFontSize = None
      GlobalTextSubListFontSize = None
      GlobalTableFontSize = None
      AutoCorrectWarnings = false
      MainPlaceHolderContent = []
      AssetSummaries = [] }

let postProcessState (unzipDir: string) (parseOutput: PreprocessResult) : PresentationPostProcessState =
    { ParseOutput = parseOutput
      UnzipDir = unzipDir
      Log = false
      AdjustedSlides = Set.empty
      SlideImageState = SlideImageState.empty }

let createSlideXml (slidePath: string) (titleText: string option) =
    let titleShape =
        match titleText with
        | None -> ""
        | Some title ->
            let escaped = Security.SecurityElement.Escape title

            $"""
      <p:sp>
        <p:nvSpPr>
          <p:cNvPr id="2" name="Title 1" />
          <p:cNvSpPr />
          <p:nvPr>
            <p:ph type="title" />
          </p:nvPr>
        </p:nvSpPr>
        <p:spPr />
        <p:txBody>
          <a:bodyPr />
          <a:lstStyle />
          <a:p>
            <a:r>
              <a:t>{escaped}</a:t>
            </a:r>
          </a:p>
        </p:txBody>
      </p:sp>"""

    let xml =
        $"""<?xml version="1.0" encoding="UTF-8" standalone="yes"?>
<p:sld xmlns:a="http://schemas.openxmlformats.org/drawingml/2006/main" xmlns:p="http://schemas.openxmlformats.org/presentationml/2006/main">
  <p:cSld>
    <p:spTree>
      <p:nvGrpSpPr>
        <p:cNvPr id="1" name="" />
        <p:cNvGrpSpPr />
        <p:nvPr />
      </p:nvGrpSpPr>
      <p:grpSpPr />{titleShape}
    </p:spTree>
  </p:cSld>
</p:sld>
"""

    writeAllText slidePath xml
