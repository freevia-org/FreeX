using System.Security.Cryptography;
using System.IO.Compression;
using System.Reflection;
using System.Text.Json;
using Avalonia;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using FreeW.App.Avalonia.Editing;
using FreeW.App.Avalonia.Pdf;
using FreeW.App.Presentation.Editing;
using FreeW.Core.IO;
using FreeW.Core.Model;
using UglyToad.PdfPig;
using Paint = FreeW.App.Avalonia.Rendering.Tests.BodyTableGlyphPdfSaveTests;
using DrawingGroup = Avalonia.Media.DrawingGroup;

namespace FreeW.App.Avalonia.Rendering.Tests;

public sealed class OpenDocumentPreviewProjectionTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(EmbeddedFontSkiaApp).Assembly);

    [Theory]
    [InlineData("Paragraph")]
    [InlineData("Table")]
    [InlineData("Chart")]
    [InlineData("SmartArt")]
    [InlineData("Design")]
    public Task AllFamiliesActuallyPaintTheIsolatedRequestedStyleAndCancelToCanonical(string family) => Run(() =>
    {
        var source = Document(family); using var open = new OpenDocumentEditingSession(source);
        using var view = new DocumentView(); view.AttachDocument(open); Select(view, family);
        var before = Snapshot(source); var state = open.GetCommittedState();
        // Independent, fresh authored fixtures retain the real model's native policy. Going through
        // the same DOCX snapshot on both sides would mask any snapshot-induced display changes.
        using var baselineView = Paint.Layout(Document(family));
        var baseline = Raster(baselineView);
        var expected = Document(family); ApplyExpected(expected, family);
        using var expectedView = Paint.Layout(expected);
        var requested = Raster(expectedView);
        requested.Should().NotBe(baseline, "the fixture's requested style has a visible paint effect");

        Preview(view, family);
        Raster(view).Should().Be(requested, "hover must draw the real requested style, not merely suppress source writes");
        Snapshot(source).Should().Be(before); open.GetCommittedState().Should().Be(state);
        view.Document.Should().BeSameAs(source); view.CanUndo.Should().BeFalse();
        Snapshot(DocxSnapshotCodec.Clone(source)).Should().Be(Snapshot(DocxSnapshotCodec.Clone(baselineView.Document)));

        Cancel(view, family);
        ProjectionSurface(view).Should().BeNull();
        using var canonicalView = Paint.Layout(source);
        Raster(canonicalView).Should().Be(baseline);
        // Clear object-selection chrome through the ordinary semantic load; disposal/cancel must not
        // write any transient snapshot data back to the real source.
        view.LoadDocument(TextDocument.CreateEmpty());
        Snapshot(source).Should().Be(before); open.GetCommittedState().Should().Be(state);
    });

    [Theory]
    [InlineData("Paragraph")]
    [InlineData("Table")]
    [InlineData("Chart")]
    [InlineData("SmartArt")]
    [InlineData("Design")]
    public Task CommitUsesOneCanonicalCommandAndPeerHistoryRestoresThePreHoverSource(string family) => Run(() =>
    {
        var source = Document(family); using var open = new OpenDocumentEditingSession(source);
        using var view = new DocumentView(); using var peer = new DocumentView();
        view.AttachDocument(open); peer.AttachDocument(open); Select(view, family);
        var before = Snapshot(source);
        var transitions = new List<DocumentCommittedTransition>();
        using var observation = open.ObserveCommittedTransitions(transitions.Add, _ => { });
        Preview(view, family); Snapshot(source).Should().Be(before); transitions.Should().BeEmpty();
        Commit(view, family); transitions.Should().ContainSingle();
        var accepted = Snapshot(source); accepted.Should().NotBe(before);
        peer.Undo(); Snapshot(source).Should().Be(before);
        peer.Redo(); Snapshot(source).Should().Be(accepted);
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task PeerEditWhileHoveringWinsAndSaveUsesCanonicalFormatting(bool sameTarget) => Run(() =>
    {
        var source = Document("Paragraph"); using var open = new OpenDocumentEditingSession(source);
        using var view = new DocumentView(); using var peer = new DocumentView();
        view.AttachDocument(open); peer.AttachDocument(open);
        Preview(view, "Paragraph");
        peer.FindNext(sameTarget ? "Preview" : "Second").Should().BeTrue();
        peer.ApplyNamedStyle("Small");
        var accepted = Snapshot(source); var identity = open.GetCommittedState();
        using var reference = Paint.Layout(CanonicalControl(source));
        Raster(view).Should().Be(Raster(reference), "a canonical peer change retires stale hover paint");
        Cancel(view, "Paragraph"); Snapshot(source).Should().Be(accepted);
        open.GetCommittedState().Should().Be(identity);
        PdfLetters(view).Should().Equal(PdfLetters(reference));
    });

    [Theory]
    [InlineData("Table")]
    [InlineData("Chart")]
    [InlineData("SmartArt")]
    [InlineData("Design")]
    public Task PeerObjectAndCatalogCommitsRetireHoverWithoutCancelRestoringTheirOldValues(string family) => Run(() =>
    {
        var source = Document(family); using var open = new OpenDocumentEditingSession(source);
        using var view = new DocumentView(); using var peer = new DocumentView();
        view.AttachDocument(open); peer.AttachDocument(open); Select(view, family); Select(peer, family);
        var before = Snapshot(source); Preview(view, family);
        switch (family)
        {
            case "Table": peer.CommitTableStylePreview(DocumentTableStyle.Catalog[2]); break;
            case "Chart": peer.CommitChartStylePreview(ChartStyle.Catalog[1]); break;
            case "SmartArt": peer.CommitSmartArtStylePreview(SmartArtStyle.Catalog[2]); break;
            case "Design": peer.ApplyParagraphSpacingSet(new DocumentParagraphSpacingSet("Peer", 0, 40, 1.5)); break;
        }
        var accepted = Snapshot(source); accepted.Should().NotBe(before);
        var state = open.GetCommittedState();
        ProjectionSurface(view).Should().BeNull(); Cancel(view, family);
        Snapshot(source).Should().Be(accepted); open.GetCommittedState().Should().Be(state);
        using var canonical = Paint.Layout(CanonicalControl(source));
        Select(canonical, family);
        Raster(view).Should().Be(Raster(canonical));
        PdfLetters(view).Should().Equal(PdfLetters(canonical));
        peer.Undo(); Snapshot(source).Should().Be(before);
        peer.Redo(); Snapshot(source).Should().Be(accepted);
    });

    [Fact]
    public Task PublicSaveDuringVisibleHoverUsesCanonicalNativeGeometryAndFontSize() => Run(() =>
    {
        var source = Document("Paragraph"); using var open = new OpenDocumentEditingSession(source);
        using var view = new DocumentView(); view.AttachDocument(open);
        using var reference = Paint.Layout(CanonicalControl(source));
        var expected = PdfLetters(reference);
        Preview(view, "Paragraph");
        var preview = Paint.Capture(context => { Layout(view); view.Render(context); });
        preview.Runs.Should().Contain(run => Math.Abs(run.EmSizeDip - 28 * Paint.DipPerPoint) < 0.001);
        PdfLetters(view).Should().Equal(expected);
        ((Paragraph)source.Blocks[0]).StyleId.Should().Be("Normal");
    });

    [Fact]
    public Task RepeatedHoverReusesOneDeepSnapshotAndDoesNotAliasTheMutableStyleCatalog() => Run(() =>
    {
        var source = Document("Paragraph"); using var open = new OpenDocumentEditingSession(source);
        using var view = new DocumentView(); view.AttachDocument(open);
        var style = source.Styles["Normal"]; var run = style.Run; var paragraph = style.Paragraph;
        Preview(view, "Design"); var first = ProjectionSurface(view);
        view.PreviewParagraphSpacingSet(new DocumentParagraphSpacingSet("Other", 0, 40, 1.5));
        ProjectionSurface(view).Should().BeSameAs(first);
        source.Styles["Normal"].Should().BeSameAs(style); style.Run.Should().Be(run); style.Paragraph.Should().Be(paragraph);
        view.CancelDesignPreview();
    });

    [Fact]
    public Task NativeInputDropsTheVisualProjectionBeforeEditingCanonicalText() => Run(() =>
    {
        var source = Document("Paragraph"); using var open = new OpenDocumentEditingSession(source);
        using var view = new DocumentView(); view.AttachDocument(open);
        Preview(view, "Paragraph");
        view.RaiseEvent(new TextInputEventArgs { RoutedEvent = InputElement.TextInputEvent, Text = "X" });
        ((Paragraph)source.Blocks[0]).Runs.Select(run => run.Text).Should().Contain(text => text.Contains('X'));
        ((Paragraph)source.Blocks[0]).StyleId.Should().Be("Normal");
        ProjectionSurface(view).Should().BeNull();
        view.Undo(); string.Concat(((Paragraph)source.Blocks[0]).Runs.Select(run => run.Text)).Should().Be("Preview source");
    });

    [Fact]
    public Task EqualDataTargetReplacementCannotCommitTheOldHoverIntoTheNewParagraph() => Run(() =>
    {
        var source = Document("Paragraph"); using var open = new OpenDocumentEditingSession(source);
        using var view = new DocumentView(); view.AttachDocument(open); Preview(view, "Paragraph");
        source.Blocks[0] = new Paragraph("Preview source") { StyleId = "Normal" };
        view.CommitParagraphStylePreview("Large");
        ((Paragraph)source.Blocks[0]).StyleId.Should().Be("Normal"); view.CanUndo.Should().BeFalse();
    });

    [Fact]
    public Task CompetingViewsOwnIndependentVisualPreviewsAndNoSourceLeaseOrHistory() => Run(() =>
    {
        var source = Document("Paragraph"); using var open = new OpenDocumentEditingSession(source);
        using var first = new DocumentView(); using var second = new DocumentView();
        first.AttachDocument(open); second.AttachDocument(open); var before = Snapshot(source);
        first.PreviewParagraphStyle("Large"); second.PreviewParagraphStyle("Small");
        ProjectionSurface(first).Should().NotBeSameAs(ProjectionSurface(second));
        open.AttachedViewCount.Should().Be(2); first.CanUndo.Should().BeFalse();
        Raster(first).Should().NotBe(Raster(second));
        first.CancelParagraphStylePreview(); Snapshot(source).Should().Be(before);
        ProjectionSurface(second).Should().NotBeNull();
    });

    [Fact]
    public Task NoOpHoverAndCancelPublishNoReceiptAndTheSurfaceHasNoInputOrEditorLease() => Run(() =>
    {
        var source = Document("Paragraph"); using var open = new OpenDocumentEditingSession(source);
        using var view = new DocumentView(); view.AttachDocument(open); var before = Snapshot(source);
        var transitions = new List<DocumentCommittedTransition>();
        using var observer = open.ObserveCommittedTransitions(transitions.Add, _ => { });
        view.PreviewParagraphStyle("Normal");
        var surface = ProjectionSurface(view)!;
        surface.Parent.Should().BeNull(); surface.Focusable.Should().BeFalse(); surface.IsHitTestVisible.Should().BeFalse();
        open.AttachedViewCount.Should().Be(1); transitions.Should().BeEmpty();
        view.CancelParagraphStylePreview(); Snapshot(source).Should().Be(before); view.CanUndo.Should().BeFalse();
    });

    [Fact]
    public Task CanonicalPolicyRefreshDropsHoverAndCancelDoesNotRestoreSourcePolicy() => Run(() =>
    {
        var source = Document("Paragraph"); using var open = new OpenDocumentEditingSession(source);
        using var view = new DocumentView(); using var peer = new DocumentView();
        view.AttachDocument(open); peer.AttachDocument(open); Preview(view, "Paragraph");
        peer.SetMarkedAsFinal(true);
        source.MarkedAsFinal.Should().BeTrue(); ProjectionSurface(view).Should().BeNull();
        var accepted = Snapshot(source); var state = open.GetCommittedState();
        view.CancelParagraphStylePreview(); Snapshot(source).Should().Be(accepted); open.GetCommittedState().Should().Be(state);
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task RebindAndDisposeReleaseTheOwnedSnapshotFontScope(bool rebind) => Run(() =>
    {
        var source = Document("Paragraph"); using var open = new OpenDocumentEditingSession(source);
        var view = new DocumentView(); view.AttachDocument(open); var before = Snapshot(source);
        try
        {
            Preview(view, "Paragraph"); Raster(view);
            var surface = ProjectionSurface(view)!;
            var field = typeof(DocumentView).GetField("_embeddedFonts", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
            field.GetValue(surface).Should().NotBeNull("actual preview paint resolved the embedded font scope");
            if (rebind) view.LoadDocument(TextDocument.CreateEmpty()); else view.Dispose();
            ProjectionSurface(view).Should().BeNull(); field.GetValue(surface).Should().BeNull();
            Snapshot(source).Should().Be(before); open.AttachedViewCount.Should().Be(0);
        }
        finally { view.Dispose(); }
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task ChartHoverPreservesAuthoredNullAndImportedNativePolicies(bool imported) => Run(() =>
    {
        var source = Document("Chart");
        if (imported) source = DocxSnapshotCodec.Clone(source);
        var chart = ((Paragraph)source.Blocks[0]).Runs[1].Chart!;
        if (imported) chart.NativeVisualSettings.Should().NotBeNull(); else chart.NativeVisualSettings.Should().BeNull();
        using var open = new OpenDocumentEditingSession(source); using var view = new DocumentView();
        view.AttachDocument(open); Select(view, "Chart"); var before = Snapshot(source);
        using var baseline = Paint.Layout(CanonicalControl(source)); var baselineRaster = Raster(baseline);
        var expected = CanonicalControl(source);
        ((Paragraph)expected.Blocks[0]).Runs[1].Chart!.ColorSchemeId = ChartColorScheme.Catalog[2].Id;
        using var requested = Paint.Layout(expected); var requestedRaster = Raster(requested);
        requestedRaster.Should().NotBe(baselineRaster);

        view.PreviewChartColorScheme(ChartColorScheme.Catalog[2]);

        Raster(view).Should().Be(requestedRaster);
        var projected = ((Paragraph)ProjectionSurface(view)!.Document.Blocks[0]).Runs[1].Chart!;
        projected.Should().NotBeSameAs(chart);
        projected.NativeVisualSettings.Should().Be(chart.NativeVisualSettings);
        projected.NativeTextSizes.Should().Be(chart.NativeTextSizes);
        projected.AuthoredTextSizes.Should().Be(chart.AuthoredTextSizes);
        Snapshot(source).Should().Be(before); view.CancelChartDesignPreview();
    });

    [Fact]
    public Task AnUnrepresentableBlockDeclinesHoverWithoutInstallingOrWritingAProjection() => Run(() =>
    {
        var source = Document("Paragraph"); var opaque = new UnmappedPreviewBlock(); source.Blocks.Add(opaque);
        using var open = new OpenDocumentEditingSession(source); using var view = new DocumentView();
        view.AttachDocument(open); var state = open.GetCommittedState(); var paragraph = (Paragraph)source.Blocks[0];
        view.PreviewParagraphStyle("Large");
        ProjectionSurface(view).Should().BeNull(); source.Blocks.Should().HaveCount(3);
        source.Blocks[2].Should().BeSameAs(opaque); source.Blocks[0].Should().BeSameAs(paragraph);
        paragraph.StyleId.Should().Be("Normal"); open.GetCommittedState().Should().Be(state); view.CanUndo.Should().BeFalse();
    });

    [Fact]
    public Task ConcretePathCountMismatchIsRejectedBeforePolicyCanEnterAnotherParagraph() => Run(() =>
    {
        var source = Document("Paragraph"); var target = CanonicalControl(source);
        ((Paragraph)target.Blocks[0]).Runs.Add(new global::FreeW.Core.Model.Run("Extra"));
        var before = Snapshot(source); using var open = new OpenDocumentEditingSession(source); var state = open.GetCommittedState();
        var mapperType = typeof(DocumentView).GetNestedType("DrawingPreviewPolicyMap", BindingFlags.NonPublic)!;
        var mapper = Activator.CreateInstance(mapperType, nonPublic: true)!;
        Action map = () => mapperType.GetMethod("Blocks")!.Invoke(mapper, new object[] { source.Blocks, target.Blocks });
        map.Should().Throw<TargetInvocationException>().WithInnerException<NotSupportedException>();
        Snapshot(source).Should().Be(before); open.GetCommittedState().Should().Be(state);
    });

    private sealed class UnmappedPreviewBlock : Block { }

    private static TextDocument Document(string family)
    {
        var document = DocumentEmbeddedFontTests.Document(); document.Blocks.Clear();
        document.DefaultRun = RunFormatting.Default with { FontFamily = "Carlito", FontSizePt = 12, ColorHex = "#602B80" };
        document.Styles.Clear();
        foreach (var (id, size) in new[] { ("Normal", 12.0), ("Large", 28.0), ("Small", 8.0) })
            document.Styles[id] = new DocumentStyle { Id = id, Name = id, Type = StyleType.Paragraph,
                Run = RunFormatting.Default with { FontFamily = "Carlito", FontSizePt = size, ColorHex = "#602B80" } };
        var paragraph = new Paragraph("Preview source") { StyleId = "Normal" };
        document.Blocks.Add(paragraph);
        if (family == "Table")
        {
            var table = Table.Create(2, 1); table.AutoFit = AutoFitMode.Fixed;
            table.ColumnWidthsPt.Clear(); table.ColumnWidthsPt.Add(180);
            table.TableStyleId = DocumentTableStyle.Catalog[0].WordStyleId;
            foreach (var row in table.Rows) { row.Cells[0].Paragraphs.Clear(); row.Cells[0].Paragraphs.Add(new Paragraph("Cell")); }
            document.Blocks.Add(table);
        }
        else if (family == "Chart")
        {
            var chart = Chart.Create(ChartKind.Column, new[] { "One", "Two" }, new[] { 1.0, 3.0 });
            chart.StyleId = 1; chart.WidthPt = 240; chart.HeightPt = 150;
            chart.Placement = new FloatingPlacement { Wrapping = ImageWrapping.InFront, VerticalOffsetPt = 30 };
            paragraph.Runs.Add(global::FreeW.Core.Model.Run.FromChart(chart));
        }
        else if (family == "SmartArt")
        {
            var art = SmartArt.Create(SmartArtKind.Process, new[] { "Plan", "Build" });
            art.WidthPt = 240; art.HeightPt = 150;
            art.Placement = new FloatingPlacement { Wrapping = ImageWrapping.InFront, VerticalOffsetPt = 30 };
            paragraph.Runs.Add(global::FreeW.Core.Model.Run.FromSmartArt(art));
        }
        else document.Blocks.Add(new Paragraph("Second paragraph") { StyleId = "Normal" });
        return document;
    }

    private static void Select(DocumentView view, string family)
    {
        Layout(view);
        if (family == "Table") view.PlaceCaretInCell(1, 0, 0, 0, 0);
        if (family is "Chart" or "SmartArt") view.SelectFloating(0, 1);
    }
    private static void Preview(DocumentView view, string family)
    {
        switch (family)
        {
            case "Paragraph": view.PreviewParagraphStyle("Large"); break;
            case "Table": view.PreviewTableStyle(DocumentTableStyle.Catalog[1]); break;
            case "Chart": view.PreviewChartStyle(ChartStyle.Catalog[6]); break;
            case "SmartArt": view.PreviewSmartArtStyle(SmartArtStyle.Catalog[7]); break;
            case "Design": view.PreviewParagraphSpacingSet(new DocumentParagraphSpacingSet("Preview", 0, 30, 2)); break;
        }
    }
    private static void Cancel(DocumentView view, string family)
    {
        switch (family)
        {
            case "Paragraph": view.CancelParagraphStylePreview(); break;
            case "Table": view.CancelTableStylePreview(); break;
            case "Chart": view.CancelChartDesignPreview(); break;
            case "SmartArt": view.CancelSmartArtDesignPreview(); break;
            case "Design": view.CancelDesignPreview(); break;
        }
    }
    private static void Commit(DocumentView view, string family)
    {
        switch (family)
        {
            case "Paragraph": view.CommitParagraphStylePreview("Large"); break;
            case "Table": view.CommitTableStylePreview(DocumentTableStyle.Catalog[1]); break;
            case "Chart": view.CommitChartStylePreview(ChartStyle.Catalog[6]); break;
            case "SmartArt": view.CommitSmartArtStylePreview(SmartArtStyle.Catalog[7]); break;
            case "Design": view.ApplyParagraphSpacingSet(new DocumentParagraphSpacingSet("Preview", 0, 30, 2)); break;
        }
    }
    private static void ApplyExpected(TextDocument source, string family)
    {
        switch (family)
        {
            case "Paragraph": ((Paragraph)source.Blocks[0]).StyleId = "Large"; break;
            case "Table":
                var table = (Table)source.Blocks[1]; table.TableStyleId = DocumentTableStyle.Catalog[1].WordStyleId;
                table.Formatting = table.Formatting with { Borders = DocumentTableStyle.Catalog[1].Borders }; break;
            case "Chart": ((Paragraph)source.Blocks[0]).Runs[1].Chart!.StyleId = 7; break;
            case "SmartArt": ((Paragraph)source.Blocks[0]).Runs[1].SmartArt!.StyleId = "3d1"; break;
            case "Design": DocumentParagraphSpacingSet.Apply(source, new DocumentParagraphSpacingSet("Preview", 0, 30, 2)); break;
        }
    }
    private static string Snapshot(TextDocument source)
    {
        // Inspect semantic/policy values explicitly; serialize OPC payload bytes as bounded hashes,
        // never the XElement.Parent navigation graph. ZIP timestamps are not document data.
        using var buffer = new MemoryStream(); DocxSnapshotCodec.FileAdapter.Save(source, buffer);
        buffer.Position = 0;
        using var zip = new ZipArchive(buffer, ZipArchiveMode.Read);
        var parts = zip.Entries.OrderBy(entry => entry.FullName).Select(entry =>
        {
            using var input = entry.Open(); return new { entry.FullName, Hash = Convert.ToHexString(SHA256.HashData(input)) };
        }).ToArray();
        return JsonSerializer.Serialize(new
        {
            source.DefaultRun, source.DefaultParagraph, source.Theme,
            source.UseWordApplicationDefaultLineSpacing, source.UseWordApplicationDefaultRunFormatting,
            source.MarkedAsFinal, source.Protection, source.TrackRevisions,
            Styles = source.Styles.OrderBy(pair => pair.Key).Select(pair => new
            {
                pair.Key, pair.Value.Id, pair.Value.Name, pair.Value.Type, pair.Value.BasedOnStyleId,
                pair.Value.Run, pair.Value.Paragraph, pair.Value.TableBorders, pair.Value.PreservedTableStyleXml
            }).ToArray(),
            Blocks = source.Blocks.Select(BlockPolicy).ToArray(),
            Parts = parts
        });
    }

    private static object BlockPolicy(Block block) => block switch
    {
        Paragraph paragraph => ParagraphPolicy(paragraph),
        Table table => new
        {
            Kind = "Table", table.TableStyleId, table.Formatting, table.Borders, table.PreferredWidthPt,
            table.PreferredWidthPercent, table.Alignment, table.IndentFromLeftPt, table.DefaultCellMargins,
            table.CellSpacingPt, table.AutoFit, table.RightToLeft, table.FloatingPosition,
            Widths = table.ColumnWidthsPt.ToArray(),
            Rows = table.Rows.Select(row => new
            {
                row.GridBefore, row.GridAfter, row.HeightPt, row.HeightRule, row.IsRepeatingHeader, row.AllowBreakAcrossPages,
                Cells = row.Cells.Select(cell => new
                {
                    cell.GridSpan, cell.VerticalMerge, cell.Margins, cell.Borders, cell.PreferredWidth,
                    cell.ShadingColorHex, cell.VerticalAlignment, cell.TextDirection, cell.WrapText, cell.FitText,
                    Paragraphs = cell.Paragraphs.Select(ParagraphPolicy).ToArray(),
                    Nested = cell.NestedTables.Select(BlockPolicy).ToArray(), Offsets = cell.NestedTableParagraphOffsets.ToArray()
                }).ToArray()
            }).ToArray()
        },
        _ => throw new InvalidOperationException("Unsupported test fixture block")
    };
    private static object ParagraphPolicy(Paragraph paragraph) => new
    {
        Kind = "Paragraph", paragraph.StyleId, paragraph.Formatting, paragraph.MarkFormatting,
        paragraph.MarkRevision, paragraph.MarkRevisionAuthor, paragraph.MarkRevisionDateXml,
        Bookmarks = paragraph.BookmarkNames.ToArray(),
        Runs = paragraph.Runs.Select(run => new
        {
            run.Text, run.StyleId, run.Formatting, run.Revision, run.RevisionAuthor, run.RevisionDateXml,
            run.FieldKind, run.HyperlinkUrl, run.HyperlinkAnchor, run.HyperlinkTooltip,
            Chart = run.Chart is not { } chart ? null : new
            {
                chart.Kind, chart.Title, chart.WidthPt, chart.HeightPt, chart.Placement, chart.RotationAngle,
                chart.StyleId, chart.ColorSchemeId, chart.QuickLayoutId,
                chart.NativeVisualSettings, chart.NativeTextSizes, chart.AuthoredTextSizes,
                Categories = chart.Categories.ToArray(), Series = chart.Series.Select(series => new { series.Name, Values = series.Values.ToArray() }).ToArray()
            },
            SmartArt = run.SmartArt is not { } art ? null : new
            {
                art.Kind, art.WidthPt, art.HeightPt, art.Placement, art.RotationAngle, art.StyleId, art.ColorSchemeId,
                Nodes = art.Nodes.Select(SmartArtNodePolicy).ToArray()
            }
        }).ToArray()
    };
    private static object SmartArtNodePolicy(SmartArtNode node) => new
    { node.Text, Children = node.Children.Select(SmartArtNodePolicy).ToArray() };

    private static TextDocument CanonicalControl(TextDocument source)
    {
        // This reference is deliberately in-memory and independent of the product composer. The
        // known fixtures contain only ordinary literals/cells/Chart/SmartArt; no retained mutable
        // Control/ComplexField/PreservedDrawingPreview or unknown-node clone fallbacks are admitted.
        var paragraphs = TextDocumentStoryTraversal.EnumerateParagraphs(source, TextDocumentStorySubset.All,
            TextDocumentStoryTraversalOptions.IncludeNestedTables).ToArray();
        paragraphs.SelectMany(paragraph => paragraph.Runs).Should().OnlyContain(run =>
            run.Control == null && run.ComplexField == null && run.PreservedDrawingPreview == null);
        source.Footnotes.Should().BeEmpty(); source.Endnotes.Should().BeEmpty(); source.Comments.Should().BeEmpty();
        var control = TextDocument.CreateEmpty(); control.Blocks.Clear(); control.Styles.Clear();
        DocumentModelCloner.CopyShellBase(source, control);
        foreach (var (id, style) in source.Styles)
            control.Styles[id] = new DocumentStyle(style) { Paragraph = style.Paragraph with { TabStops = style.Paragraph.TabStops.ToArray() } };
        control.Blocks.AddRange(DocumentModelCloner.CloneBlocks(source, RevisionClonePolicy.Preserve));
        control.Theme = source.Theme with { NativeResources = source.Theme.NativeResources };
        foreach (var font in source.EmbeddedFonts)
            control.EmbeddedFonts.Add(font with { Regular = font.Regular?.ToArray(), Bold = font.Bold?.ToArray(),
                Italic = font.Italic?.ToArray(), BoldItalic = font.BoldItalic?.ToArray() });
        return control;
    }
    private static string Raster(DocumentView view)
    {
        Layout(view); var drawing = new DrawingGroup();
        using (var context = drawing.Open()) view.Render(context);
        using var bitmap = new RenderTargetBitmap(new PixelSize(816, 1056), new Vector(96, 96));
        using (var context = bitmap.CreateDrawingContext()) drawing.Draw(context);
        using var output = new MemoryStream(); bitmap.Save(output);
        return Convert.ToHexString(SHA256.HashData(output.ToArray()));
    }
    private static void Layout(DocumentView view)
    { view.Measure(new Size(816, 1200)); view.Arrange(new Rect(0, 0, 816, 1200)); }
    private static (string Text, double Size, double X, double Y)[] PdfLetters(DocumentView view)
    {
        using var output = new MemoryStream(); FreeWAvaloniaPdfExport.Save(view, output);
        using var pdf = PdfDocument.Open(output.ToArray());
        return pdf.GetPage(1).Letters.Select(letter => (letter.Value, letter.FontSize,
            letter.StartBaseLine.X, letter.StartBaseLine.Y)).ToArray();
    }
    // Reflection only observes resource lifetime/reuse; all hover, paint, input, edit and export behavior
    // above uses shipping APIs and does not rely on compiled host-support hooks.
    private static DocumentView? ProjectionSurface(DocumentView view)
    {
        var preview = typeof(DocumentView).GetField("_drawingPreview", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(view);
        return preview?.GetType().GetProperty("Surface")!.GetValue(preview) as DocumentView;
    }
    private static Task Run(Action action) => Session.Dispatch(action, CancellationToken.None);
}
