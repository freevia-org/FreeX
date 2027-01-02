using System.IO;

namespace FreeW.App.Avalonia.Tests;

public sealed class VisualEvidencePageLayoutShotSourceTests
{
    [Fact]
    public void PageLayoutShot_OffersTrustedComparableInputDocxCaptureWithoutChangingRendererBehavior()
    {
        var source = File.ReadAllText(RepositoryFile("freew", "tools", "FreeW.PageLayoutShot", "Program.cs"));

        source.Should().Contain("--input-docx requires an existing .docx path.");
        source.Should().Contain("--input-page-count requires a positive integer.");
        source.Should().Contain("--input-output-stem requires a non-empty value.");
        source.Should().Contain("return RenderInputDocx(outDir, inputDocxCapture, inputPaginationReport);");
        source.Should().Contain("actualPageCount = fullView.PageCount");
        source.Should().Contain("var sourceDocument = DocxReader.Read(input.FullPath);");
        source.Should().Contain("forceWordComparablePageSurface: true");
        source.Should().Contain("bypassFixtureSource: true");
        source.Should().Contain("captureMode\"] = \"input-docx-comparable-page-surface\"");
        source.Should().Contain("inputDocxSha256");
        source.Should().Contain("inputSourceTrust\"] = \"explicit-path-sha256\"");
        source.Should().Contain("SHA256.HashData(sourceBytes)");
        source.Should().Contain("forceWordComparablePageSurface || ShouldCaptureWordComparablePageSurface(scenarioId)");
    }

    [Fact]
    public void PageLayoutShot_InputDocxUsesOwningSectionSurfaceForEachRequestedPhysicalPage()
    {
        var source = File.ReadAllText(RepositoryFile("freew", "tools", "FreeW.PageLayoutShot", "Program.cs"));

        source.Should().Contain("useInputDocxSectionPageSurface: true");
        source.Should().Contain("normalizeToWordBaselineRasterSurface: true");
        source.Should().Contain("var sectionPageSurface = useInputDocxSectionPageSurface");
        source.Should().Contain("ResolveInputDocxSectionPageSurfacePlan(sourceDocument, pageNumber, pageCount)");
        source.Should().Contain("BuildSectionGeometrySurfacePlans(document, pageCount)");
        source.Should().Contain("!document.Blocks.OfType<Paragraph>().Any(p => p.SectionBreak is not null)");
        source.Should().Contain("normalizeToWordBaselineRasterSurface || ShouldNormalizeSectionPageSurfaceToWordBaseline(scenarioId)");
    }

    [Fact]
    public void PageLayoutShot_NormalizesSectionPageSurfacesToTheWordBaselineRasterBounds()
    {
        var source = File.ReadAllText(RepositoryFile("freew", "tools", "FreeW.PageLayoutShot", "Program.cs"));

        source.Should().MatchRegex("ShouldCaptureWordComparablePageSurface\\([\\s\\S]*?string.Equals\\(scenarioId, \"f2-section-landscape\", StringComparison.OrdinalIgnoreCase\\)");
        source.Should().Contain("static bool ShouldNormalizeSectionPageSurfaceToWordBaseline(string scenarioId) =>");
        source.Should().Contain("NormalizeToWordBaselineRasterSurface(");
        source.Should().Contain("WordBaselineRasterSurfacePlanner.Build(source.Width, source.Height)");
    }

    [Fact]
    public void PageLayoutShot_CropsTrackedChangesToTheWordComparablePageSurface()
    {
        var source = File.ReadAllText(RepositoryFile("freew", "tools", "FreeW.PageLayoutShot", "Program.cs"));

        source.Should().MatchRegex("ShouldCaptureWordComparablePageSurface\\([\\s\\S]*?string.Equals\\(scenarioId, \"f2-tracked-changes\", StringComparison.OrdinalIgnoreCase\\)");
        source.Should().Contain("CropToDocumentPageSurface(");
    }

    [Fact]
    public void PageLayoutShot_CropsCommentsToTheWordComparablePageSurface()
    {
        var source = File.ReadAllText(RepositoryFile("freew", "tools", "FreeW.PageLayoutShot", "Program.cs"));

        source.Should().MatchRegex("ShouldCaptureWordComparablePageSurface\\([\\s\\S]*?string.Equals\\(scenarioId, \"f2-comments\", StringComparison.OrdinalIgnoreCase\\)");
        source.Should().Contain("CropToDocumentPageSurface(");
    }

    [Fact]
    public void PageLayoutShot_CropsOutOfBodyCommentsToTheWordComparablePageSurface()
    {
        var source = File.ReadAllText(RepositoryFile("freew", "tools", "FreeW.PageLayoutShot", "Program.cs"));

        source.Should().MatchRegex("ShouldCaptureWordComparablePageSurface\\([\\s\\S]*?string.Equals\\(scenarioId, \"f2-outofbody-comments\", StringComparison.OrdinalIgnoreCase\\)");
        source.Should().Contain("VisualEvidenceOutputPath(outDir, \"f2-outofbody-comments\", 1)");
        source.Should().Contain("FreeWVisualEvidenceDocumentFactory.BuildOutOfBodyCommentsReviewDocument");
    }

