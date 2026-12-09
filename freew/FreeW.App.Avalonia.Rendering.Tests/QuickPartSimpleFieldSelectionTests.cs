using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Media;
using FreeW.App.Avalonia.Editing;
using FreeW.Core.IO;
using FreeW.Core.Model;
using DrawingGroup = Avalonia.Media.DrawingGroup;
using Paint = FreeW.App.Avalonia.Rendering.Tests.BodyTableGlyphPdfSaveTests;

namespace FreeW.App.Avalonia.Rendering.Tests;

public sealed class QuickPartSimpleFieldSelectionTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(EmbeddedFontSkiaApp).Assembly);
    private static readonly Color FieldColor = Color.Parse("#602B80");

    [Theory]
    [InlineData(RunFieldKind.PageNumber, false)]
    [InlineData(RunFieldKind.PageNumber, true)]
    [InlineData(RunFieldKind.Date, false)]
    [InlineData(RunFieldKind.Date, true)]
    [InlineData(RunFieldKind.Time, false)]
    [InlineData(RunFieldKind.Time, true)]
    [InlineData(RunFieldKind.FileName, false)]
    [InlineData(RunFieldKind.FileName, true)]
    [InlineData(RunFieldKind.Author, false)]
    [InlineData(RunFieldKind.Author, true)]
    [InlineData(RunFieldKind.NumPages, false)]
    [InlineData(RunFieldKind.NumPages, true)]
    [InlineData(RunFieldKind.Title, false)]
    [InlineData(RunFieldKind.Title, true)]
    [InlineData(RunFieldKind.Subject, false)]
    [InlineData(RunFieldKind.Subject, true)]
    [InlineData(RunFieldKind.Keywords, false)]
    [InlineData(RunFieldKind.Keywords, true)]
    [InlineData(RunFieldKind.DocComments, false)]
    [InlineData(RunFieldKind.DocComments, true)]
    public Task EitherSelectAllPreservesEachSupportedFieldAsANode(RunFieldKind kind, bool textApi) =>
        Session.Dispatch(() =>
        {
            const string cache = "CACHED_SOURCE";
            var source = FieldDocument(kind, cache, locked: true); var paragraph = source.Paragraphs.Single();
            var original = paragraph.Runs.Single(); var formatting = original.Formatting; var style = source.Styles["FieldStyle"];
            var view = Editor(source); var window = Show(view);
            try
            {
                var displayed = Paint.Capture(view.Render, FieldColor).Text;
                displayed.Should().Be(cache); view.Focus().Should().BeTrue();
                if (textApi) view.SelectAllText(); else view.SelectAll();
                view.SelectedText.Should().Be(displayed);
                var captured = view.CaptureQuickPartSelection(); captured.Status.Should().Be(QuickPartRichCaptureStatus.Captured);
                captured.Content.Should().NotBeNull();
                var data = captured.Content!.ExportData(); data.Paragraphs.Should().ContainSingle();
                data.Paragraphs[0].Runs.Should().ContainSingle().Which.SimpleField!.Kind.Should().Be(kind);
                var materialized = captured.Content.Materialize().Document;
                var copied = materialized.Paragraphs.Single().Runs.Single();
                copied.Should().NotBeSameAs(original); copied.FieldKind.Should().Be(kind);
                copied.FieldLocked.Should().BeTrue(); copied.Text.Should().Be(cache); copied.StyleId.Should().Be("FieldStyle");
                var reopened = RoundTrip(materialized).Paragraphs.Single().Runs.Single();
                reopened.FieldKind.Should().Be(kind); reopened.FieldLocked.Should().BeTrue(); reopened.Text.Should().Be(cache);
                reopened.StyleId.Should().Be("FieldStyle");
                paragraph.Runs.Should().ContainSingle().Which.Should().BeSameAs(original);
                original.Formatting.Should().BeSameAs(formatting); source.Styles["FieldStyle"].Should().BeSameAs(style);
                original.Text.Should().Be(cache); view.CanUndo.Should().BeFalse(); view.CanRedo.Should().BeFalse();
            }
            finally { window.Close(); }
        }, CancellationToken.None);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task LiveFieldDisplayLengthDoesNotBecomeItsCacheOrTheNextInsertionOffset(bool emptyCache) =>
        Session.Dispatch(() =>
        {
            var cache = emptyCache ? "" : "A_LONG_CACHED_PAGE_RESULT";
            var source = FieldDocument(RunFieldKind.PageNumber, cache, locked: false);
            var original = source.Paragraphs.Single().Runs.Single(); var view = Editor(source); var window = Show(view);
            try
            {
                var display = Paint.Capture(view.Render, FieldColor).Text;
                display.Should().Be("1"); display.Length.Should().NotBe(cache.Length);
                view.SelectAllText(); view.SelectedText.Should().Be(display);
                var captured = view.CaptureQuickPartSelection(); captured.Status.Should().Be(QuickPartRichCaptureStatus.Captured);
                var content = captured.Content!;
                content.Materialize().Document.Paragraphs.Single().Runs.Single().Text.Should().Be(cache);
                original.Text.Should().Be(cache); original.FieldLocked.Should().BeFalse(); view.CanUndo.Should().BeFalse();
                var target = LiteralDocument("LEFT-RIGHT"); var oldParagraph = target.Paragraphs.Single();
                var editor = Editor(target);
                editor.FindNext("-").Should().BeTrue(); editor.SelectedText.Should().Be("-");
                var invocation = editor.CaptureQuickPartInsertion(); invocation.Should().NotBeNull();
                editor.TryInsertQuickPart(invocation!, content).Should().BeTrue();
                var inserted = target.Paragraphs.Single().Runs.Single(run => run.FieldKind != RunFieldKind.None);
                inserted.Text.Should().Be(cache); inserted.FieldKind.Should().Be(RunFieldKind.PageNumber);
                inserted.Should().NotBeSameAs(original); editor.SelectedText.Should().BeEmpty();
                target.Paragraphs.Single().PlainText.Should().Be("LEFT" + cache + "RIGHT");
                // This new invocation is at the accepted field's actual AFTER boundary. In particular,
                // a zero-length cached result must not place Z before that field or into RIGHT.
                var next = editor.CaptureQuickPartInsertion(); next.Should().NotBeNull();
                editor.TryInsertQuickPart(next!, LiteralContent("Z")).Should().BeTrue();
                var runs = target.Paragraphs.Single().Runs;
                var fieldIndex = runs.FindIndex(run => run.FieldKind != RunFieldKind.None);
                string.Concat(runs.Take(fieldIndex).Select(run => run.Text)).Should().Be("LEFT");
                string.Concat(runs.Skip(fieldIndex + 1).Select(run => run.Text)).Should().Be("ZRIGHT");
                runs[fieldIndex].Text.Should().Be(cache);
                RoundTrip(target).Paragraphs.Single().Runs.Single(run => run.FieldKind != RunFieldKind.None).Text.Should().Be(cache);
                editor.Undo(); target.Paragraphs.Single().PlainText.Should().Be("LEFT" + cache + "RIGHT");
                editor.Undo(); target.Paragraphs.Single().Should().BeSameAs(oldParagraph);
                oldParagraph.PlainText.Should().Be("LEFT-RIGHT"); editor.CanUndo.Should().BeFalse();
                editor.Redo(); editor.Redo(); target.Paragraphs.Single().PlainText.Should().Be("LEFT" + cache + "ZRIGHT");
                content.Materialize().Document.Paragraphs.Single().Runs.Single().Text.Should().Be(cache);
                original.Text.Should().Be(cache); view.CanUndo.Should().BeFalse();
            }
            finally { window.Close(); }
        }, CancellationToken.None);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task CapturedFieldInsertionDoesNotAdoptALaterEqualOwnerOrSelection(bool replaceEqualOwner) =>
        Session.Dispatch(() =>
        {
            var document = FieldDocument(RunFieldKind.Date, "CACHE", locked: true);
            var old = document.Paragraphs.Single(); old.Runs.Insert(0, new Run("LEFT")); old.Runs.Add(new Run("RIGHT"));
            var view = Editor(document); var window = Show(view);
            try
            {
                view.FindNext("RIGHT").Should().BeTrue(); view.SelectedText.Should().Be("RIGHT");
                var invocation = view.CaptureQuickPartInsertion(); invocation.Should().NotBeNull();
                Paragraph current;
                if (replaceEqualOwner)
                {
                    current = DocumentModelCloner.CloneParagraph(old, RevisionClonePolicy.Preserve);
                    current.PlainText.Should().Be(old.PlainText); document.Blocks[0] = current;
                }
                else { current = old; view.FindNext("LEFT").Should().BeTrue(); view.SelectedText.Should().Be("LEFT"); }
                view.TryInsertQuickPart(invocation!, LiteralContent("X")).Should().BeFalse();
                document.Paragraphs.Single().Should().BeSameAs(current); current.PlainText.Should().Be("LEFTCACHERIGHT");
                old.PlainText.Should().Be("LEFTCACHERIGHT"); view.CanUndo.Should().BeFalse(); view.CanRedo.Should().BeFalse();
            }
            finally { window.Close(); }
        }, CancellationToken.None);

    [Fact]
    public Task EmptyDisplayAloneCannotInventASelectedAtomicSide() => Session.Dispatch(() =>
    {
        var source = FieldDocument(RunFieldKind.PageNumber, "", locked: true);
        var paragraph = source.Paragraphs.Single(); var original = paragraph.Runs.Single();
        var view = Editor(source); var window = Show(view);
        try
        {
            window.IsVisible.Should().BeTrue(); TopLevel.GetTopLevel(view).Should().BeSameAs(window);
            view.Bounds.Width.Should().BeGreaterThan(0); view.Bounds.Height.Should().BeGreaterThan(0);
            var drawing = new DrawingGroup();
            using (var context = drawing.Open()) view.Render(context);
            static IEnumerable<Drawing> Nodes(Drawing node)
            {
                yield return node;
                if (node is DrawingGroup group)
                    foreach (var child in group.Children)
                        foreach (var nested in Nodes(child)) yield return nested;
            }
            var nodes = Nodes(drawing).ToArray();
            nodes.OfType<GeometryDrawing>().Should().Contain(node => node.Brush is ISolidColorBrush
                && ((ISolidColorBrush)node.Brush).Color == Colors.White && node.Geometry != null
                && node.Geometry.Bounds.Width > 0 && node.Geometry.Bounds.Height > 0,
                "the attached arranged editor must actually render its page even when the field has no glyphs");
            nodes.OfType<GlyphRunDrawing>().Where(node => node.Foreground is ISolidColorBrush brush && brush.Color == FieldColor)
                .Sum(node => node.GlyphRun?.GlyphInfos.ToArray().Length ?? 0).Should().Be(0);
            view.SelectAll(); view.SelectedText.Should().BeEmpty();
            view.CaptureQuickPartSelection().Status.Should().NotBe(QuickPartRichCaptureStatus.Captured);
            view.CaptureQuickPartInsertion().Should().BeNull();
            view.SelectAllText(); view.CaptureQuickPartSelection().Status.Should().NotBe(QuickPartRichCaptureStatus.Captured);
            view.CaptureQuickPartInsertion().Should().BeNull();
            paragraph.Runs.Should().ContainSingle().Which.Should().BeSameAs(original);
            original.Text.Should().BeEmpty(); original.FieldKind.Should().Be(RunFieldKind.PageNumber); view.CanUndo.Should().BeFalse();
        }
        finally { window.Close(); }
    }, CancellationToken.None);

    [Fact]
    public Task SelectedParagraphMarkOwnsItsEmptyFieldRatherThanGuessingACollapsedAffinity() => Session.Dispatch(() =>
    {
        var source = FieldDocument(RunFieldKind.PageNumber, "", locked: true);
        var first = source.Paragraphs.Single(); var original = first.Runs.Single();
        source.Blocks.Add(new Paragraph("END"));
        var view = Editor(source); var window = Show(view);
        try
        {
            view.SelectAllText(); view.SelectedText.Should().Be("\nEND");
            var captured = view.CaptureQuickPartSelection(); captured.Status.Should().Be(QuickPartRichCaptureStatus.Captured);
            var data = captured.Content!.ExportData(); data.Paragraphs.Should().HaveCount(2);
            data.Paragraphs[0].SelectedMark.Should().NotBeNull();
            data.Paragraphs[1].SelectedMark.Should().BeNull();
            var field = captured.Content.Materialize().Document.Paragraphs.First().Runs.Single();
            field.FieldKind.Should().Be(RunFieldKind.PageNumber); field.Text.Should().BeEmpty(); field.Should().NotBeSameAs(original);
            first.Runs.Should().ContainSingle().Which.Should().BeSameAs(original); view.CanUndo.Should().BeFalse();
        }
        finally { window.Close(); }
    }, CancellationToken.None);

    private static TextDocument FieldDocument(RunFieldKind kind, string cache, bool locked)
    {
        var document = LiteralDocument(""); document.Blocks.Clear();
        document.Styles.Add("FieldStyle", new DocumentStyle { Id = "FieldStyle", Name = "FieldStyle", Type = StyleType.Character,
            Run = new RunFormatting { Bold = true } });
        document.Blocks.Add(new Paragraph { Runs = { new Run(cache, new RunFormatting
            { FontFamily = "Carlito", FontSizePt = 16, ColorHex = "#602B80" })
            { FieldKind = kind, FieldLocked = locked, StyleId = "FieldStyle" } } });
        return document;
    }
    private static TextDocument LiteralDocument(string text)
    { var document = DocumentEmbeddedFontTests.Document(); document.Blocks.Clear(); document.Blocks.Add(new Paragraph(text)); return document; }
    private static QuickPartRichContent LiteralContent(string text)
    {
        var document = LiteralDocument(text); var paragraph = document.Paragraphs.Single();
        var captured = QuickPartRichCapture.Capture(document, [new(paragraph, 0, text.Length, false)]);
        captured.Status.Should().Be(QuickPartRichCaptureStatus.Captured); return captured.Content!;
    }
    private static DocumentView Editor(TextDocument document)
    { var view = new DocumentView(); view.LoadDocument(document); view.Measure(new Size(900, 750)); view.Arrange(new Rect(0, 0, 900, 750)); return view; }
    private static Window Show(DocumentView view)
    { var window = new Window { Width = 900, Height = 750, Content = view }; window.Show(); window.UpdateLayout(); return window; }
    private static TextDocument RoundTrip(TextDocument document)
    { using var stream = new MemoryStream(); DocxWriter.Write(document, stream); stream.Position = 0; return DocxReader.Read(stream); }
}
