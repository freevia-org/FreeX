using FreeW.App.Presentation.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Presentation.Tests.Editing;

public sealed class BodyRunAndMarkFormattingEditingSessionTests
{
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void ToggleAggregatesRawSelectedRunsAndMarksAndUndoesBothTogether(bool runOn, bool markOn)
    {
        var document = Document();
        var effects = new RunTextEffects { ContextualAlternates = "raw calt", Glow = "raw glow" };
        var raw = RunFormatting.Default with { Bold = runOn, FontFamily = "Carlito", TextEffects = effects };
        var mark = RunFormatting.Default with { Bold = markOn, ColorHex = "#123456", TextEffects = effects };
        var paragraph = new Paragraph { MarkFormatting = mark };
        paragraph.Runs.Add(new Run("abc", raw)
        {
            CommentId = 7, HyperlinkUrl = "https://example.invalid/target", HyperlinkTooltip = "kept",
        });
        document.Blocks.Add(paragraph);
        var session = new DocumentEditingSession(); session.LoadDocument(document);
        var expected = !(runOn && markOn);

        session.TryToggleRunFormatting([Range(0, 1, 2)], [0, 0],
            format => format.Bold, (format, value) => format with { Bold = value }).Should().BeTrue();

        paragraph.PlainText.Should().Be("abc");
        var characters = paragraph.Runs.SelectMany(run => run.Text.Select(_ => run)).ToArray();
        var selected = characters[1];
        selected.Formatting.Should().Be(raw with { Bold = expected });
        selected.Formatting.TextEffects.Should().BeSameAs(effects);
        selected.CommentId.Should().Be(7);
        selected.HyperlinkUrl.Should().Be("https://example.invalid/target");
        selected.HyperlinkTooltip.Should().Be("kept");
        characters[0].Formatting.Should().Be(raw);
        characters[2].Formatting.Should().Be(raw);
        paragraph.MarkFormatting.Should().Be(mark with { Bold = expected });
        session.Commands.Undo().Should().BeTrue();
        paragraph.Runs.Should().ContainSingle().Which.Formatting.Should().Be(raw);
        paragraph.MarkFormatting.Should().BeSameAs(mark);
        session.Commands.CanUndo.Should().BeFalse();
        session.Commands.Redo().Should().BeTrue();
        paragraph.Runs.SelectMany(run => run.Text.Select(_ => run.Formatting)).ElementAt(1).Bold.Should().Be(expected);
        paragraph.MarkFormatting!.Bold.Should().Be(expected);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void MarkOnlyToggleUsesEligibleEmptyLiteralSeedWithoutEditingThatLiteral(bool seedOn)
    {
        var document = Document();
        var raw = RunFormatting.Default with
        {
            Bold = seedOn, FontFamily = "Carlito", CharacterSpacingPt = 1.5,
            TextEffects = new RunTextEffects { Shadow = "raw shadow" },
        };
        var paragraph = new Paragraph();
        var empty = new Run("", raw); paragraph.Runs.Add(empty); document.Blocks.Add(paragraph);
        var session = new DocumentEditingSession(); session.LoadDocument(document);

        session.TryToggleRunFormatting([Range(0, 0, 0)], [0],
            format => format.Bold, (format, value) => format with { Bold = value }).Should().BeTrue();

        paragraph.MarkFormatting.Should().Be(raw with { Bold = !seedOn });
        paragraph.Runs.Should().ContainSingle().Which.Should().BeSameAs(empty);
        empty.Formatting.Should().BeSameAs(raw);
        session.Commands.Undo().Should().BeTrue();
        paragraph.MarkFormatting.Should().BeNull();
        empty.Formatting.Should().BeSameAs(raw);
        session.Commands.CanUndo.Should().BeFalse();
        session.Commands.Redo().Should().BeTrue();
        paragraph.MarkFormatting!.Bold.Should().Be(!seedOn);
    }

    [Fact]
    public void ApplyCombinesTrackedRunCommandsAndSelectedMarksWithoutTouchingOtherParagraphs()
    {
        var document = Document(); document.TrackRevisions = true; document.DoNotTrackFormatting = false;
        var raw = RunFormatting.Default with { FontFamily = "Carlito", KerningMinSizePt = 0 };
        var mark = raw with { ColorHex = "#123456" };
        var paragraph = new Paragraph { MarkFormatting = mark };
        paragraph.Runs.Add(new Run("abc", raw) { CommentId = 9 }); document.Blocks.Add(paragraph);
        var untouched = new Paragraph("outside"); document.Blocks.Add(untouched);
        var session = new DocumentEditingSession(() => "Test author", () => "2026-01-01T00:00:00Z");
        session.LoadDocument(document);

        session.TryApplyRunFormatting([Range(0, 1, 2), Range(0, 1, 2)], [0, 0],
            format => format with { CharacterSpacingPt = 2 }).Should().BeTrue();

        var selected = paragraph.Runs.Single(run => run.Text == "b");
        selected.Formatting.Should().Be(raw with { CharacterSpacingPt = 2 });
        selected.CommentId.Should().Be(9);
        selected.FormatRevision.Should().NotBeNull();
        selected.FormatRevision!.PreviousFormatting.Should().Be(raw);
        paragraph.MarkFormatting.Should().Be(mark with { CharacterSpacingPt = 2 });
        untouched.Runs.Should().ContainSingle().Which.Formatting.CharacterSpacingPt.Should().Be(0);
        untouched.MarkFormatting.Should().BeNull();
        session.Commands.Undo().Should().BeTrue();
        paragraph.Runs.Should().ContainSingle().Which.Formatting.Should().Be(raw);
        paragraph.MarkFormatting.Should().BeSameAs(mark);
        session.Commands.CanUndo.Should().BeFalse();
        session.Commands.Redo().Should().BeTrue();
        paragraph.MarkFormatting!.CharacterSpacingPt.Should().Be(2);
    }

    [Fact]
    public void IdentityApplyHandlesRunAndMarkSelectionsWithoutHistoryOrMaterializingNullMark()
    {
        var document = Document(); var paragraph = new Paragraph("text"); document.Blocks.Add(paragraph);
        var session = new DocumentEditingSession(); session.LoadDocument(document);
        var changes = 0; session.Changed += () => changes++;

        session.TryApplyRunFormatting([Range(0, 0, 4)], [0], format => format).Should().BeTrue();
        session.TryApplyRunFormatting([], [0], format => format).Should().BeTrue();

        paragraph.MarkFormatting.Should().BeNull();
        session.Commands.CanUndo.Should().BeFalse(); changes.Should().Be(0);
    }

    [Fact]
    public void MarkOnlyApplyUsesRawDefaultRatherThanFlatteningDocumentInheritance()
    {
        var document = Document(); document.DefaultRun = RunFormatting.Default with { Bold = true, FontSizePt = 30 };
        var empty = new Paragraph(); document.Blocks.Add(empty);
        var session = new DocumentEditingSession(); session.LoadDocument(document);

        session.TryApplyRunFormatting([], [0], format => format with { Italic = true }).Should().BeTrue();

        empty.MarkFormatting.Should().Be(RunFormatting.Default with { Italic = true });
        empty.MarkFormatting!.FontSizePt.Should().BeNull();
        empty.Runs.Should().BeEmpty();
        session.Commands.Undo().Should().BeTrue(); empty.MarkFormatting.Should().BeNull();
    }

    [Fact]
    public void MissingRangesAndInvalidOrNonParagraphMarksRemainUnhandled()
    {
        var document = Document(); document.Blocks.Add(new Paragraph("text")); document.Blocks.Add(Table.Create(1, 1));
        var session = new DocumentEditingSession(); session.LoadDocument(document);

        session.TryApplyRunFormatting([], [-1, 1, 99], format => format with { Bold = true }).Should().BeFalse();
        session.TryToggleRunFormatting([], [-1, 1, 99],
            format => format.Bold, (format, value) => format with { Bold = value }).Should().BeFalse();

        session.Commands.CanUndo.Should().BeFalse();
    }

    [Fact]
    public void ThrowingMarkTransformCannotPartiallyApplyPreparedRunCommands()
    {
        var document = Document(); var raw = RunFormatting.Default with { FontFamily = "run" };
        var mark = RunFormatting.Default with { FontFamily = "mark" };
        var paragraph = new Paragraph { MarkFormatting = mark };
        paragraph.Runs.Add(new Run("text", raw)); document.Blocks.Add(paragraph);
        var session = new DocumentEditingSession(); session.LoadDocument(document);

        Action apply = () => session.TryApplyRunFormatting([Range(0, 0, 4)], [0],
            format => format.FontFamily == "mark" ? throw new InvalidOperationException("rejected mark")
                : format with { Bold = true });
        apply.Should().Throw<InvalidOperationException>().WithMessage("rejected mark");

        paragraph.Runs.Should().ContainSingle().Which.Formatting.Should().BeSameAs(raw);
        paragraph.MarkFormatting.Should().BeSameAs(mark); session.Commands.CanUndo.Should().BeFalse();
    }

    private static DocumentTextRange Range(int block, int start, int end) =>
        new(new DocumentTextPosition(block, start), new DocumentTextPosition(block, end));

    private static TextDocument Document()
    {
        var document = TextDocument.CreateEmpty(); document.Blocks.Clear(); return document;
    }
}