    [Fact]
    public void PageLayoutShot_CropsBorderWatermarkToTheWordComparablePageSurface()
    {
        var source = File.ReadAllText(RepositoryFile("freew", "tools", "FreeW.PageLayoutShot", "Program.cs"));

        source.Should().MatchRegex("ShouldCaptureWordComparablePageSurface\\([\\s\\S]*?string.Equals\\(scenarioId, \"page-composition-border-watermark\", StringComparison.OrdinalIgnoreCase\\)");
        source.Should().Contain("CropToDocumentPageSurface(");
    }

    [Fact]
    public void PageLayoutShot_CropsDrawingObjectsToTheWordComparablePageSurface()
    {
        var source = File.ReadAllText(RepositoryFile("freew", "tools", "FreeW.PageLayoutShot", "Program.cs"));

        source.Should().MatchRegex("ShouldCaptureWordComparablePageSurface\\([\\s\\S]*?string.Equals\\(scenarioId, \"drawing-objects-complex\", StringComparison.OrdinalIgnoreCase\\)");
        source.Should().Contain("CropToDocumentPageSurface(");
    }

    [Fact]
    public void PageLayoutShot_CropsReviewCompareToTheWordComparablePageSurface()
    {
        var source = File.ReadAllText(RepositoryFile("freew", "tools", "FreeW.PageLayoutShot", "Program.cs"));

        source.Should().MatchRegex("ShouldCaptureWordComparablePageSurface\\([\\s\\S]*?string.Equals\\(scenarioId, \"review-compare-visual-proof\", StringComparison.OrdinalIgnoreCase\\)");
        source.Should().Contain("CropToDocumentPageSurface(");
    }

    [Fact]
    public void PageLayoutShot_CropsReviewProofingToTheWordComparablePageSurface()
    {
        var source = File.ReadAllText(RepositoryFile("freew", "tools", "FreeW.PageLayoutShot", "Program.cs"));

        source.Should().MatchRegex("ShouldCaptureWordComparablePageSurface\\([\\s\\S]*?string.Equals\\(scenarioId, \"review-proofing-visual-depth\", StringComparison.OrdinalIgnoreCase\\)");
        source.Should().Contain("CropToDocumentPageSurface(");
    }

    [Fact]
    public void PageLayoutShot_CropsReviewProtectionProofingToTheWordComparablePageSurface()
    {
        var source = File.ReadAllText(RepositoryFile("freew", "tools", "FreeW.PageLayoutShot", "Program.cs"));

        source.Should().MatchRegex("ShouldCaptureWordComparablePageSurface\\([\\s\\S]*?string.Equals\\(scenarioId, \"review-protection-proofing-comments-only\", StringComparison.OrdinalIgnoreCase\\)");
        source.Should().Contain("CropToDocumentPageSurface(");
    }

    [Fact]
    public void PageLayoutShot_CropsReviewCombineToTheWordComparablePageSurface()
    {
        var source = File.ReadAllText(RepositoryFile("freew", "tools", "FreeW.PageLayoutShot", "Program.cs"));

        source.Should().MatchRegex("ShouldCaptureWordComparablePageSurface\\([\\s\\S]*?string.Equals\\(scenarioId, \"review-combine-visual-proof\", StringComparison.OrdinalIgnoreCase\\)");
        source.Should().Contain("CropToDocumentPageSurface(");
    }

