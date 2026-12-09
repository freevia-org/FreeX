using System.IO.Compression;
using System.Text.Json;
using System.Xml.Linq;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using FreeW.App.Avalonia.Editing;
using FreeW.App.Presentation.DocumentView;
using FreeW.App.Presentation.Editing;
using FreeW.Core.IO;
using FreeW.Core.Model;
using ModelRun = FreeW.Core.Model.Run;

namespace FreeW.App.Avalonia.Rendering.Tests;

public sealed class HeaderFooterShapePendingFontBoundaryTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(EmbeddedFontSkiaApp).Assembly);
    private static readonly XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";

    [Fact]
    public Task ASecondLiteralInputContinuesTheAcceptedFontAfterPendingIntentIsConsumed() => InView(false, f =>
    {
        var before = Snapshot(f.Document); var initial = f.Owner.GetCommittedState();
        var transitions = new List<DocumentCommittedTransition>(); using var observer = f.Owner.ObserveCommittedTransitions(transitions.Add, _ => { });
        f.View.SetSelectionFontSize(18); Snapshot(f.Document).Should().Be(before); f.Owner.GetCommittedState().Should().Be(initial);
        f.Input("Z"); f.Paragraph.PlainText.Should().Be("LEFTTAZILRIGHT"); f.AssertTyped(6, 18, "#602B80"); f.AssertCaret(7);
        var first = Snapshot(f.Document); var firstState = f.Owner.GetCommittedState();
        f.Input("Q"); f.Paragraph.PlainText.Should().Be("LEFTTAZQILRIGHT"); f.AssertTyped(6, 18, "#602B80"); f.AssertTyped(7, 18, "#602B80"); f.AssertCaret(8);
        transitions.Select(change => change.Kind).Should().Equal(DocumentCommittedTransitionKind.HistoryCommit, DocumentCommittedTransitionKind.HistoryCommit);
        var after = Snapshot(f.Document); var accepted = f.Owner.GetCommittedState(); f.AssertOwners();
        f.View.Undo(); f.Layout(); Snapshot(f.Document).Should().Be(first); f.Owner.GetCommittedState().Identity.Should().Be(firstState.Identity); f.AssertCaret(7);
        f.View.Undo(); f.Layout(); Snapshot(f.Document).Should().Be(before); f.Owner.GetCommittedState().Identity.Should().Be(initial.Identity); f.AssertCaret(6);
        f.View.Redo(); f.Layout(); f.View.Redo(); f.Layout(); Snapshot(f.Document).Should().Be(after); f.Owner.GetCommittedState().Identity.Should().Be(accepted.Identity); f.AssertCaret(8); f.AssertOwners();
    });

    [Fact]
    public Task MovingTheCaretInsideTheSameShapeRetiresTheOldFontIntent() => InView(false, f =>
    {
        var before = Snapshot(f.Document); var initial = f.Owner.GetCommittedState();
        f.View.SetSelectionFontSize(18); f.View.PlaceCaretInHeaderFooterShape(f.Source, 0, 0, 5).Should().BeTrue(); f.Layout(); f.AssertCaret(5);
        Snapshot(f.Document).Should().Be(before); f.Owner.GetCommittedState().Should().Be(initial); f.View.CanUndo.Should().BeFalse();
        f.Input("Z"); f.Paragraph.PlainText.Should().Be("LEFTTZAILRIGHT"); f.AssertTyped(5, null, "#602B80"); f.AssertCaret(6); f.AssertOwners();
        var after = Snapshot(f.Document); var accepted = f.Owner.GetCommittedState();
        f.View.Undo(); f.Layout(); Snapshot(f.Document).Should().Be(before); f.Owner.GetCommittedState().Identity.Should().Be(initial.Identity); f.AssertCaret(5);
        f.View.Redo(); f.Layout(); Snapshot(f.Document).Should().Be(after); f.Owner.GetCommittedState().Identity.Should().Be(accepted.Identity); f.AssertTyped(5, null, "#602B80");
    });

    [Fact]
    public Task RebindingTheSameViewToAnEqualDocumentCannotCarryTheOldFontIntent() => InView(false, f =>
    {
        var old = Snapshot(f.Document); var oldState = f.Owner.GetCommittedState(); f.View.SetFontColor("#264A72");
        Snapshot(f.Document).Should().Be(old); f.Owner.GetCommittedState().Should().Be(oldState);
        using var replacement = new OpenDocumentEditingSession(Create(false));
        var nextDocument = replacement.Document; var nextParagraph = Target(nextDocument); var before = Snapshot(nextDocument); var initial = replacement.GetCommittedState();
        try
        {
            f.View.AttachDocument(replacement); f.Layout(); f.View.Focus().Should().BeTrue(); f.View.Document.Should().BeSameAs(nextDocument);
            f.View.PlaceCaretInHeaderFooterShape(f.Source, 0, 0, 6).Should().BeFalse("the old source belongs to a different document");
            var shape = nextDocument.Header!.Paragraphs.Single().Runs[1].Shape!;
            var source = f.View.HeaderFooterShapeRenderInstances.Single(item => ReferenceEquals(item.SourceTarget.Shape, shape)).SourceTarget;
            f.View.PlaceCaretInHeaderFooterShape(source, 0, 0, 6).Should().BeTrue(); f.Input("Z");
            nextParagraph.PlainText.Should().Be("LEFTTAZILRIGHT"); var run = RunAt(nextParagraph, 6);
            run.StyleId.Should().Be("TypingStyle"); run.Formatting.ColorHex.Should().Be("#602B80"); run.Formatting.FontSizePt.Should().BeNull();
            DocumentRunFormattingResolver.Resolve(nextDocument, nextParagraph, run).Italic.Should().BeTrue();
            Snapshot(f.Document).Should().Be(old); f.Owner.GetCommittedState().Should().Be(oldState);
            var after = Snapshot(nextDocument); var accepted = replacement.GetCommittedState();
            f.View.Undo(); f.Layout(); Snapshot(nextDocument).Should().Be(before); replacement.GetCommittedState().Identity.Should().Be(initial.Identity);
            f.View.Redo(); f.Layout(); Snapshot(nextDocument).Should().Be(after); replacement.GetCommittedState().Identity.Should().Be(accepted.Identity);
            Snapshot(f.Document).Should().Be(old); f.Owner.GetCommittedState().Should().Be(oldState);
        }
        finally { f.View.AttachDocument(f.Owner); f.Layout(); }
    });

    [Fact]
    public Task CollapsedInheritedBoldTurnsOffForTypedTextWithoutRemovingTheStyle() => InView(true, f =>
    {
        var before = Snapshot(f.Document); var originalRuns = f.Paragraph.Runs.ToArray(); var initial = f.Owner.GetCommittedState();
        DocumentRunFormattingResolver.Resolve(f.Document, f.Paragraph, originalRuns[1]).Bold.Should().BeTrue(); originalRuns[1].Formatting.Bold.Should().BeFalse();
        f.View.ToggleBold(); Snapshot(f.Document).Should().Be(before); f.Owner.GetCommittedState().Should().Be(initial); f.View.CanUndo.Should().BeFalse();
        f.Input("Z"); f.Paragraph.PlainText.Should().Be("LEFTTAZILRIGHT"); var typed = RunAt(f.Paragraph, 6);
        typed.StyleId.Should().Be("TypingStyle"); typed.Formatting.Bold.Should().BeFalse();
        (typed.Formatting.ExplicitlyOff & RunToggleOverrides.Bold).Should().Be(RunToggleOverrides.Bold);
        var effective = DocumentRunFormattingResolver.Resolve(f.Document, f.Paragraph, typed); effective.Bold.Should().BeFalse(); effective.Italic.Should().BeTrue();
        f.Document.Styles["TypingStyle"].Run.Bold.Should().BeTrue(); typed.FormatRevision.Should().BeNull(); f.AssertOwners();
        using (var bytes = new MemoryStream())
        {
            DocxWriter.Write(f.Document, bytes); bytes.Position = 0;
            using (var zip = new ZipArchive(bytes, ZipArchiveMode.Read, true))
            {
                using var part = zip.Entries.Single(entry => entry.FullName.StartsWith("word/header", StringComparison.Ordinal) && entry.FullName.EndsWith(".xml", StringComparison.Ordinal)).Open();
                var xml = XDocument.Load(part); var properties = xml.Descendants(W + "r").Single(run => run.Element(W + "t")?.Value == "Z").Element(W + "rPr")!;
                properties.Element(W + "rStyle")!.Attribute(W + "val")!.Value.Should().Be("TypingStyle");
                properties.Element(W + "b")!.Attribute(W + "val")!.Value.Should().BeOneOf("0", "false", "off");
            }
            bytes.Position = 0; var fresh = DocxReader.Read(bytes); var paragraph = Target(fresh); var run = RunAt(paragraph, 6);
            run.StyleId.Should().Be("TypingStyle"); DocumentRunFormattingResolver.Resolve(fresh, paragraph, run).Bold.Should().BeFalse();
        }
        var after = Snapshot(f.Document); var accepted = f.Owner.GetCommittedState();
        f.View.Undo(); f.Layout(); Snapshot(f.Document).Should().Be(before); f.Owner.GetCommittedState().Identity.Should().Be(initial.Identity);
        for (var index = 0; index < originalRuns.Length; index++) f.Paragraph.Runs[index].Should().BeSameAs(originalRuns[index]);
        f.View.Redo(); f.Layout(); Snapshot(f.Document).Should().Be(after); f.Owner.GetCommittedState().Identity.Should().Be(accepted.Identity); RunAt(f.Paragraph, 6).Should().BeSameAs(typed);
    });

    private static Task InView(bool inheritedBold, Action<Fixture> test) => Session.Dispatch<bool>(() =>
    { using var f = new Fixture(inheritedBold); test(f); return true; }, CancellationToken.None);
    private static Paragraph Target(TextDocument document) => document.Header!.Paragraphs.Single().Runs[1].Shape!.TextParagraphs.Single();
    private static ModelRun RunAt(Paragraph paragraph, int offset)
    {
        var position = 0;
        foreach (var run in paragraph.Runs) { var end = position + run.Text.Length; if (offset >= position && offset < end) return run; position = end; }
        throw new InvalidOperationException("The source character has no literal run.");
    }
    private static string Snapshot(TextDocument document) => JsonSerializer.Serialize(new
    { body = document.Blocks.Cast<object>().ToArray(), document.FinalSectionHeadersFooters.Header, styles = document.Styles.ToArray(), document.DefaultRun, document.DefaultParagraph });
    private sealed class Fixture : IDisposable
    {
        internal readonly TextDocument Document; internal readonly OpenDocumentEditingSession Owner; internal readonly DocumentView View;
        internal readonly Paragraph Paragraph, Body; internal readonly Shape Shape; internal readonly ShapeTextSourceTarget Source;
        private readonly Window _window; private readonly string _body, _catalog; private readonly KeyValuePair<string, DocumentStyle>[] _styles;
        internal Fixture(bool bold)
        {
            Document = Create(bold); Paragraph = Target(Document); Body = (Paragraph)Document.Blocks[0]; Shape = Document.Header!.Paragraphs.Single().Runs[1].Shape!;
            _body = JsonSerializer.Serialize(Body); _styles = Document.Styles.ToArray(); _catalog = JsonSerializer.Serialize(_styles);
            Owner = new OpenDocumentEditingSession(Document); View = new DocumentView(); View.AttachDocument(Owner); _window = new Window { Content = View, Width = 900, Height = 800 };
            try
            {
                _window.Show(); Layout(); View.Focus().Should().BeTrue(); View.FindNext("BODY_TRAP").Should().BeTrue();
                Source = View.HeaderFooterShapeRenderInstances.Single(item => ReferenceEquals(item.SourceTarget.Shape, Shape)).SourceTarget;
                View.PlaceCaretInHeaderFooterShape(Source, 0, 0, 6).Should().BeTrue(); AssertCaret(6); View.CanOpenFontDialogForCurrentTextTarget().Should().BeTrue();
                View.CanUndo.Should().BeFalse(); View.CanRedo.Should().BeFalse();
            }
            catch { try { _window.Close(); View.Dispose(); } finally { Owner.Dispose(); } throw; }
        }
        internal void Layout() { Dispatcher.UIThread.RunJobs(); _window.UpdateLayout(); Dispatcher.UIThread.RunJobs(); _window.UpdateLayout(); }
        internal void Input(string value)
        {
            View.Focus().Should().BeTrue(); var input = new TextInputEventArgs { RoutedEvent = InputElement.TextInputEvent, Text = value };
            View.RaiseEvent(input); input.Handled.Should().BeTrue(); Layout();
        }
        internal void AssertCaret(int offset)
        {
            View.HeaderFooterShapeCaretInfo.Should().NotBeNull(); var caret = View.HeaderFooterShapeCaretInfo!.Value;
            caret.SourceTarget.Shape.Should().BeSameAs(Shape); caret.SourceTarget.IsCurrent.Should().BeTrue(); caret.ParagraphOffset.Should().Be(offset);
            View.SelectedText.Should().BeEmpty(); View.ShapeTextCaretInfo.Should().BeNull(); View.CellCaretInfo.Should().BeNull();
        }
        internal void AssertTyped(int offset, double? rawSize, string color)
        {
            var run = RunAt(Paragraph, offset); run.StyleId.Should().Be("TypingStyle"); run.Formatting.FontSizePt.Should().Be(rawSize); run.Formatting.ColorHex.Should().Be(color);
            var effective = DocumentRunFormattingResolver.Resolve(Document, Paragraph, run); effective.FontSizePt.Should().Be(rawSize ?? 12); effective.Italic.Should().BeTrue();
        }
        internal void AssertOwners()
        {
            Document.Blocks.Should().ContainSingle().Which.Should().BeSameAs(Body); Target(Document).Should().BeSameAs(Paragraph);
            JsonSerializer.Serialize(Body).Should().Be(_body); JsonSerializer.Serialize(Document.Styles.ToArray()).Should().Be(_catalog);
            foreach (var style in _styles) Document.Styles[style.Key].Should().BeSameAs(style.Value);
        }
        public void Dispose() { try { _window.Close(); View.Dispose(); } finally { Owner.Dispose(); } }
    }
    private static TextDocument Create(bool bold)
    {
        var document = DocumentEmbeddedFontTests.Document(); document.Blocks.Clear(); document.Properties.Clear(); document.Styles.Clear();
        var basis = DocumentEmbeddedFontTests.Formatting() with { LanguageTag = "en-US" }; document.DefaultRun = basis; document.DefaultParagraph = ParagraphFormatting.Default;
        document.Styles["Normal"] = new DocumentStyle { Id = "Normal", Name = "Normal", Type = StyleType.Paragraph, IsDefault = true, Run = basis };
        document.Styles["TypingStyle"] = new DocumentStyle { Id = "TypingStyle", Name = "Typing Style", Type = StyleType.Character, Run = new RunFormatting { Bold = bold, Italic = true } };
        document.Blocks.Add(new Paragraph { StyleId = "Normal", Runs = { new ModelRun("BODY_TRAP", basis) } });
        var paragraph = new Paragraph { StyleId = "Normal", MarkFormatting = basis, Runs = { new ModelRun("LEFT", basis),
            new ModelRun("TAIL", RunFormatting.Default with { ColorHex = "#602B80" }) { StyleId = "TypingStyle" }, new ModelRun("RIGHT", basis) } };
        var shape = new Shape(ShapeKind.TextBox, 220, 42, "#FFFFFF"); shape.TextParagraphs.Add(paragraph);
        document.Header = new HeaderFooter { Paragraphs = { new Paragraph { StyleId = "Normal", Runs = { new ModelRun("ANCHOR", basis), ModelRun.FromShape(shape) } } } };
        return document;
    }
}
