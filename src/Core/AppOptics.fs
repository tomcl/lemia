module AppOptics

// Lens definitions for the application's core record types. The composition operators and
// `Lens.create` factory live in the upstream `Optics` module; this file just declares one
// getter/setter pair per record field so call sites can compose them via `>->` etc.
//
// Currently unused outside this file — record-`with` syntax is preferred throughout the
// codebase. Retained as a self-contained surface that can be used (or pruned) later without
// touching the type definitions in AppTypes.

open Optics
open AppTypes

let private mkLens getter setter = Lens.create getter setter

let pandocExe_ = mkLens (fun x -> x.PandocExe) (fun pandocExe x -> { x with PandocExe = pandocExe })
let mmdcCmd_ = mkLens (fun x -> x.MmdcCmd) (fun mmdcCmd x -> { x with MmdcCmd = mmdcCmd })

let pptxTempDir_ = mkLens (fun x -> x.PptxTempDir) (fun pptxTempDir x -> { x with PptxTempDir = pptxTempDir })
let pptxLecturesDir_ = mkLens (fun x -> x.PptxLecturesDir) (fun pptxLecturesDir x -> { x with PptxLecturesDir = pptxLecturesDir })
let pptxAssetsDir_ = mkLens (fun x -> x.PptxAssetsDir) (fun pptxAssetsDir x -> { x with PptxAssetsDir = pptxAssetsDir })

let mermaidTempDir_ = mkLens (fun x -> x.MermaidTempDir) (fun mermaidTempDir x -> { x with MermaidTempDir = mermaidTempDir })
let mermaidLecturesDir_ = mkLens (fun x -> x.MermaidLecturesDir) (fun mermaidLecturesDir x -> { x with MermaidLecturesDir = mermaidLecturesDir })
let mermaidAssetsDir_ = mkLens (fun x -> x.MermaidAssetsDir) (fun mermaidAssetsDir x -> { x with MermaidAssetsDir = mermaidAssetsDir })

let imgLecturesDir_ = mkLens (fun x -> x.LecturesDir) (fun lecturesDir x -> { x with LecturesDir = lecturesDir })
let imgAssetsDir_ = mkLens (fun x -> x.AssetsDir) (fun assetsDir x -> { x with AssetsDir = assetsDir })

let repoRoot_ = mkLens (fun x -> x.RepoRoot) (fun repoRoot x -> { x with RepoRoot = repoRoot })
let tempDir_ = mkLens (fun x -> x.TempDir) (fun tempDir x -> { x with TempDir = tempDir })
let pictureDir_ = mkLens (fun x -> x.PictureDir) (fun pictureDir x -> { x with PictureDir = pictureDir })
let assetsDir_ = mkLens (fun x -> x.AssetsDir) (fun assetsDir x -> { x with AssetsDir = assetsDir })
let assetCacheDir_ = mkLens (fun x -> x.AssetCacheDir) (fun assetCacheDir x -> { x with AssetCacheDir = assetCacheDir })
let lecturesDir_ = mkLens (fun x -> x.LecturesDir) (fun lecturesDir x -> { x with LecturesDir = lecturesDir })
let outDir_ = mkLens (fun x -> x.OutDir) (fun outDir x -> { x with OutDir = outDir })
let referenceTemplate_ = mkLens (fun x -> x.ReferenceTemplate) (fun referenceTemplate x -> { x with ReferenceTemplate = referenceTemplate })

let x_ = mkLens (fun x -> x.X) (fun xValue x -> { x with X = xValue })
let y_ = mkLens (fun x -> x.Y) (fun yValue x -> { x with Y = yValue })

let index_ = mkLens (fun x -> x.Index) (fun index x -> { x with Index = index })
let widthPct_ = mkLens (fun x -> x.WidthPct) (fun widthPct x -> { x with WidthPct = widthPct })
let picture_ = mkLens (fun x -> x.Picture) (fun picture x -> { x with Picture = picture })
let cropPct_ = mkLens (fun x -> x.CropPct) (fun cropPct x -> { x with CropPct = cropPct })

let tableIndex_ = mkLens (fun x -> x.TableIndex) (fun tableIndex x -> { x with TableIndex = tableIndex })
let colIndex_ = mkLens (fun x -> x.ColIndex) (fun colIndex x -> { x with ColIndex = colIndex })
let colAdjust_ = mkLens (fun x -> x.ColAdjust) (fun colAdjust x -> { x with ColAdjust = colAdjust })