    [Fact]
    public void PageLayoutShot_EmitsSharedVisualEvidenceManifestAndTrustChecks()
    {
        var source = File.ReadAllText(RepositoryFile("freew", "tools", "FreeW.PageLayoutShot", "Program.cs"));
        var project = File.ReadAllText(RepositoryFile("freew", "tools", "FreeW.PageLayoutShot", "FreeW.PageLayoutShot.csproj"));

        source.Should().Contain("FreeWVisualEvidencePlanner.WriteManifest(outDir, evidence)");
        source.Should().Contain("--scenario requires a scenario id.");
        source.Should().Contain("PageShotScenarioSelection.Add(args[i]);");
        source.Should().Contain("if (!bypassScenarioSelection && !PageShotScenarioSelection.Includes(scenarioId))");
        source.Should().Contain("PageShotScenarioSelection.Includes(\"page-composition-floating-image\")");
        source.Should().Contain("AddAvaloniaEvidence(");
        source.Should().Contain("FreeWVisualEvidencePlanner.BuildEvidenceRow(");
        source.Should().Contain("FreeWVisualEvidencePlanner.EnsureTrusted(row)");
        source.Should().Contain("ComputePngPixelStats(");
        source.Should().Contain("--fixtures-dir requires a directory.");
        source.Should().Contain("PageShotFixtureSource.Configure(args[i])");
        source.Should().Contain("PageShotFixtureSource.Resolve(");
        source.Should().Contain("DocxReader.Read(path)");
        source.Should().Contain("ScenarioFixtureAliases");
        source.Should().Contain("[\"page-composition-columns\"] = \"f2-columns\"");
        source.Should().Contain("var fixtureId = ScenarioFixtureAliases.TryGetValue(scenarioId, out var alias)");
        source.Should().Contain("page-composition-print-layout");
        source.Should().Contain("page-composition-columns");
        source.Should().Contain("static bool ShouldCaptureWordComparablePageSurface(string scenarioId) =>");
        source.Should().Contain("page-composition-border-watermark");
        source.Should().Contain("page-composition-floating-image");
        source.Should().Contain("f2-footnotes");
        source.Should().Contain("VisualEvidenceOutputPath(outDir, \"f2-footnotes\", 1)");
        source.Should().Contain("VisualEvidenceOutputPath(outDir, \"f2-footnotes\", 2)");
        source.Should().Contain("FreeWVisualEvidenceDocumentFactory.BuildFootnotePlacementDocument");
        source.Should().Contain("hasFootnotes: true");
        source.Should().Contain("f2-endnotes");
        source.Should().Contain("VisualEvidenceOutputPath(outDir, \"f2-endnotes\", 1)");
        source.Should().Contain("VisualEvidenceOutputPath(outDir, \"f2-endnotes\", 2)");
        source.Should().NotContain("VisualEvidenceOutputPath(outDir, \"f2-endnotes\", 3)");
        source.Should().Contain("FreeWVisualEvidenceDocumentFactory.BuildEndnotePlacementDocument");
        source.Should().Contain("hasEndnotes: true");
        source.Should().NotContain("isSyntheticPage: true");
        source.Should().MatchRegex("label: \"F2 Endnotes p2\"[\\s\\S]*?viewportOffsetY: 1100,\\s*hasEndnotes: true\\s*\\);");
        source.Should().Contain("AddNoteRegionOverlayIfNeeded(");
        source.Should().Contain("BuildEvidenceNoteRegionPlan(");
        source.Should().Contain("CropToDocumentPageSurface(");
        source.Should().Contain("var cropPageNumber = sectionPageSurface is null ? pageNumber : 1;");
        source.Should().MatchRegex("var cropPageNumber = sectionPageSurface is null \\? pageNumber : 1;[\\s\\S]*?cropPageNumber,\\s*viewportOffsetY,\\s*WordComparableContentOffsetY\\(scenarioId, pageNumber\\),\\s*renderedPageBounds");
        source.Should().Contain("view.GetRenderedPageBounds(cropPageNumber - 1)");
        source.Should().Contain("static int WordComparableContentOffsetY(string scenarioId, int pageNumber)");
        source.Should().Contain("string.Equals(scenarioId, \"f2-footnotes\", StringComparison.OrdinalIgnoreCase)");
        source.Should().Contain("string.Equals(scenarioId, \"f2-endnotes\", StringComparison.OrdinalIgnoreCase) && pageNumber == 1");
        source.Should().MatchRegex("ShouldCaptureWordComparablePageSurface\\([\\s\\S]*?string.Equals\\(scenarioId, \"f2-hf-images\", StringComparison.OrdinalIgnoreCase\\)");
        source.Should().Contain("pageChromeMask");
        source.Should().Contain("DocumentViewLayoutPlanner.BuildSurfacePlan(");
        source.Should().Contain("pageTopInViewport = (renderedPageBounds?.Y ?? surfacePlan.PageTopDip(pageIndex)) - viewportOffsetY");
        source.Should().Contain("noteRegionOverlayApplied: false");
        source.Should().Contain("noteRegionOverlayApplied: true");
        source.Should().Contain("DocumentNoteRegionPlanner.BuildFootnoteRegion");
        source.Should().Contain("DocumentNoteRegionPlanner.BuildEndnoteRegion");
        source.Should().Contain("[\"noteRegionRenderStatus\"] = noteRegionOverlayApplied");
        source.Should().Contain("\"avalonia-document-view\"");
        source.Should().Contain("\"shared-plan-overlay\"");
        source.Should().Contain("f2-section-landscape");
        source.Should().Contain("VisualEvidenceOutputPath(outDir, \"f2-section-landscape\", 1)");
        source.Should().Contain("VisualEvidenceOutputPath(outDir, \"f2-section-landscape\", 2)");
        source.Should().Contain("FreeWVisualEvidenceDocumentFactory.BuildSectionGeometryDocument");
        source.Should().Contain("sectionGeometryRenderStatus");
        source.Should().Contain("BuildSectionGeometrySurfacePlans");
        source.Should().Contain("avalonia-section-page-surface");
        source.Should().Contain("sectionSurfaceCaptureWidthDip");
        source.Should().Contain("sectionSurfaceCaptureHeightDip");
        source.Should().NotContain("avalonia-global-page-surface-no-section-page-break");
        source.Should().Contain("SectionGeometryRendererScenarioIds");
        source.Should().Contain("f2-tracked-changes");
        source.Should().Contain("VisualEvidenceOutputPath(outDir, \"f2-tracked-changes\", 1)");
        source.Should().Contain("FreeWVisualEvidenceDocumentFactory.BuildTrackedChangesReviewDocument");
        source.Should().Contain("f2-comments");
        source.Should().Contain("VisualEvidenceOutputPath(outDir, \"f2-comments\", 1)");
        source.Should().Contain("FreeWVisualEvidenceDocumentFactory.BuildCommentsReviewDocument");
        source.Should().Contain("review-proofing-visual-depth");
        source.Should().Contain("VisualEvidenceOutputPath(outDir, \"review-proofing-visual-depth\", 1)");
        source.Should().Contain("FreeWVisualEvidenceDocumentFactory.BuildReviewProofingVisualDepthDocument");
        source.Should().Contain("review-protection-proofing-comments-only");
        source.Should().Contain("VisualEvidenceOutputPath(outDir, \"review-protection-proofing-comments-only\", 1)");
        source.Should().Contain("FreeWVisualEvidenceDocumentFactory.BuildReviewProtectionProofingEvidenceDocument");
        source.Should().Contain("review-compare-visual-proof");
        source.Should().Contain("VisualEvidenceOutputPath(outDir, \"review-compare-visual-proof\", 1)");
        source.Should().Contain("FreeWVisualEvidenceDocumentFactory.BuildReviewCompareVisualProofDocument");
        source.Should().Contain("review-combine-visual-proof");
        source.Should().Contain("VisualEvidenceOutputPath(outDir, \"review-combine-visual-proof\", 1)");
        source.Should().Contain("FreeWVisualEvidenceDocumentFactory.BuildReviewCombineVisualProofDocument");
        source.Should().Contain("ReviewRendererScenarioIds");
        source.Should().Contain("field-page-number-variants");
        source.Should().Contain("VisualEvidenceOutputPath(outDir, \"field-page-number-variants\", 1)");
        source.Should().Contain("VisualEvidenceOutputPath(outDir, \"field-page-number-variants\", 2)");
        source.Should().Contain("VisualEvidenceOutputPath(outDir, \"field-page-number-variants\", 3)");
        source.Should().Contain("VisualEvidenceOutputPath(outDir, \"field-page-number-variants\", 4)");
        source.Should().Contain("fieldPageNumberP4Path");
        source.Should().Contain("alignViewportToRequestedPage: true");
        source.Should().Contain("bool alignViewportToRequestedPage = false");
        source.Should().Contain("surfacePlan.PageTopDip(pageNumber - 1)");
        source.Should().Contain("string.Equals(scenarioId, \"field-page-number-variants\", StringComparison.OrdinalIgnoreCase)");
        source.Should().Contain("FreeWVisualEvidenceDocumentFactory.BuildFieldPageNumberVariantsDocument");
        source.Should().Contain("references-heavy-fields");
        source.Should().Contain("VisualEvidenceOutputPath(outDir, \"references-heavy-fields\", 1)");
        source.Should().Contain("VisualEvidenceOutputPath(outDir, \"references-heavy-fields\", 2)");
        source.Should().Contain("FreeWVisualEvidenceDocumentFactory.BuildReferencesHeavyFieldDocument");
        source.Should().Contain("legal-reference-section-page-numbers");
        source.Should().Contain("VisualEvidenceOutputPath(outDir, \"legal-reference-section-page-numbers\", 1)");
        source.Should().Contain("VisualEvidenceOutputPath(outDir, \"legal-reference-section-page-numbers\", 2)");
        source.Should().Contain("FreeWVisualEvidenceDocumentFactory.BuildLegalReferenceSectionPageNumbersDocument");
        source.Should().Contain("equation-structures");
        source.Should().Contain("VisualEvidenceOutputPath(outDir, \"equation-structures\", 1)");
        source.Should().Contain("FreeWVisualEvidenceDocumentFactory.BuildEquationStructuresDocument");
        source.Should().Contain("string.Equals(scenarioId, \"equation-structures\", StringComparison.OrdinalIgnoreCase)");
        source.Should().Contain("string.Equals(scenarioId, \"chart-smartart-complex\", StringComparison.OrdinalIgnoreCase)");
        source.Should().Contain("string.Equals(scenarioId, \"object-format-position-size-style\", StringComparison.OrdinalIgnoreCase)");
        source.Should().Contain("string.Equals(scenarioId, \"table-layout-complex\", StringComparison.OrdinalIgnoreCase)");
        source.Should().Contain("string.Equals(scenarioId, \"table-pagination-repeat-header\", StringComparison.OrdinalIgnoreCase)");
        source.Should().Contain("string.Equals(scenarioId, \"table-page-composition-stress\", StringComparison.OrdinalIgnoreCase)");
        source.Should().Contain("string.Equals(scenarioId, \"wordart-watermark-stress\", StringComparison.OrdinalIgnoreCase)");
        source.Should().Contain("string.Equals(scenarioId, \"wordart-picture-watermark-layout\", StringComparison.OrdinalIgnoreCase)");
        source.Should().Contain("ResolveAvaloniaHeaderSlotName(expectationDocument, pageNumber)");
        source.Should().Contain("ResolveAvaloniaFooterSlotName(expectationDocument, pageNumber)");
        source.Should().Contain("VisualEvidenceOutputPath(outDir, \"f2-hf-images\", 1)");
        source.Should().Contain("VisualEvidenceOutputPath(outDir, \"f2-hf-images\", 2)");
        source.Should().Contain("FreeWVisualEvidenceDocumentFactory.BuildMultiSectionHeaderFooterImageDocument");
        source.Should().Contain("VisualEvidenceOutputPath(outDir, \"f2-hf-oddeven\", 1)");
        source.Should().Contain("VisualEvidenceOutputPath(outDir, \"f2-hf-oddeven\", 2)");
        source.Should().Contain("BuildOddEvenHeadersDocument");
        source.Should().Contain("string.Equals(scenarioId, \"f2-hf-oddeven\", StringComparison.OrdinalIgnoreCase)");
        source.Should().Contain("ResolveSectionPageSurfacePlan(scenarioId, sourceDocument, pageNumber, pageCount)");
        source.Should().Contain("SectionPageSurfaceRendererScenarioIds");
        source.Should().Contain("\"avalonia-section-page-surface\"");
        source.Should().Contain("sectionPageSurfaceEvidence");
        source.Should().Contain("evidenceDocument: sectionPageSurface is null ? null : sourceDocument");
        source.Should().Contain("table-layout-complex");
        source.Should().Contain("FreeWVisualEvidenceDocumentFactory.BuildComplexTableLayoutDocument");
        source.Should().Contain("table-pagination-repeat-header");
        source.Should().Contain("VisualEvidenceOutputPath(outDir, \"table-pagination-repeat-header\", 1)");
        source.Should().Contain("VisualEvidenceOutputPath(outDir, \"table-pagination-repeat-header\", 2)");
        source.Should().Contain("FreeWVisualEvidenceDocumentFactory.BuildTablePaginationRepeatHeaderDocument");
        source.Should().Contain("table-page-composition-stress");
        source.Should().Contain("VisualEvidenceOutputPath(outDir, \"table-page-composition-stress\", 1)");
        source.Should().Contain("VisualEvidenceOutputPath(outDir, \"table-page-composition-stress\", 2)");
        source.Should().Contain("VisualEvidenceOutputPath(outDir, \"table-page-composition-stress\", 3)");
        source.Should().Contain("FreeWVisualEvidenceDocumentFactory.BuildTablePageCompositionStressDocument");
        source.Should().Contain("drawing-objects-complex");
        source.Should().Contain("FreeWVisualEvidenceDocumentFactory.BuildDrawingObjectsCompositionDocument");
        source.Should().Contain("object-format-position-size-style");
        source.Should().Contain("VisualEvidenceOutputPath(outDir, \"object-format-position-size-style\", 1)");
        source.Should().Contain("FreeWVisualEvidenceDocumentFactory.BuildObjectFormatPositionSizeStyleDocument");
        source.Should().Contain("chart-smartart-complex");
        source.Should().Contain("VisualEvidenceOutputPath(outDir, \"chart-smartart-complex\", 1)");
        source.Should().Contain("VisualEvidenceOutputPath(outDir, \"chart-smartart-complex\", 2)");
        source.Should().Contain("FreeWVisualEvidenceDocumentFactory.BuildChartSmartArtCompositionDocument");
        source.Should().Contain("wordart-watermark-stress");
        source.Should().Contain("FreeWVisualEvidenceDocumentFactory.BuildWordArtWatermarkStressDocument");
        source.Should().Contain("wordart-picture-watermark-layout");
        source.Should().Contain("FreeWVisualEvidenceDocumentFactory.BuildWordArtPictureWatermarkLayoutDocument");
        source.Should().Contain("FreeWVisualEvidenceDocumentFactory.BuildBackstagePrintExportDocument");
        source.Should().Contain("backstage-print-preview-fidelity");
        source.Should().Contain("backstage-pdf-export-fidelity");
        source.Should().Contain("VisualEvidenceOutputPath(outDir, \"backstage-print-preview-fidelity\", 1)");
        source.Should().Contain("VisualEvidenceOutputPath(outDir, \"backstage-pdf-export-fidelity\", 2)");
        source.Should().Contain("viewportOffsetY: 1100");
        source.Should().Contain("pageNumber: pageNumber");
        source.Should().Contain("pageCount: pageCount");
        source.Should().Contain("refusing placeholder fallback for backstage renderer evidence");
        source.Should().Contain("metadata[\"backstageArtifactKind\"] = BackstageArtifactKindForScenario(scenarioId);");
        source.Should().Contain("metadata[\"backstagePipeline\"] = BackstagePipelineForScenario(scenarioId);");
        source.Should().Contain("metadata[\"backstageCaptureRoute\"] = BackstageCaptureRouteForScenario(scenarioId);");
        source.Should().Contain("\"print-preview-fixed-layout\"");
        source.Should().Contain("\"pdf-export-rasterized\"");
        source.Should().Contain("\"print-preview-fixed-layout-artifact\"");
        source.Should().Contain("\"pdf-export-rasterized-artifact\"");
        source.Should().Contain("\"backstage-print-preview-fixed-layout-capture\"");
        source.Should().Contain("\"backstage-pdf-export-raster-capture\"");
        source.Should().Contain("refusing placeholder fallback for review renderer evidence");
        source.Should().Contain("freew_columns_layout.png");
        source.Should().Contain("freew_border_watermark.png");
        source.Should().Contain("FreeWVisualEvidencePlanner.BuildSectionOwnerId");
        source.Should().Contain("hostId: \"avalonia-page-layout-shot\"");
        project.Should().Contain("FreeW.App.Presentation");
    }

