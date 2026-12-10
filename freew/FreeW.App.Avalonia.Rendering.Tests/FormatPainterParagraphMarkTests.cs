using System.Text.Json;
using Avalonia;
using Avalonia.Headless;
using Avalonia.Input;
using FreeW.App.Avalonia.Editing;
using FreeW.App.Presentation.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Rendering.Tests;

public sealed class FormatPainterParagraphMarkTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(EmbeddedFontSkiaApp).Assembly);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task PublicCaptureUsesActualParagraphMarkOwnership(bool includesMark) => Session.Dispatch(() =>
    {
        var document = DocumentEmbeddedFontTests.Document(); document.Blocks.Clear(); document.Properties.Clear();
        var raw = DocumentEmbeddedFontTests.Formatting(); document.DefaultRun = raw;
        var source = new Paragraph { Formatting = Spacing(TextAlignment.Center, 6, 12),
            Runs = { new Run("SOURCE", raw with { Bold = true, Italic = true, FontSizePt = 18, ColorHex = "#336699" }) } };
        var target = new Paragraph { Formatting = Spacing(TextAlignment.Right, 3, 5), Runs = { new Run("TARGET", raw) } };
        document.Blocks.Add(source); document.Blocks.Add(target);
        using var owner = new OpenDocumentEditingSession(document);
        using var view = new DocumentView { ShowRuler = false }; view.AttachDocument(owner); Layout(view);
        var before = Snapshot(document); var sourceBefore = JsonSerializer.Serialize(source); var targetBefore = target.Formatting;
        var initial = owner.GetCommittedState(); var sourceRun = source.Runs[0];
        AssertDocx(false);
        view.FindNext("SOURCE").Should().BeTrue(); view.SelectedText.Should().Be("SOURCE");
        if (includesMark)
        {
            var key = new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Right, KeyModifiers = KeyModifiers.Shift };
            view.RaiseEvent(key); key.Handled.Should().BeTrue(); Layout(view);
            view.SelectedText.Should().Be("SOURCE\n");
        }
        var capture = view.GetSelectionRichSnapshot(); capture.Document.Should().BeSameAs(document);
        var sourceRange = capture.Ranges.Should().ContainSingle(range => ReferenceEquals(range.Paragraph, source)).Which;
        sourceRange.StartOffset.Should().Be(0); sourceRange.EndOffset.Should().Be(6);
        sourceRange.IncludesParagraphMark.Should().Be(includesMark, "a word ending at ContentEnd does not own its paragraph mark");
        view.ArmFormatPainter(); view.IsFormatPainterArmed.Should().BeTrue();
        Snapshot(document).Should().Be(before); owner.GetCommittedState().Should().Be(initial); view.CanUndo.Should().BeFalse();
        view.FindNext("TARGET").Should().BeTrue(); view.SelectedText.Should().Be("TARGET");
        var targetRange = view.GetSelectionRichSnapshot().Ranges.Should().ContainSingle().Which;
        targetRange.Paragraph.Should().BeSameAs(target); targetRange.IncludesParagraphMark.Should().BeFalse();
        var changes = new List<DocumentCommittedTransition>(); var faults = new List<DocumentCommittedObserverFault>();
        using var observer = owner.ObserveCommittedTransitions(changes.Add, faults.Add);
        view.ApplyFormatPainterToSelection().Should().BeTrue(); Layout(view);
        var painted = target.Runs.Should().ContainSingle().Which.Formatting;
        painted.Bold.Should().BeTrue(); painted.Italic.Should().BeTrue(); painted.FontSizePt.Should().Be(18);
        painted.ColorHex.Should().Be("#336699");
        target.Formatting.Alignment.Should().Be(includesMark ? TextAlignment.Center : TextAlignment.Right,
            "character-only capture must preserve target pPr; owned paragraph marks carry paragraph formatting");
        target.Formatting.SpaceBeforePt.Should().Be(includesMark ? 6 : 3);
        target.Formatting.SpaceAfterPt.Should().Be(includesMark ? 12 : 5);
        if (!includesMark) target.Formatting.Should().BeSameAs(targetBefore);
        document.Blocks[0].Should().BeSameAs(source); document.Blocks[1].Should().BeSameAs(target);
        JsonSerializer.Serialize(source).Should().Be(sourceBefore); source.Runs[0].Should().BeSameAs(sourceRun);
        view.SelectedText.Should().Be("TARGET"); view.IsFormatPainterArmed.Should().BeFalse();
        changes.Select(change => change.Kind).Should().Equal(DocumentCommittedTransitionKind.HistoryCommit); faults.Should().BeEmpty();
        var after = Snapshot(document); var accepted = owner.GetCommittedState(); AssertDocx(true);
        view.Undo(); Layout(view); Snapshot(document).Should().Be(before); owner.GetCommittedState().Identity.Should().Be(initial.Identity);
        view.CanUndo.Should().BeFalse(); view.CanRedo.Should().BeTrue(); view.SelectedText.Should().Be("TARGET"); AssertDocx(false);
        view.Redo(); Layout(view); Snapshot(document).Should().Be(after); owner.GetCommittedState().Identity.Should().Be(accepted.Identity);
        view.CanUndo.Should().BeTrue(); view.CanRedo.Should().BeFalse(); AssertDocx(true);
        changes.Select(change => change.Kind).Should().Equal(DocumentCommittedTransitionKind.HistoryCommit,
            DocumentCommittedTransitionKind.Undo, DocumentCommittedTransitionKind.Redo); faults.Should().BeEmpty();

        void AssertDocx(bool applied)
        {
            var read = DocumentEmbeddedFontTests.Reopen(document); var paragraphs = read.Blocks.Cast<Paragraph>().ToArray();
            paragraphs.Select(paragraph => paragraph.PlainText).Should().Equal("SOURCE", "TARGET");
            ParagraphStyleCascade.Resolve(read, paragraphs[0]).Alignment.Should().Be(TextAlignment.Center);
            var expected = applied && includesMark ? source.Formatting : targetBefore;
            var formatting = ParagraphStyleCascade.Resolve(read, paragraphs[1]);
            formatting.Alignment.Should().Be(expected.Alignment); formatting.SpaceBeforePt.Should().Be(expected.SpaceBeforePt);
            formatting.SpaceAfterPt.Should().Be(expected.SpaceAfterPt);
            var run = DocumentRunFormattingResolver.Resolve(read, paragraphs[1], paragraphs[1].Runs[0]);
            run.Bold.Should().Be(applied); run.Italic.Should().Be(applied); run.FontSizePt.Should().Be(applied ? 18 : raw.FontSizePt);
        }
    }, CancellationToken.None);

    private static ParagraphFormatting Spacing(TextAlignment alignment, double before, double after) => ParagraphFormatting.Default with
        { Alignment = alignment, AlignmentIsSet = true, SpaceBeforePt = before, SpaceBeforeIsSet = true, SpaceAfterPt = after, SpaceAfterIsSet = true };
    private static void Layout(DocumentView view) { view.Measure(new Size(900, 1000)); view.Arrange(new Rect(0, 0, 900, 1000)); }
    private static string Snapshot(TextDocument document) => JsonSerializer.Serialize(new
        { blocks = document.Blocks.Cast<object>().ToArray(), styles = document.Styles.ToArray(), document.DefaultRun, document.DefaultParagraph });
}