let tableWidthIndex_ = mkLens (fun x -> x.TableIndex) (fun tableIndex x -> { x with TableIndex = tableIndex })
let widthAdjust_ = mkLens (fun x -> x.WidthAdjust) (fun widthAdjust x -> { x with WidthAdjust = widthAdjust })

let sectionslidesBefore_ = mkLens (fun x -> x.SectionslidesBefore) (fun sectionslidesBefore x -> { x with SectionslidesBefore = sectionslidesBefore })
let titleText_ = mkLens (fun x -> x.TitleText) (fun titleText x -> { x with TitleText = titleText })

let slideMetaTree_ = mkLens (fun x -> x.Tree) (fun tree x -> { x with Tree = tree })
let slideMetaColAdjustWidthPct_ = mkLens (fun x -> x.ColAdjustWidthPct) (fun colAdjustWidthPct x -> { x with ColAdjustWidthPct = colAdjustWidthPct })
let slideMetaStartIndex_ = mkLens (fun x -> x.StartIndex) (fun startIndex x -> { x with StartIndex = startIndex })
let slideMetaTableFontSize_ = mkLens (fun x -> x.TableFontSize) (fun tableFontSize x -> { x with TableFontSize = tableFontSize })
let slideMetaTextFontSize_ = mkLens (fun x -> x.TextFontSize) (fun textFontSize x -> { x with TextFontSize = textFontSize })
let slideMetaCodeFontSize_ = mkLens (fun x -> x.CodeFontSize) (fun codeFontSize x -> { x with CodeFontSize = codeFontSize })
let slideMetaCaptionFontSize_ = mkLens (fun x -> x.CaptionFontSize) (fun captionFontSize x -> { x with CaptionFontSize = captionFontSize })
let slideMetaFontAdjustPct_ = mkLens (fun x -> x.FontAdjustPct) (fun fontAdjustPct x -> { x with FontAdjustPct = fontAdjustPct })
let slideMetaFontAdjustLHSPct_ = mkLens (fun x -> x.FontAdjustLHSPct) (fun fontAdjustLHSPct x -> { x with FontAdjustLHSPct = fontAdjustLHSPct })
let slideMetaFontAdjustRHSPct_ = mkLens (fun x -> x.FontAdjustRHSPct) (fun fontAdjustRHSPct x -> { x with FontAdjustRHSPct = fontAdjustRHSPct })
let slideMetaLineHeight_ = mkLens (fun x -> x.LineHeight) (fun lineHeight x -> { x with LineHeight = lineHeight })
let slideMetaParagraphSpace_ = mkLens (fun x -> x.ParagraphSpace) (fun paragraphSpace x -> { x with ParagraphSpace = paragraphSpace })
let slideMetaBulletSpace_ = mkLens (fun x -> x.BulletSpace) (fun bulletSpace x -> { x with BulletSpace = bulletSpace })
let slideMetaMermaidFontSize_ = mkLens (fun x -> x.MermaidFontSize) (fun mermaidFontSize x -> { x with MermaidFontSize = mermaidFontSize })
let slideMetaMermaidMinFontSize_ = mkLens (fun x -> x.MermaidMinFontSize) (fun mermaidMinFontSize x -> { x with MermaidMinFontSize = mermaidMinFontSize })
let slideMetaMermaidMaxFontSize_ = mkLens (fun x -> x.MermaidMaxFontSize) (fun mermaidMaxFontSize x -> { x with MermaidMaxFontSize = mermaidMaxFontSize })
let slideMetaTableWidthAdjust_ = mkLens (fun x -> x.TableWidthAdjust) (fun tableWidthAdjust x -> { x with TableWidthAdjust = tableWidthAdjust })
let slideMetaTableColAdjust_ = mkLens (fun x -> x.TableColAdjust) (fun tableColAdjust x -> { x with TableColAdjust = tableColAdjust })

let mermaidText_ = mkLens (fun x -> x.MermaidText) (fun mermaidText x -> { x with MermaidText = mermaidText })
let scaleOpt_ = mkLens (fun x -> x.ScaleOpt) (fun scaleOpt x -> { x with ScaleOpt = scaleOpt })
let fontSizePxOpt_ = mkLens (fun x -> x.FontSizePxOpt) (fun fontSizePxOpt x -> { x with FontSizePxOpt = fontSizePxOpt })

let slidePosition_ = mkLens (fun x -> x.SlidePosition) (fun slidePosition x -> { x with SlidePosition = slidePosition })

let resolvedOutputSlideDataSlideMeta_ = mkLens (fun x -> x.SlideMeta) (fun slideMeta x -> { x with SlideMeta = slideMeta })
let resolvedOutputSlideDataSlideInfo_ = mkLens (fun x -> x.SlideInfo) (fun slideInfo x -> { x with SlideInfo = slideInfo })
let resolvedOutputSlideDataLayout_ = mkLens (fun x -> x.Layout) (fun layout x -> { x with Layout = layout })