    [Fact]
    public void AvaloniaDocumentView_RendersPictureWatermarkThroughSharedPlanner()
    {
        var source = File.ReadAllText(RepositoryFile("freew", "FreeW.App.Avalonia", "Editing", "DocumentView.cs"));

        source.Should().Contain("DrawPictureWatermark(context, pageRect, wm)");
        source.Should().Contain("WatermarkVisualPlanner.BuildPictureLayout(");
        source.Should().Contain("context.PushOpacity(plan.Opacity)");
        source.Should().NotContain("wm.IsPicture || string.IsNullOrWhiteSpace(wm.Text)");
    }

    [Fact]
    public void AvaloniaDocumentView_RendersTextWatermarkThroughSharedVmlPlanner()
    {
        var source = File.ReadAllText(RepositoryFile("freew", "FreeW.App.Avalonia", "Editing", "DocumentView.cs"));

        source.Should().Contain("WatermarkVisualPlanner.BuildTextLayout(wm, pageRect.Width, pageRect.Height)");
        source.Should().Contain("WatermarkVisualPlanner.ResolveTextPathFontSize(plan, unitText.Width)");
        source.Should().Contain("FontStyle.Normal, FontWeight.Normal");
        source.Should().Contain("Matrix.CreateRotation(plan.RotationDegrees * Math.PI / 180.0)");
        source.Should().NotContain("Math.Min(pageRect.Width, 480) / Math.Max(4, wm.Text.Length) * 1.6");
    }

