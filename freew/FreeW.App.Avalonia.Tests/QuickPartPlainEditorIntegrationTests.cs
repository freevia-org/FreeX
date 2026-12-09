using Avalonia;
using Avalonia.Headless;
using FluentAssertions;
using FreeW.App.Avalonia.Editing;
using FreeW.Core.IO;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

// Public headless editor/history controls. These do not simulate Cocoa, Word or clipboard IO.
public sealed class QuickPartPlainEditorIntegrationTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(FreeWHeadlessApp).Assembly);

    [Theory]
    [InlineData("ONE\nTWO", "LEFTONE|TWORIGHT")]
    [InlineData("\nONE\n\n", "LEFT|ONE||RIGHT")]
    [InlineData("ONE\r\nTWO\rTHREE", "LEFTONE|TWO|THREERIGHT")]
    public Task VariablePlainLinesReplaceTheCapturedSelectionAndJoinItsOriginalTail(string text, string expected) => Run(() =>
    {
        var document = Document("LEFTdropRIGHT"); var original = (Paragraph)document.Blocks[0];
        original.Formatting = new ParagraphFormatting { SpaceAfterPt = 7, SpaceAfterIsSet = true };
        using var editor = Editor(document); editor.SetSelectionRangePublic(0, 4, 0, 8);
        var invocation = editor.CaptureQuickPartInsertion(); invocation.Should().NotBeNull();
        editor.SelectedText.Should().Be("drop"); editor.CanUndo.Should().BeFalse();
        editor.TryInsertQuickPartPlain(invocation!, text).Should().BeTrue();
        Text(document).Should().Equal(expected.Split('|')); editor.SelectedText.Should().BeEmpty();
        document.Paragraphs.Last().Formatting.Should().Be(original.Formatting);
        using var bytes = new MemoryStream(); DocxWriter.Write(document, bytes); bytes.Position = 0;
        Text(DocxReader.Read(bytes)).Should().Equal(expected.Split('|'));
        editor.Undo(); document.Blocks.Should().ContainSingle().Which.Should().BeSameAs(original);
        Text(document).Should().Equal("LEFTdropRIGHT"); editor.SelectedText.Should().Be("drop"); editor.CanUndo.Should().BeFalse();
        editor.Redo(); Text(document).Should().Equal(expected.Split('|')); editor.SelectedText.Should().BeEmpty();
    });

    [Fact]
    public Task CrossParagraphReplacementKeepsTheOriginalDestinationTailParagraphProperties() => Run(() =>
    {
        var document = Document("LEFTdrop", "dropRIGHT"); var first = (Paragraph)document.Blocks[0]; var last = (Paragraph)document.Blocks[1];
        first.Formatting = new ParagraphFormatting { SpaceAfterPt = 7 }; last.Formatting = new ParagraphFormatting { SpaceAfterPt = 19 };
        using var editor = Editor(document); editor.SetSelectionRangePublic(0, 4, 1, 4);
        var invocation = editor.CaptureQuickPartInsertion(); invocation.Should().NotBeNull();
        editor.TryInsertQuickPartPlain(invocation!, "A\nB").Should().BeTrue(); Text(document).Should().Equal("LEFTA", "BRIGHT");
        document.Paragraphs.First().Formatting.SpaceAfterPt.Should().Be(7);
        document.Paragraphs.Last().Formatting.SpaceAfterPt.Should().Be(19);
        editor.Undo(); document.Blocks[0].Should().BeSameAs(first); document.Blocks[1].Should().BeSameAs(last);
        editor.CanUndo.Should().BeFalse(); editor.Redo(); Text(document).Should().Equal("LEFTA", "BRIGHT");
    });

    [Theory]
    [InlineData("ordinary", "CaseUnderline", false, true)]
    [InlineData("manual", "CaseUnderline", true, true)]
    [InlineData("clear", null, true, false)]
    public Task FrozenOrdinaryManualAndExplicitResetSeedsKeepTheirDistinctStylePolicies(
        string policy, string? expectedStyle, bool italic, bool underline) => Run(() =>
    {
        var document = Styled(); var original = (Paragraph)document.Blocks[0];
        using var editor = Editor(document); editor.SetSelectionRangePublic(0, 6, 0, 6);
        if (policy == "clear") editor.ClearFormatting();
        if (policy != "ordinary") editor.ToggleItalic();
        original.PlainText.Should().Be("DROPTAIL"); editor.CanUndo.Should().BeFalse();
        var invocation = editor.CaptureQuickPartInsertion(); invocation.Should().NotBeNull();
        editor.TryInsertQuickPartPlain(invocation!, "X").Should().BeTrue();
        var paragraph = document.Paragraphs.Single(); paragraph.PlainText.Should().Be("DROPTAXIL");
        var inserted = paragraph.Runs.Single(run => run.Text == "X"); inserted.StyleId.Should().Be(expectedStyle);
        var effective = RunStyleCascade.Resolve(document, paragraph, inserted);
        effective.Italic.Should().Be(italic); effective.Underline.Should().Be(underline);
        document.Styles["CaseUnderline"].Run.Underline.Should().BeTrue();
        editor.Undo(); document.Blocks[0].Should().BeSameAs(original); original.PlainText.Should().Be("DROPTAIL");
        editor.CanUndo.Should().BeFalse(); editor.Redo(); document.Paragraphs.Single().PlainText.Should().Be("DROPTAXIL");
    });

    [Fact]
    public Task PendingStrongAndManualItalicAreFrozenWithoutSeedingUntilOneAcceptedGesture() => Run(() =>
    {
        var document = Document("BASE"); using var editor = Editor(document); editor.SetSelectionRangePublic(0, 4, 0, 4);
        document.Styles.Should().NotContainKey("Strong"); editor.ApplyNamedStyle("Strong").Should().NotBeNull(); editor.ToggleItalic();
        var invocation = editor.CaptureQuickPartInsertion(); invocation.Should().NotBeNull();
        document.Styles.Should().NotContainKey("Strong"); editor.CanUndo.Should().BeFalse();
        editor.TryInsertQuickPartPlain(invocation!, "FIRST\nSECOND").Should().BeTrue(); Text(document).Should().Equal("BASEFIRST", "SECOND");
        foreach (var paragraph in document.Paragraphs)
        foreach (var run in paragraph.Runs.Where(run => run.Text is "FIRST" or "SECOND"))
        {
            run.StyleId.Should().Be("Strong"); var effective = RunStyleCascade.Resolve(document, paragraph, run);
            effective.Bold.Should().BeTrue(); effective.Italic.Should().BeTrue();
        }
        document.Styles.Should().ContainKey("Strong"); editor.Undo(); Text(document).Should().Equal("BASE");
        document.Styles.Should().NotContainKey("Strong"); editor.CanUndo.Should().BeFalse();
        editor.Redo(); Text(document).Should().Equal("BASEFIRST", "SECOND"); document.Styles.Should().ContainKey("Strong");
    });

    [Fact]
    public Task ChangedPendingIntentRefusesPlainButDoesNotRevokeTheIndependentRichRoute() => Run(() =>
    {
        var document = Document("BASE"); using var editor = Editor(document); editor.SetSelectionRangePublic(0, 2, 0, 2);
        var invocation = editor.CaptureQuickPartInsertion(); invocation.Should().NotBeNull(); editor.ToggleItalic();
        editor.TryInsertQuickPartPlain(invocation!, "PLAIN").Should().BeFalse(); Text(document).Should().Equal("BASE"); editor.CanUndo.Should().BeFalse();
        var source = Document("RICH"); var content = QuickPartRichCapture.Capture(source,
            [new((Paragraph)source.Blocks[0], 0, 4, false)]).Content!;
        editor.TryInsertQuickPart(invocation!, content).Should().BeTrue(); Text(document).Should().Equal("BARICHSE");
        editor.Undo(); Text(document).Should().Equal("BASE"); editor.CanUndo.Should().BeFalse();
    });

    [Fact]
    public Task EmptyTextDoesNotConsumePendingIntentOrTheExistingRedo() => Run(() =>
    {
        var document = Document("BASE"); using var editor = Editor(document); editor.SetSelectionRangePublic(0, 4, 0, 4);
        editor.InsertText("prior"); editor.Undo(); editor.CanRedo.Should().BeTrue(); editor.ToggleItalic();
        var invocation = editor.CaptureQuickPartInsertion(); invocation.Should().NotBeNull();
        editor.TryInsertQuickPartPlain(invocation!, string.Empty).Should().BeFalse();
        editor.GetSelectionFormatting().Run.Italic.Should().BeTrue(); editor.CanRedo.Should().BeTrue(); editor.CanUndo.Should().BeFalse();
        editor.TryInsertQuickPartPlain(invocation!, "X").Should().BeTrue(); Text(document).Should().Equal("BASEX");
        RunStyleCascade.Resolve(document, document.Paragraphs.Single(), document.Paragraphs.Single().Runs.Single(run => run.Text == "X"))
            .Italic.Should().BeTrue(); editor.Undo(); Text(document).Should().Equal("BASE"); editor.CanUndo.Should().BeFalse();
    });

    [Fact]
    public Task PlainInvocationCannotFollowALaterSelectionOrDocument() => Run(() =>
    {
        foreach (var rebind in new[] { false, true })
        {
            var document = Document("ORIGINAL"); using var editor = Editor(document); editor.SetSelectionRangePublic(0, 1, 0, 3);
            var invocation = editor.CaptureQuickPartInsertion(); invocation.Should().NotBeNull(); var foreign = Document("FOREIGN");
            if (rebind) editor.LoadDocument(foreign); else editor.SetSelectionRangePublic(0, 5, 0, 5);
            editor.TryInsertQuickPartPlain(invocation!, "NEW\nLINES").Should().BeFalse();
            Text(document).Should().Equal("ORIGINAL"); Text(foreign).Should().Equal("FOREIGN"); editor.CanUndo.Should().BeFalse();
        }
    });

    private static Task Run(Action action) => Session.Dispatch(action, CancellationToken.None);
    private static DocumentView Editor(TextDocument document)
    { var editor = new DocumentView(); editor.LoadDocument(document); editor.Measure(new Size(800, 1200)); return editor; }
    private static string[] Text(TextDocument document) => document.Paragraphs.Select(p => p.PlainText).ToArray();
    private static TextDocument Document(params string[] text)
    {
        var document = TextDocument.CreateEmpty(); document.Blocks.Clear();
        foreach (var value in text) document.Blocks.Add(new Paragraph(value)); return document;
    }
    private static TextDocument Styled()
    {
        var document = Document("DROP"); var paragraph = document.Paragraphs.Single();
        document.Styles.Add("CaseUnderline", new DocumentStyle { Id = "CaseUnderline", Name = "Case Underline",
            Type = StyleType.Character, Run = new RunFormatting { Underline = true } });
        paragraph.Runs.Add(new Run("TAIL") { StyleId = "CaseUnderline" }); return document;
    }
}