let slideNumber_ = mkLens (fun x -> x.SlideNumber) (fun slideNumber x -> { x with SlideNumber = slideNumber })
let slideMeta_ = mkLens (fun x -> x.SlideMeta) (fun slideMeta x -> { x with SlideMeta = slideMeta })
let slideTitle_ = mkLens (fun x -> x.SlideTitle) (fun slideTitle x -> { x with SlideTitle = slideTitle })
let slideInfo_ = mkLens (fun x -> x.SlideInfo) (fun slideInfo x -> { x with SlideInfo = slideInfo })
let layout_ = mkLens (fun x -> x.Layout) (fun layout x -> { x with Layout = layout })

let authorOverride_ = mkLens (fun x -> x.AuthorOverride) (fun authorOverride x -> { x with AuthorOverride = authorOverride })
let titleOverride_ = mkLens (fun x -> x.TitleOverride) (fun titleOverride x -> { x with TitleOverride = titleOverride })
let subtitleOverride_ = mkLens (fun x -> x.SubtitleOverride) (fun subtitleOverride x -> { x with SubtitleOverride = subtitleOverride })
let footerTextOverride_ = mkLens (fun x -> x.FooterTextOverride) (fun footerTextOverride x -> { x with FooterTextOverride = footerTextOverride })
let slideNumberPrefixOverride_ = mkLens (fun x -> x.SlideNumberPrefixOverride) (fun slideNumberPrefixOverride x -> { x with SlideNumberPrefixOverride = slideNumberPrefixOverride })
let globalTreeCropOverride_ = mkLens (fun x -> x.GlobalTreeCropOverride) (fun globalTreeCropOverride x -> { x with GlobalTreeCropOverride = globalTreeCropOverride })
let globalTextFontSizeOverride_ = mkLens (fun x -> x.GlobalTextFontSizeOverride) (fun globalTextFontSizeOverride x -> { x with GlobalTextFontSizeOverride = globalTextFontSizeOverride })
let globalCodeFontSizeOverride_ = mkLens (fun x -> x.GlobalCodeFontSizeOverride) (fun globalCodeFontSizeOverride x -> { x with GlobalCodeFontSizeOverride = globalCodeFontSizeOverride })
let globalTextSubListFontSizeOverride_ = mkLens (fun x -> x.GlobalTextSubListFontSizeOverride) (fun globalTextSubListFontSizeOverride x -> { x with GlobalTextSubListFontSizeOverride = globalTextSubListFontSizeOverride })
let globalTableFontSizeOverride_ = mkLens (fun x -> x.GlobalTableFontSizeOverride) (fun globalTableFontSizeOverride x -> { x with GlobalTableFontSizeOverride = globalTableFontSizeOverride })
let globalCaptionFontSizeOverride_ = mkLens (fun x -> x.GlobalCaptionFontSizeOverride) (fun globalCaptionFontSizeOverride x -> { x with GlobalCaptionFontSizeOverride = globalCaptionFontSizeOverride })
let globalTextLineHeightOverride_ = mkLens (fun x -> x.GlobalTextLineHeightOverride) (fun globalTextLineHeightOverride x -> { x with GlobalTextLineHeightOverride = globalTextLineHeightOverride })
let globalTextParagraphSpacingOverride_ = mkLens (fun x -> x.GlobalTextParagraphSpacingOverride) (fun globalTextParagraphSpacingOverride x -> { x with GlobalTextParagraphSpacingOverride = globalTextParagraphSpacingOverride })
let globalTextBulletSpacingFractionOverride_ = mkLens (fun x -> x.GlobalTextBulletSpacingFractionOverride) (fun globalTextBulletSpacingFractionOverride x -> { x with GlobalTextBulletSpacingFractionOverride = globalTextBulletSpacingFractionOverride })
let globalMermaidFontSizeOverride_ = mkLens (fun x -> x.GlobalMermaidFontSizeOverride) (fun globalMermaidFontSizeOverride x -> { x with GlobalMermaidFontSizeOverride = globalMermaidFontSizeOverride })
let globalMermaidMinFontSizeOverride_ = mkLens (fun x -> x.GlobalMermaidMinScaledFontSizeOverride) (fun globalMermaidMinFontSizeOverride x -> { x with GlobalMermaidMinScaledFontSizeOverride = globalMermaidMinFontSizeOverride })
let globalMermaidMaxFontSizeOverride_ = mkLens (fun x -> x.GlobalMermaidMaxInputFontSizeOverride) (fun globalMermaidMaxFontSizeOverride x -> { x with GlobalMermaidMaxInputFontSizeOverride = globalMermaidMaxFontSizeOverride })
let autoCorrectWarningsOverride_ = mkLens (fun x -> x.AutoCorrectWarningsOverride) (fun autoCorrectWarningsOverride x -> { x with AutoCorrectWarningsOverride = autoCorrectWarningsOverride })
let autosizeEnabledOverride_ = mkLens (fun x -> x.AutosizeEnabledOverride) (fun autosizeEnabledOverride x -> { x with AutosizeEnabledOverride = autosizeEnabledOverride })