    [Fact]
    public void AvaloniaDocumentView_RendersChartSceneTextInScenePixelsAndAroundItsAnchor()
    {
        var source = File.ReadAllText(RepositoryFile("freew", "FreeW.App.Avalonia", "Editing", "DocumentView.cs"));

        source.Should().Contain("var formatted = BuildChartSceneText(text);");
        source.Should().Contain("internal FormattedText BuildChartSceneText(ChartSceneText text)");
        source.Should().Contain("text.Kind == ChartSceneTextKind.Title ? \"Aptos\" : \"Calibri\"");
        source.Should().Contain("Math.Max(1, text.FontSize)");
        source.Should().Contain("Matrix.CreateRotation(text.RotationDegrees * Math.PI / 180) *");
        source.Should().Contain("Matrix.CreateTranslation(text.X, text.Y)");
    }

    [Fact]
    public void AvaloniaDocumentView_UsesPixelCenteredOpaqueColumnRules()
    {
        var source = File.ReadAllText(RepositoryFile("freew", "FreeW.App.Avalonia", "Editing", "DocumentView.cs"));

        // Immutable because the rule pen is a static field: a mutable Pen carries affinity to the
        // thread that built it and the compositor reads it again on the render thread.
        source.Should().Contain("new ImmutablePen(new ImmutableSolidColorBrush(Colors.Black), 1.0)");
        source.Should().Contain("var pixelCenteredX = Math.Floor(gapCentreX) - 0.5");
        source.Should().Contain("new Point(pixelCenteredX, ruleTop)");
    }

