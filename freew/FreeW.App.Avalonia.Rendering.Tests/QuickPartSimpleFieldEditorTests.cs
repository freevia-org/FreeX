using System.IO.Compression;
using System.Xml.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Media;
using FreeW.App.Avalonia.Editing;
using FreeW.Core.IO;
using FreeW.Core.Model;
using Paint = FreeW.App.Avalonia.Rendering.Tests.BodyTableGlyphPdfSaveTests;

namespace FreeW.App.Avalonia.Rendering.Tests;

public sealed class QuickPartSimpleFieldEditorTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(EmbeddedFontSkiaApp).Assembly);
    private static readonly Color FieldColor = Color.Parse("#602B80");
    private static readonly XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";

    [Theory]
    [InlineData(RunFieldKind.Date, false)]
    [InlineData(RunFieldKind.Date, true)]
    [InlineData(RunFieldKind.Time, false)]
    [InlineData(RunFieldKind.Time, true)]
    [InlineData(RunFieldKind.PageNumber, false)]
    [InlineData(RunFieldKind.PageNumber, true)]
    public Task EitherSelectAllCapturesARealFieldAndInsertsAnIndependentAtomicNode(RunFieldKind kind, bool textApi) =>
        Session.Dispatch(() =>
        {
            const string cache = "CACHED_SOURCE";
            var authored = DocumentEmbeddedFontTests.Document(); authored.Blocks.Clear();
            authored.Styles["FieldStyle"] = new DocumentStyle
                { Id = "FieldStyle", Name = "FieldStyle", Type = StyleType.Character, Run = new RunFormatting { Bold = true } };
            authored.Blocks.Add(new Paragraph { Runs = { new Run(cache, new RunFormatting
                { FontFamily = "Carlito", FontSizePt = 16, ColorHex = "#602B80" })
                { StyleId = "FieldStyle", FieldKind = kind, FieldLocked = true } } });
            using var input = new MemoryStream(); DocxWriter.Write(authored, input);
            Wire(input, kind, cache); input.Position = 0;
            var source = DocxReader.Read(input); var paragraph = source.Paragraphs.Single();
            var original = paragraph.Runs.Should().ContainSingle().Which;
            original.Text.Should().Be(cache); original.StyleId.Should().Be("FieldStyle");
            original.FieldKind.Should().Be(kind); original.FieldLocked.Should().BeTrue();
            var view = new DocumentView(); view.LoadDocument(source);
            var window = new Window { Width = 900, Height = 750, Content = view };
            window.Show(); window.UpdateLayout(); view.Measure(new Size(900, 750)); view.Arrange(new Rect(0, 0, 900, 750));
            try
            {
                var displayed = Paint.Capture(view.Render, FieldColor).Text;
                displayed.Should().NotBeNullOrEmpty("the source fixture must paint an actual field before any selection assertion");
                view.Focus().Should().BeTrue(); view.CanUndo.Should().BeFalse();
                if (textApi) view.SelectAllText(); else view.SelectAll();
                view.SelectedText.Should().Be(displayed, "both public Select All paths must cover the resolved atomic field");
                paragraph.Runs.Should().ContainSingle().Which.Should().BeSameAs(original);
                paragraph.PlainText.Should().Be(cache); view.CanUndo.Should().BeFalse();

                var captured = view.CaptureQuickPartSelection();
                captured.Status.Should().Be(QuickPartRichCaptureStatus.Captured);
                captured.Content.Should().NotBeNull();
                var saved = captured.Content!.Materialize().Document.Paragraphs.Single().Runs.Should().ContainSingle().Which;
                Field(saved, kind, cache); saved.Should().NotBeSameAs(original);
                original.Text = "SOURCE_CHANGED_AFTER_CAPTURE";

                var target = DocumentEmbeddedFontTests.Document(); target.Blocks.Clear(); target.Blocks.Add(new Paragraph("LEFT-RIGHT"));
                var editor = new DocumentView(); editor.LoadDocument(target); editor.Measure(new Size(900, 750));
                editor.FindNext("-").Should().BeTrue(); editor.SelectedText.Should().Be("-");
                var invocation = editor.CaptureQuickPartInsertion(); invocation.Should().NotBeNull();
                editor.TryInsertQuickPart(invocation!, captured.Content).Should().BeTrue();
                target.Paragraphs.Single().PlainText.Should().Be("LEFT" + cache + "RIGHT");
                var inserted = target.Paragraphs.Single().Runs.Single(run => run.FieldKind != RunFieldKind.None);
                Field(inserted, kind, cache); inserted.Should().NotBeSameAs(original).And.NotBeSameAs(saved);
                using var output = new MemoryStream(); DocxWriter.Write(target, output); Wire(output, kind, cache); output.Position = 0;
                Field(DocxReader.Read(output).Paragraphs.Single().Runs.Single(run => run.FieldKind != RunFieldKind.None), kind, cache);
                editor.Undo(); target.Paragraphs.Single().PlainText.Should().Be("LEFT-RIGHT");
                editor.CanUndo.Should().BeFalse("the imported field, source style and text replacement share one history edit");
                editor.Redo(); Field(target.Paragraphs.Single().Runs.Single(run => run.FieldKind != RunFieldKind.None), kind, cache);
                captured.Content.Materialize().Document.Paragraphs.Single().Runs.Single().Text.Should().Be(cache);
                original.Text.Should().Be("SOURCE_CHANGED_AFTER_CAPTURE"); original.FieldKind.Should().Be(kind);
                view.CanUndo.Should().BeFalse();
            }
            finally { window.Close(); }
        }, CancellationToken.None);

    private static void Field(Run run, RunFieldKind kind, string cache)
    {
        run.FieldKind.Should().Be(kind); run.Text.Should().Be(cache); run.FieldLocked.Should().BeTrue();
        run.FieldCodeVisible.Should().BeFalse(); run.StyleId.Should().Be("FieldStyle");
        run.Formatting.ColorHex.Should().Be("#602B80");
    }

    private static void Wire(MemoryStream bytes, RunFieldKind kind, string cache)
    {
        bytes.Position = 0; using var zip = new ZipArchive(bytes, ZipArchiveMode.Read, leaveOpen: true);
        using var stream = zip.GetEntry("word/document.xml")!.Open(); var xml = XDocument.Load(stream);
        var field = xml.Descendants(W + "fldSimple").Should().ContainSingle().Which;
        ((string?)field.Attribute(W + "instr"))!.Trim().Should().Be(kind switch
            { RunFieldKind.Date => "DATE", RunFieldKind.Time => "TIME", _ => "PAGE" });
        ((string?)field.Attribute(W + "fldLock")).Should().Be("1");
        field.Descendants(W + "t").Should().ContainSingle().Which.Value.Should().Be(cache);
        ((string?)field.Descendants(W + "rStyle").Single().Attribute(W + "val")).Should().Be("FieldStyle");
    }
}