let overrides_ = mkLens (fun x -> x.Overrides) (fun overrides x -> { x with Overrides = overrides })
let sourceMdPath_ = mkLens (fun x -> x.SourceMdPath) (fun sourceMdPath x -> { x with SourceMdPath = sourceMdPath })
let slideNumberingStart_ = mkLens (fun x -> x.SlideNumberingStart) (fun slideNumberingStart x -> { x with SlideNumberingStart = slideNumberingStart })
let author_ = mkLens (fun x -> x.Author) (fun author x -> { x with Author = author })
let title_ = mkLens (fun x -> x.Title) (fun title x -> { x with Title = title })
let subtitle_ = mkLens (fun x -> x.Subtitle) (fun subtitle x -> { x with Subtitle = subtitle })
let footerText_ = mkLens (fun x -> x.FooterText) (fun footerText x -> { x with FooterText = footerText })
let slideNumberPrefix_ = mkLens (fun x -> x.SlideNumberPrefix) (fun slideNumberPrefix x -> { x with SlideNumberPrefix = slideNumberPrefix })
let globalTreeCrop_ = mkLens (fun x -> x.GlobalTreeCrop) (fun globalTreeCrop x -> { x with GlobalTreeCrop = globalTreeCrop })
let globalTextFontSize_ = mkLens (fun x -> x.GlobalTextFontSize) (fun globalTextFontSize x -> { x with GlobalTextFontSize = globalTextFontSize })
let globalCodeFontSize_ = mkLens (fun x -> x.GlobalCodeFontSize) (fun globalCodeFontSize x -> { x with GlobalCodeFontSize = globalCodeFontSize })
let globalTextSubListFontSize_ = mkLens (fun x -> x.GlobalTextSubListFontSize) (fun globalTextSubListFontSize x -> { x with GlobalTextSubListFontSize = globalTextSubListFontSize })
let globalTableFontSize_ = mkLens (fun x -> x.GlobalTableFontSize) (fun globalTableFontSize x -> { x with GlobalTableFontSize = globalTableFontSize })
let globalCaptionFontSize_ = mkLens (fun x -> x.GlobalCaptionFontSize) (fun globalCaptionFontSize x -> { x with GlobalCaptionFontSize = globalCaptionFontSize })
let globalTextLineHeight_ = mkLens (fun x -> x.GlobalTextLineHeight) (fun globalTextLineHeight x -> { x with GlobalTextLineHeight = globalTextLineHeight })
let globalTextParagraphSpacing_ = mkLens (fun x -> x.GlobalTextParagraphSpacing) (fun globalTextParagraphSpacing x -> { x with GlobalTextParagraphSpacing = globalTextParagraphSpacing })
let globalTextBulletSpacingFraction_ = mkLens (fun x -> x.GlobalTextBulletSpacingFraction) (fun globalTextBulletSpacingFraction x -> { x with GlobalTextBulletSpacingFraction = globalTextBulletSpacingFraction })
let globalMermaidFontSize_ = mkLens (fun x -> x.GlobalMermaidFontSize) (fun globalMermaidFontSize x -> { x with GlobalMermaidFontSize = globalMermaidFontSize })
let globalMermaidMinFontSize_ = mkLens (fun x -> x.GlobalMermaidMinScaledFontSize) (fun globalMermaidMinFontSize x -> { x with GlobalMermaidMinScaledFontSize = globalMermaidMinFontSize })
let globalMermaidMaxFontSize_ = mkLens (fun x -> x.GlobalMermaidMaxInputFontSize) (fun globalMermaidMaxFontSize x -> { x with GlobalMermaidMaxInputFontSize = globalMermaidMaxFontSize })
let autoCorrectWarnings_ = mkLens (fun x -> x.AutoCorrectWarnings) (fun autoCorrectWarnings x -> { x with AutoCorrectWarnings = autoCorrectWarnings })
let autosizeEnabled_ = mkLens (fun x -> x.AutosizeEnabled) (fun autosizeEnabled x -> { x with AutosizeEnabled = autosizeEnabled })