    [Fact]
    public void AvaloniaDocumentView_UsesSerializedGradientAngleForWordArt()
    {
        var source = File.ReadAllText(RepositoryFile("freew", "FreeW.App.Avalonia", "Editing", "DocumentView.cs"));

        source.Should().Contain("var angleRadians = fill.GradientAngle / 60000.0 * Math.PI / 180.0");
        source.Should().Contain("StartPoint = new RelativePoint(0.5 - cos * 0.5, 0.5 - sin * 0.5, RelativeUnit.Relative)");
        source.Should().Contain("EndPoint = new RelativePoint(0.5 + cos * 0.5, 0.5 + sin * 0.5, RelativeUnit.Relative)");
    }

    [Fact]
    public void AvaloniaDocumentView_CalibratesImportedMultiGradientArchUpWordArtLocally()
    {
        var source = File.ReadAllText(RepositoryFile("freew", "FreeW.App.Avalonia", "Editing", "DocumentView.cs"));

        source.Should().Contain("Style: WordArtStyle.GradFillMulti");
        source.Should().Contain("Warp: WordArtWarp.ArchUp");
        source.Should().Contain("FontSizePt: > 33 and < 35");
        source.Should().Contain("isPrimaryGlowBlueStress || isImportedGradFillMultiArchUp");
        source.Should().Contain("new Vector(0, -16)");
        source.Should().Contain("? 0.74 : isPrimaryGlowBlueStress ? 1.125 : 1.0");
    }

    [Fact]
    public void AvaloniaDocumentView_CalibratesImportedGlowBlueWave1PhaseLocally()
    {
        var source = File.ReadAllText(RepositoryFile("freew", "FreeW.App.Avalonia", "Editing", "DocumentView.cs"));

        source.Should().Contain("bool usePrimaryGlowBlueWaveCalibration = false");
        source.Should().Contain("CenterYNormalized = 0.5 + (0.5 - placement.CenterYNormalized) * 1.35");
        source.Should().Contain("RotationRadians = -placement.RotationRadians * 0.4");
        source.Should().Contain("fillWarpedTextWidth, isPrimaryGlowBlueStress");
        source.Should().Contain("Word's 8-DIP GlowBlue halo is a continuous ramp");
        source.Should().Contain("(9, 0.02), (8, 0.03), (7, 0.05), (6, 0.11), (5, 0.25)");
        source.Should().Contain("(4, 0.33), (3, 0.10), (2, 0.07), (1, 0.07)");
    }

    [Fact]
    public void AvaloniaDocumentView_RegistersPageBorderStrokeInsideSerializedInset()
    {
        var source = File.ReadAllText(RepositoryFile("freew", "FreeW.App.Avalonia", "Editing", "DocumentView.cs"));

        source.Should().Contain("rect = pageRect.Deflate(new Thickness(inset + 1.5))");
    }

    [Fact]
    public void AvaloniaDocumentView_UsesSharedWordPageBorderWaveSegments()
    {
        var source = File.ReadAllText(RepositoryFile("freew", "FreeW.App.Avalonia", "Editing", "DocumentView.cs"));

        source.Should().Contain("PageBorderWaveVisualPlanner.BuildFrame(frame.Width, frame.Height, edgeInset)");
        source.Should().Contain("PageBorderWaveVisualPlanner.BuildFrame(frameWidthDip, frameHeightDip, edgeInsetDip)");
        source.Should().Contain("PageBorderWaveVisualPlanner.StrokeOpacity");
    }

