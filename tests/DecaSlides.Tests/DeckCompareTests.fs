module DeckCompareTests

open System.IO
open System.IO.Compression
open System.Xml.Linq
open AppTypes
open DeckCompare
open DeckContent
open Expecto
open PptxHelpers
open PptxIdentity
open TestHelpers

let private namespaces =
    "xmlns:a=\"http://schemas.openxmlformats.org/drawingml/2006/main\" \
     xmlns:p=\"http://schemas.openxmlformats.org/presentationml/2006/main\" \
     xmlns:r=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships\" \
     xmlns:mc=\"http://schemas.openxmlformats.org/markup-compatibility/2006\""

let private slideXml shapes after =
    $"<p:sld {namespaces}><p:cSld><p:spTree><p:nvGrpSpPr><p:cNvPr id=\"1\" name=\"\"/><p:cNvGrpSpPr/><p:nvPr/></p:nvGrpSpPr><p:grpSpPr/>{shapes}</p:spTree></p:cSld>{after}</p:sld>"

let private textShape (id: int) (x: int) (runs: string) =
    $"<p:sp><p:nvSpPr><p:cNvPr id=\"{id}\" name=\"Text {id}\"/><p:cNvSpPr/><p:nvPr/></p:nvSpPr><p:spPr><a:xfrm><a:off x=\"{x}\" y=\"0\"/><a:ext cx=\"360000\" cy=\"360000\"/></a:xfrm></p:spPr><p:txBody><a:bodyPr/><a:p>{runs}</a:p></p:txBody></p:sp>"

let private run text = $"<a:r><a:t>{text}</a:t></a:r>"

/// Writes a deck with one entry, slide id and XML, for each slide.
let private writeDeck (path: string) (slides: (int * string) list) =
    use zip = ZipFile.Open(path, ZipArchiveMode.Create)

    let add (name: string) (text: string) =
        use writer = new StreamWriter(zip.CreateEntry(name).Open())
        writer.Write text

    let relationships =
        slides
        |> List.map (fun (id, _) -> $"<Relationship Id=\"rId{id}\" Type=\"{rNs.NamespaceName}/slide\" Target=\"slides/slide{id}.xml\"/>")
        |> String.concat ""

    let ids = slides |> List.map (fun (id, _) -> $"<p:sldId id=\"{id}\" r:id=\"rId{id}\"/>") |> String.concat ""
    add "ppt/presentation.xml" $"<p:presentation {namespaces}><p:sldIdLst>{ids}</p:sldIdLst><p:sldSz cx=\"100\" cy=\"100\"/></p:presentation>"
    add "ppt/_rels/presentation.xml.rels" $"<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">{relationships}</Relationships>"
    slides |> List.iter (fun (id, xml) -> add $"ppt/slides/slide{id}.xml" xml)

let private compareSlides before after =
    let mutable result = { Deck = []; Slides = [] }
    withTempDir "deck-compare" (fun dir ->
        let a, b = Path.Combine(dir, "a.pptx"), Path.Combine(dir, "b.pptx")
        writeDeck a before
        writeDeck b after
        result <- compareDecks (readDeck a) (readDeck b))
    result

let private changesTo before after =
    (compareSlides [ 256, slideXml before "" ] [ 256, slideXml after "" ]).Slides |> List.collect snd

[<Tests>]
let identityTests =
    testList "PptxIdentity" [
        testCase "makes keys from titles and numbers repeats" <| fun _ ->
            slideKeys [ Some "What is an ALU?"; None; Some "What is an ALU"; Some "What is an ALU 2"; None ]
            |> fun keys -> Expect.equal keys [ "what-is-an-alu"; "untitled"; "what-is-an-alu-2"; "what-is-an-alu-2-2"; "untitled-2" ] "keys should be unique"

        testCase "withholds the overflow of a withheld slide" <| fun _ ->
            let slide number title = { OutputSlideNumber = number; OSITitleText = title }
            let slides = [ slide 1 (Some "A"); slide 2 (Some "B"); slide 3 None; slide 4 None; slide 5 (Some "C"); slide 6 None ]
            Expect.equal (withheldSlides (set [ 2 ]) slides) (set [ 2; 3; 4 ]) "slides 3 and 4 continue slide 2"

        testCase "replaces zero and repeated shape ids only" <| fun _ ->
            let doc = XDocument.Parse(slideXml (textShape 6 0 "" + textShape 0 0 "" + textShape 6 0 "" + textShape 4 0 "") "")
            makeShapeIdsUnique doc
            let ids = doc.Descendants(xname pNs "cNvPr") |> Seq.map (fun e -> e.Attribute(XName.Get "id").Value) |> Seq.toList
            Expect.equal ids [ "1"; "6"; "7"; "8"; "4" ] "only the unusable ids should change"

        testCase "stamps tags that can be read back, and removes file paths" <| fun _ ->
            withTempDir "slide-tags" (fun dir ->
                let picture = textShape 3 0 "" |> _.Replace("name=\"Text 3\"", $"name=\"Picture\" descr=\"{Path.GetFullPath dir}\"")
                createSlideXml (getSlidePath dir 1) (Some "Question")
                writeAllText (getSlidePath dir 2) (slideXml picture "")
                writeAllText (Path.Combine(dir, "[Content_Types].xml")) "<Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\"/>"

                let data = { SlideMeta = Some { SlideMeta.empty with NoPublish = true }; SlideInfo = SlideInfo.empty; Layout = OneColumn(OtherContent []) }
                { emptyPreprocessResult with ResolvedSlideData = [ 1, data ] } |> postProcessState dir |> identifySlidesAndShapes |> ignore

                let tag = File.ReadAllText(Path.Combine(dir, "ppt", "tags", "tag1.xml"))
                Expect.stringContains tag "question" "the key should be stored"
                Expect.stringContains tag noPublishTag "the nopublish tag should be stored"
                Expect.stringContains (File.ReadAllText(Path.Combine(dir, "[Content_Types].xml"))) "/ppt/tags/tag2.xml" "the part should be declared"
                Expect.isFalse ((File.ReadAllText(getSlidePath dir 2)).Contains "descr") "the file path should be gone")
    ]