let templateLayoutGeometry_ = mkLens (fun (x: DeckInfo) -> x.TemplateLayoutGeometry) (fun templateLayoutGeometry x -> { x with DeckInfo.TemplateLayoutGeometry = templateLayoutGeometry })

let slides_ = mkLens (fun x -> x.Slides) (fun slides x -> { x with Slides = slides })
let hasTitleSlide_ = mkLens (fun x -> x.HasTitleSlide) (fun hasTitleSlide x -> { x with HasTitleSlide = hasTitleSlide })
let deckMeta_ = mkLens (fun x -> x.DeckMeta) (fun deckMeta x -> { x with DeckMeta = deckMeta })
let deckInfo_ = mkLens (fun x -> x.DeckInfo) (fun deckInfo x -> { x with DeckInfo = deckInfo })
let assetSummaries_ = mkLens (fun x -> x.AssetSummaries) (fun assetSummaries x -> { x with AssetSummaries = assetSummaries })

let runMermaid_ = mkLens (fun x -> x.RunMermaid) (fun runMermaid x -> { x with RunMermaid = runMermaid })
let mermaidCmd_ = mkLens (fun x -> x.MermaidCmd) (fun mermaidCmd x -> { x with MermaidCmd = mermaidCmd })
let mermaidCacheDir_ = mkLens (fun x -> x.MermaidCacheDir) (fun mermaidCacheDir x -> { x with MermaidCacheDir = mermaidCacheDir })
let mermaidLectureName_ = mkLens (fun x -> x.LectureName) (fun lectureName x -> { x with LectureName = lectureName })
let mermaidDeckMeta_ = mkLens (fun x -> x.DeckMeta) (fun deckMeta x -> { x with DeckMeta = deckMeta })
let mermaidTemplateLayoutGeometry_ = mkLens (fun (x: MermaidMarkdownInfo) -> x.TemplateLayoutGeometry) (fun templateLayoutGeometry x -> { x with MermaidMarkdownInfo.TemplateLayoutGeometry = templateLayoutGeometry })

let deck_ = mkLens (fun x -> x.Deck) (fun deck x -> { x with Deck = deck })
let markdown_ = mkLens (fun x -> x.Markdown) (fun markdown x -> { x with Markdown = markdown })
let resolvedSlideData_ = mkLens (fun x -> x.ResolvedSlideData) (fun resolvedSlideData x -> { x with ResolvedSlideData = resolvedSlideData })

let treeIndex_ = mkLens (fun x -> x.TreeIndex) (fun treeIndex x -> { x with TreeIndex = treeIndex })

let sourceData_ = mkLens (fun x -> x.SourceData) (fun sourceData x -> { x with SourceData = sourceData })
let unzipDir_ = mkLens (fun x -> x.UnzipDir) (fun unzipDir x -> { x with UnzipDir = unzipDir })
let log_ = mkLens (fun x -> x.Log) (fun log x -> { x with Log = log })
let adjustedSlides_ = mkLens (fun x -> x.AdjustedSlides) (fun adjustedSlides x -> { x with AdjustedSlides = adjustedSlides })
let slideImageState_ = mkLens (fun x -> x.SlideImageState) (fun slideImageState x -> { x with SlideImageState = slideImageState })

let outputSlideNumber_ = mkLens (fun x -> x.OutputSlideNumber) (fun outputSlideNumber x -> { x with OutputSlideNumber = outputSlideNumber })
let osiTitleText_ = mkLens (fun x -> x.OSITitleText) (fun osiTitleText x -> { x with OSITitleText = osiTitleText })

let lecturePath_ = mkLens (fun x -> x.LecturePath) (fun lecturePath x -> { x with LecturePath = lecturePath })
let logicalSlideNumber_ = mkLens (fun x -> x.LogicalSlideNumber) (fun logicalSlideNumber x -> { x with LogicalSlideNumber = logicalSlideNumber })
let problemOutputSlideNumber_ = mkLens (fun x -> x.ProblemOutputSlideNumber) (fun problemOutputSlideNumber x -> { x with ProblemOutputSlideNumber = problemOutputSlideNumber })
let placeholder_ = mkLens (fun x -> x.Placeholder) (fun placeholder x -> { x with Placeholder = placeholder })

let location_ = mkLens (fun x -> x.Location) (fun location x -> { x with Location = location })
let problem_ = mkLens (fun x -> x.Problem) (fun problem x -> { x with Problem = problem })