    [Fact]
    public void AvaloniaDocumentView_UsesSharedDecorativePageBorderPlanForLiveAndPdf()
    {
        var source = File.ReadAllText(RepositoryFile("freew", "FreeW.App.Avalonia", "Editing", "DocumentView.cs"));
        var planner = File.ReadAllText(RepositoryFile(
            "freew", "FreeW.App.Presentation", "DocumentView", "PageBorderArtVisualPlanner.cs"));

        source.Should().Contain("TryDrawPageBorderArt(context, pb, artFrame, artInset)");
        source.Should().Contain("PageBorderArtVisualPlanner.TryBuildFramePlan(");
        source.Should().Contain("return BuildPdfPageBorderArtOps(artPlan, artOriginXDip, artOriginTopDip, pageHeightPt)");
        source.Should().Contain("foreach (var fill in plan.Fills)");
        source.Should().Contain("foreach (var polygon in plan.Polygons)");
        source.Should().Contain("foreach (var line in plan.Lines)");
        source.Should().Contain("foreach (var figure in plan.CubicFigures)");
        source.Should().Contain("figure.IsClosed");
        source.Should().Contain("figure.StrokeWidthDip / PxPerPoint");
        source.Should().NotContain("BuildPdfAppleBorderOps");
        source.Should().NotContain("BuildPdfShadowedSquareBorderOps");
        source.Should().NotContain("BuildPdfShorebirdTrackBorderOps");
        source.Should().NotContain("BuildPdfBatBorderOps");
        source.Should().NotContain("BuildPdfFilledShapeBorderOps");
        source.Should().NotContain("BuildPdfDecorativeArchBorderOps");
        foreach (var specializedPlannerCall in new[]
                 {
                     "TryBuildApplesFrame(",
                     "TryBuildShadowedSquaresFrame(",
                     "TryBuildShorebirdTracksFrame(",
                     "TryBuildBatsFrame(",
                     "TryBuildMapleMuffinsFrame(",
                     "TryBuildCakeSliceFrame(",
                     "TryBuildBirdsFlightFrame(",
                     "TryBuildPaintedEggsFrame(",
                     "TryBuildCandyCornFrame(",
                     "TryBuildIceCreamConesFrame(",
                     "TryBuildPeopleFrame(",
                     "TryBuildFlowersRosesFrame(",
                     "TryBuildVineFrame(",
                     "TryBuildPapyrusFrame(",
                     "TryBuildWeavingRibbonFrame(",
                     "TryBuildDecorativeArchFrame(",
                     "TryBuildHandmade2Frame(",
                 })
        {
            source.Should().NotContain($"PageBorderArtVisualPlanner.{specializedPlannerCall}");
        }
        source.Should().Contain("BorderLineStyle.Dotted");
        source.Should().Contain("BorderLineStyle.Dashed");
        source.Should().Contain("BorderLineStyle.Wave");
        source.Should().Contain("BorderLineStyle.Double");
        source.Should().Contain("new Free.Shared.Pdf.PdfStrokeRect(x, y, width, height, color, widthPt, dash)");
        planner.Should().Contain("bool Antialias = false");
        planner.Should().Contain("Antialias: true");
    }

    [Fact]
    public void AvaloniaDocumentView_UsesSharedPageBorderVisibilitySemantics()
    {
        var source = File.ReadAllText(RepositoryFile("freew", "FreeW.App.Avalonia", "Editing", "DocumentView.cs"));

        source.Should().Contain("PageBorderVisibilityPlanner.ShouldRender(pageBorder.Display, section.SectionRelativePageNumber - 1)");
        source.Should().Contain("PageBorderVisibilityPlanner.ShouldRender(pb.Display, section.SectionRelativePageNumber - 1)");
        source.Should().Contain("DrawPageBordersForLayer(context, PageBorderRenderLayer.BehindText)");
        source.Should().Contain("DrawPageBordersForLayer(context, PageBorderRenderLayer.InFrontOfText)");
        source.Should().Contain("PageBorderVisibilityPlanner.LayerFor(border.ZOrder)");
    }

    [Fact]
    public void AvaloniaDocumentView_ReservesWordLikeFootnoteBodyClearanceWithoutChangingNotePaint()
    {
        var source = File.ReadAllText(RepositoryFile("freew", "FreeW.App.Avalonia", "Editing", "DocumentView.cs"));

        source.Should().Contain("private const double FootnoteBodyReserveSafetyDip = 24.0;");
        source.Should().Contain("plan.Pages[0].EstimatedHeightDip + FootnoteTopPadding + FootnoteBodyReserveSafetyDip");
        source.Should().Contain("plan.Pages[^1].EstimatedHeightDip + FootnoteTopPadding + FootnoteBodyReserveSafetyDip");
    }

    [Fact]
    public void AvaloniaDocumentView_AppliesExplicitParagraphSpacingInsideTableCells()
    {
        var source = File.ReadAllText(RepositoryFile("freew", "FreeW.App.Avalonia", "Editing", "DocumentView.cs"));

        source.Should().Contain("(double Before, double After) CellParagraphSpacing(Paragraph paragraph)");
        source.Should().Contain("formatting.SpaceAfterIsSet ? Math.Max(0, formatting.SpaceAfterPt) * PxPerPoint : 0");
        source.Should().Contain("ty += paragraphSpacing.After;");
    }