[<Tests>]
let compareTests =
    testList "DeckCompare" [
        testCase "ignores what PowerPoint changes by itself" <| fun _ ->
            let before = slideXml (textShape 2 0 (run "Hello world")) ""
            let runs = "<a:r><a:rPr lang=\"en-GB\" dirty=\"0\" err=\"1\"/><a:t>Hello </a:t></a:r><a:r><a:rPr lang=\"en-US\"/><a:t>world</a:t></a:r><a:endParaRPr lang=\"en-GB\"/>"
            let timing = "<p:transition advTm=\"1234\"/><p:timing><p:tnLst><p:par><p:cTn id=\"1\"/></p:par></p:tnLst></p:timing><p:extLst><p:ext uri=\"x\"/></p:extLst>"
            let changes = compareSlides [ 256, before ] [ 256, slideXml (textShape 2 0 runs) timing ]
            Expect.isTrue changes.IsEmpty $"there should be no changes: {report changes}"

        testCase "ignores what PowerPoint works out when it displays a slide" <| fun _ ->
            let title = textShape 2 0 (run "Long title")
            let table height =
                $"<p:graphicFrame><p:nvGraphicFramePr><p:cNvPr id=\"3\" name=\"Table\"/><p:cNvGraphicFramePr/><p:nvPr/></p:nvGraphicFramePr><p:xfrm><a:off x=\"0\" y=\"0\"/><a:ext cx=\"9\" cy=\"{height}\"/></p:xfrm><a:graphic><a:graphicData><a:tbl><a:tr h=\"5\"/></a:tbl></a:graphicData></a:graphic></p:graphicFrame>"
            let fitted = title.Replace("<a:bodyPr/>", "<a:bodyPr><a:normAutofit fontScale=\"90000\"/></a:bodyPr>")
            Expect.equal (changesTo (title + table 100) (fitted + table 20)) [] "there should be no changes"
            Expect.isNonEmpty (changesTo (table 20) ((table 20).Replace("h=\"5\"", "h=\"9\""))) "a new row height is an edit"

        testCase "reports changed text, by line" <| fun _ ->
            match changesTo (textShape 2 0 (run "R1 + R2")) (textShape 2 0 (run "R1 - R2")) with
            | [ TextChanged(_, lines) ] -> Expect.equal lines [ Deleted "R1 + R2"; Inserted "R1 - R2" ] "both versions should be given"
            | other -> failtest $"expected one text change, not {other}"

        testCase "reports moved, restyled, added and deleted shapes" <| fun _ ->
            let bold = "<a:r><a:rPr b=\"1\"/><a:t>x</a:t></a:r>"
            let before = textShape 2 0 (run "x") + textShape 3 0 (run "x") + textShape 4 0 ""
            let after = textShape 2 360000 (run "x") + textShape 3 0 bold + textShape 5 0 (run "new")
            match changesTo before after with
            | [ ShapeMoved(moved, Some _); ShapeRestyled restyled; ShapeAdded added; ShapeDeleted deleted ] ->
                Expect.equal [ moved.Id; restyled.Id; added.Id; deleted.Id ] [ "2"; "3"; "5"; "4" ] "each change should name its shape"
            | other -> failtest $"unexpected changes {other}"

        testCase "reads ink from the new form of an AlternateContent" <| fun _ ->
            let ink = "<mc:AlternateContent><mc:Choice Requires=\"p14\"><p:contentPart><p:nvContentPartPr><p:cNvPr id=\"9\" name=\"Ink 1\"/></p:nvContentPartPr></p:contentPart></mc:Choice><mc:Fallback><p:pic/></mc:Fallback></mc:AlternateContent>"
            match changesTo "" ink with
            | [ ShapeAdded shape ] -> Expect.equal shape.Kind Ink "the added shape should be ink"
            | other -> failtest $"expected added ink, not {other}"

        testCase "reports moved, added, deleted and hidden slides" <| fun _ ->
            let slide text = slideXml (textShape 2 0 (run text)) ""
            let before = [ 256, slide "a"; 257, slide "b"; 258, slide "c"; 259, slide "d" ]
            let after = [ 259, slide "d"; 256, slide "a"; 260, slide "new"; 258, (slide "c").Replace("<p:sld ", "<p:sld show=\"0\" ") ]
            let changes = (compareSlides before after).Slides |> List.map (fun (slide, changes) -> slide.Id, changes)
            Expect.equal changes [ "259", [ SlideMoved ]; "260", [ SlideAdded None ]; "258", [ PropertyChanged "slide hidden" ]; "257", [ SlideDeleted ] ] "only real changes should be listed"
    ]