    [Fact]
    public void AvaloniaDocumentView_UsesCellSpacingForPhysicalCellSurfacesWithoutChangingPaginationMeasurement()
    {
        var source = File.ReadAllText(RepositoryFile("freew", "FreeW.App.Avalonia", "Editing", "DocumentView.cs"));

        source.Should().Contain("var cellSpacingInset = table.CellSpacingPt is > 0");
        // The helper gained a merged-span end row and is now written one parameter per line, so match
        // its name and parameters rather than a single-line signature literal.
        source.Should().Contain("Rect SurfaceRectFor(");
        source.Should().MatchRegex(
            @"Rect SurfaceRectFor\(\s*double x,\s*double y,\s*double width,\s*double height,\s*int startCol,\s*int span,\s*int rowIndex,\s*int endRowIndex\)");
        source.Should().MatchRegex(
            @"var rect = SurfaceRectFor\(\s*cellX,\s*rowPageSpaceY,\s*cellWidth,\s*mergedSpanHeight,\s*startCol,\s*span,\s*r,\s*mergedEndRow\);");
        // AV-TBL-MARGINS: the uniform `pad` constant was replaced by real per-cell top/left margins
        // (cell.Margins ?? table.DefaultCellMargins ?? TableCellMargins.Default), but the content
        // origin still derives from the cell-spacing-aware `rect` from SurfaceRectFor -- that is what
        // this test actually guards, so the pinned literals follow the rename.
        source.Should().MatchRegex(
            @"var contentTopY = rotatedCell\s*\? rotatedOrigin.Y\s*:\s*rect.Top \+ topPad \+ vAlignOffset;");
        source.Should().MatchRegex(
            @"var tx = \(rotatedCell \? rotatedOrigin.X : rect.Left \+ leftPad\)\s*\+ markerInset \+ position.XShift;");
    }

    [Fact]
    public void AvaloniaDocumentView_TreatsTableCellRunNewlinesAsHardLineBreaks()
    {
        var source = File.ReadAllText(RepositoryFile("freew", "FreeW.App.Avalonia", "Editing", "DocumentView.cs"));

        source.Should().Contain("var isHardBreak = ch is '\\r' or '\\n';");
        source.Should().Contain("IsHardBreak: isHardBreak");
        source.Should().Contain("if (items[index].IsHardBreak)");
        source.Should().Contain("AddLine(lineStart, index);");
    }

    [Fact]
    public void AvaloniaDocumentView_UsesWordArtFillAsFieldAndContrastingText()
    {
        var source = File.ReadAllText(RepositoryFile("freew", "FreeW.App.Avalonia", "Editing", "DocumentView.cs"));

        source.Should().Contain("DrawingObjectFillKind.Solid when TryParseAvaloniaColor(fill.ColorHex, out var color)");
        source.Should().Contain("WordArtForegroundPolicy.ResolveColorHex(wd.Style, wd.Fill)");
        source.Should().NotContain("effects.GlowOpacity * 0.18");
        source.Should().NotContain("DashStyle([3, 3], 0)");
        source.Should().NotContain("$\"~{wd.Warp}\"");
        source.Should().Contain("Text: \"FreeW CONFIDENTIAL\"");
        source.Should().Contain("Style: WordArtStyle.GlowBlue");
        source.Should().Contain("wd.Rect.Y - (isPrimaryGlowBlueStress ? 3 : 1)");
        source.Should().Contain("Warp: WordArtWarp.Wave1");
        source.Should().Contain("? new Vector(-1, 3)");
        source.Should().Contain("isPrimaryGlowBlueStress ? 1.125 : 1.0");
        source.Should().Contain("? 0.964");
        source.Should().Contain("foreach (var (spread, opacity) in new (double Spread, double Opacity)[]");
        source.Should().Contain("OffsetAndInflate(rect, 0, 0, spread)");
        source.Should().Contain("EffectBrush(glowColor, opacity)");
        source.Should().Contain("Text: \"Review Copy\"");
        source.Should().Contain("BuildSecondaryFillGoldMaterialBrush()");
    }

    [Fact]
    public void WordBaselineEvidenceScript_CanForceDeterministicNoWordSummary()
    {
        var source = File.ReadAllText(RepositoryFile("tools", "Run-FreeWWordBaselineEvidence.ps1"));

        source.Should().Contain("[switch]$NoWord");
        source.Should().Contain("forcedNoWord = [bool]$NoWord");
        source.Should().Contain("if (-not $AllowMissingWord -and -not $NoWord)");
        source.Should().Contain("if ($NoWord) {");
        source.Should().Contain("Word baseline skipped by -NoWord; no COM probe or Word process launch attempted");
        source.Should().Contain("Test-ComProgIdAvailable $WordApplicationProgId");
        source.IndexOf("if ($NoWord) {", StringComparison.Ordinal)
            .Should().BeLessThan(source.IndexOf("Test-ComProgIdAvailable $WordApplicationProgId", StringComparison.Ordinal));
        source.IndexOf("if ($NoWord) {", StringComparison.Ordinal)
            .Should().BeLessThan(source.IndexOf("& powershell.exe @wordExportArgs", StringComparison.Ordinal));
    }

    private static string RepositoryFile(params string[] parts) =>
        TestWorkspaceFileLocator.Find(parts);
}
