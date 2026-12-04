using System.Globalization;
using System.Text.Json;
using FreeW.App.Presentation.Dialogs;
using FreeW.App.Presentation.DocumentView;
using FreeW.App.Presentation.Editing;

namespace FreeW.App.Presentation.Tests.Dialogs;

public sealed class ParagraphDialogIntentTests
{
    [Theory]
    [InlineData("none")]
    [InlineData("default")]
    [InlineData("based-on")]
    public void EditingIndentAndBeforePreservesEveryOtherDirectValueAndFlag(string inheritance)
    {
        var (document, source, session) = Create(inheritance);
        var before = source.Formatting; var raw = Raw(source); var snapshot = Snapshot(document);
        var initial = Seed(document, source);
        initial.ContextualSpacing.Should().Be(inheritance != "none");
        var result = Result(Input(initial) with { LeftText = "42", SpaceBeforeText = "14" });
        result.Intent!.Fields.Should().Be(ParagraphBreaksDialogEdits.Left | ParagraphBreaksDialogEdits.SpaceBefore);
        var expected = before with { IndentLeftPt = 42, IndentLeftIsSet = true, SpaceBeforePt = 14, SpaceBeforeIsSet = true };
        Apply(session, [0], result).Should().BeTrue(); source.Formatting.Should().Be(expected);
        source.Formatting.ContextualSpacing.Should().BeNull(); Raw(source).Should().Be(raw);
        var after = Snapshot(document);
        session.Commands.Undo().Should().BeTrue(); Snapshot(document).Should().Be(snapshot);
        session.Commands.Redo().Should().BeTrue(); Snapshot(document).Should().Be(after); Raw(source).Should().Be(raw);
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public void AChangedEffectiveCheckboxAuthorsAnExplicitTrueOrFalse(bool inherited, bool requested)
    {
        var (document, source, session) = Create("default");
        document.DefaultParagraph = document.DefaultParagraph with { ContextualSpacing = inherited };
        var initial = Seed(document, source); initial.ContextualSpacing.Should().Be(inherited);
        var before = source.Formatting; var raw = Raw(source);
        var result = Result(Input(initial) with { ContextualSpacing = requested });
        result.Intent!.Fields.Should().Be(ParagraphBreaksDialogEdits.ContextualSpacing);
        Apply(session, [0], result).Should().BeTrue(); source.Formatting.Should().Be(before with { ContextualSpacing = requested });
        session.Commands.Undo().Should().BeTrue(); source.Formatting.Should().Be(before); source.Formatting.ContextualSpacing.Should().BeNull();
        session.Commands.Redo().Should().BeTrue(); source.Formatting.ContextualSpacing.Should().Be(requested); Raw(source).Should().Be(raw);
    }

    [Theory]
    [InlineData(ParagraphBreaksDialogEdits.Right)]
    [InlineData(ParagraphBreaksDialogEdits.FirstLine)]
    [InlineData(ParagraphBreaksDialogEdits.SpaceAfter)]
    [InlineData(ParagraphBreaksDialogEdits.LineSpacing)]
    [InlineData(ParagraphBreaksDialogEdits.KeepWithNext)]
    [InlineData(ParagraphBreaksDialogEdits.KeepLinesTogether)]
    [InlineData(ParagraphBreaksDialogEdits.WidowControl)]
    [InlineData(ParagraphBreaksDialogEdits.PageBreakBefore)]
    [InlineData(ParagraphBreaksDialogEdits.SuppressAutoHyphens)]
    [InlineData(ParagraphBreaksDialogEdits.SuppressLineNumbers)]
    public void EachOtherLogicalFieldAuthorsOnlyItsOwnDirectValueAndFlag(ParagraphBreaksDialogEdits edit)
    {
        var (document, source, session) = Create("based-on"); var before = source.Formatting;
        var input = Input(Seed(document, source));
        var (changed, expected) = edit switch
        {
            ParagraphBreaksDialogEdits.Right => (input with { RightText = "26" }, before with { IndentRightPt = 26, IndentRightIsSet = true }),
            ParagraphBreaksDialogEdits.FirstLine => (input with { SpecialIndex = 1, SpecialAmountText = "5" }, before with { FirstLineIndentPt = 5, FirstLineIndentIsSet = true }),
            ParagraphBreaksDialogEdits.SpaceAfter => (input with { SpaceAfterText = "25" }, before with { SpaceAfterPt = 25, SpaceAfterIsSet = true }),
            ParagraphBreaksDialogEdits.LineSpacing => (input with { LineSpacingText = "2" }, before with { LineRule = LineSpacingRule.Multiple, LineSpacing = 2, LineSpacingIsSet = true }),
            ParagraphBreaksDialogEdits.KeepWithNext => (input with { KeepWithNext = true }, before with { KeepWithNext = true, KeepWithNextIsSet = true }),
            ParagraphBreaksDialogEdits.KeepLinesTogether => (input with { KeepLinesTogether = true }, before with { KeepLinesTogether = true, KeepLinesTogetherIsSet = true }),
            ParagraphBreaksDialogEdits.WidowControl => (input with { WidowControl = false }, before with { WidowControl = false, WidowControlIsSet = true }),
            ParagraphBreaksDialogEdits.PageBreakBefore => (input with { PageBreakBefore = true }, before with { PageBreakBefore = true, PageBreakBeforeIsSet = true }),
            ParagraphBreaksDialogEdits.SuppressAutoHyphens => (input with { SuppressAutoHyphens = false }, before with { SuppressAutoHyphens = false, SuppressAutoHyphensIsSet = true }),
            ParagraphBreaksDialogEdits.SuppressLineNumbers => (input with { SuppressLineNumbers = false }, before with { SuppressLineNumbers = false, SuppressLineNumbersIsSet = true }),
            _ => throw new ArgumentOutOfRangeException(nameof(edit)),
        };
        var result = Result(changed); result.Intent!.Fields.Should().Be(edit); var raw = Raw(source);
        Apply(session, [0], result).Should().BeTrue(); source.Formatting.Should().Be(expected); Raw(source).Should().Be(raw);
        session.Commands.Undo().Should().BeTrue(); source.Formatting.Should().Be(before);
        session.Commands.Redo().Should().BeTrue(); source.Formatting.Should().Be(expected);
    }

    [Fact]
    public void ASelectionPreservesDifferingUntouchedDirectValuesRatherThanCopyingTheFirstSeed()
    {
        var (document, source, session) = Create("default");
        var second = new Paragraph("second") { Formatting = ParagraphFormatting.Default with
            { ContextualSpacing = true, IndentRightPt = 19, IndentRightIsSet = true, LineRule = LineSpacingRule.Exact, LineHeightPt = 17, LineSpacingIsSet = true } };
        var third = new Paragraph("third") { Formatting = ParagraphFormatting.Default with
            { ContextualSpacing = false, SpaceAfterPt = 23, SpaceAfterIsSet = true, SuppressLineNumbers = true, SuppressLineNumbersIsSet = true } };
        document.Blocks.Add(second); document.Blocks.Add(third);
        var sources = new[] { source, second, third }; var before = sources.Select(p => p.Formatting).ToArray();
        var raw = sources.Select(Raw).ToArray(); var snapshot = Snapshot(document);
        var result = Result(Input(Seed(document, source)) with { LeftText = "42", SpaceBeforeText = "14" });
        var expected = before.Select(p => p with { IndentLeftPt = 42, IndentLeftIsSet = true, SpaceBeforePt = 14, SpaceBeforeIsSet = true }).ToArray();
        Apply(session, [0, 2, 3], result).Should().BeTrue(); sources.Select(p => p.Formatting).Should().Equal(expected);
        sources.Select(Raw).Should().Equal(raw); var after = Snapshot(document);
        session.Commands.Undo().Should().BeTrue(); Snapshot(document).Should().Be(snapshot);
        session.Commands.Redo().Should().BeTrue(); Snapshot(document).Should().Be(after);
    }

    [Fact]
    public void AnUnchangedOrRevertedDialogPreservesPendingRedoAndAllInheritanceFlags()
    {
        var (document, source, session) = Create("based-on"); var before = source.Formatting;
        session.FormatParagraphs([0], p => p with { SpaceBeforePt = 99, SpaceBeforeIsSet = true }).Should().BeTrue();
        session.Commands.Undo().Should().BeTrue(); var snapshot = Snapshot(document);
        var initial = Seed(document, source);
        // The accepted semantic value is back at its initial value, regardless of interim UI changes.
        var result = Result(Input(initial)); result.Intent!.Fields.Should().Be(ParagraphBreaksDialogEdits.None);
        Apply(session, [0], result).Should().BeFalse(); source.Formatting.Should().Be(before);
        Snapshot(document).Should().Be(snapshot); session.Commands.CanUndo.Should().BeFalse(); session.Commands.CanRedo.Should().BeTrue();
        session.Commands.Redo().Should().BeTrue(); source.Formatting.SpaceBeforePt.Should().Be(99);
    }

    [Fact]
    public void ProgrammaticCallsWithoutIntentKeepTheExistingExplicitSetterContract()
    {
        var (_, source, session) = Create("default");
        var initial = ParagraphBreaksDialogPlanner.BuildInitialState(ParagraphFormatting.Default, CultureInfo.InvariantCulture);
        var result = Result(Input(initial) with { InitialState = null }); result.Intent.Should().BeNull();
        Apply(session, [0], result).Should().BeTrue();
        source.Formatting.ContextualSpacing.Should().BeFalse();
        source.Formatting.PageBreakBeforeIsSet.Should().BeTrue(); source.Formatting.KeepWithNextIsSet.Should().BeTrue();
        source.Formatting.KeepLinesTogetherIsSet.Should().BeTrue();
        source.Formatting.IndentLeftIsSet.Should().BeTrue(); source.Formatting.IndentRightIsSet.Should().BeTrue();
        source.Formatting.FirstLineIndentIsSet.Should().BeTrue(); source.Formatting.SpaceBeforeIsSet.Should().BeTrue();
        source.Formatting.SpaceAfterIsSet.Should().BeTrue(); source.Formatting.LineSpacingIsSet.Should().BeTrue();
        source.Formatting.WidowControlIsSet.Should().BeTrue(); source.Formatting.SuppressAutoHyphensIsSet.Should().BeTrue();
        source.Formatting.SuppressLineNumbersIsSet.Should().BeTrue();
    }

    [Fact]
    public void StyleFormatMenuUsesTheSameEffectiveSeedAndIntentWithoutFreezingItsBasedOnValues()
    {
        var (document, _, _) = Create("based-on");
        var session = StyleDefinitionDialogPlanner.CreateModifySession(document, document.Styles["Leaf"]);
        var before = session.Paragraph; var initial = ParagraphBreaksDialogPlanner.BuildInitialState(session.ParagraphDialogFormatting, CultureInfo.InvariantCulture);
        initial.ContextualSpacing.Should().BeTrue();
        session.ApplyParagraphDialogResult(Result(Input(initial) with { LeftText = "42" }));
        session.Paragraph.Should().Be(before with { IndentLeftPt = 42, IndentLeftIsSet = true });
        session.Paragraph.ContextualSpacing.Should().BeNull();
        session.ApplyParagraphDialogResult(Result(Input(initial) with { ContextualSpacing = false }));
        session.Paragraph.ContextualSpacing.Should().BeFalse();
    }

    private static (TextDocument Document, Paragraph Source, DocumentEditingSession Session) Create(string inheritance)
    {
        var document = new TextDocument();
        var inherited = ParagraphFormatting.Default with { IndentLeftPt = 12, IndentLeftIsSet = true,
            IndentRightPt = 8, IndentRightIsSet = true, SpaceBeforePt = 4, SpaceBeforeIsSet = true,
            SpaceAfterPt = 6, SpaceAfterIsSet = true, LineSpacing = 1.5, LineSpacingIsSet = true,
            WidowControl = true, WidowControlIsSet = true, SuppressAutoHyphens = true, SuppressAutoHyphensIsSet = true,
            SuppressLineNumbers = true, SuppressLineNumbersIsSet = true, ContextualSpacing = true };
        if (inheritance == "default") document.DefaultParagraph = inherited;
        if (inheritance == "based-on")
        {
            document.Styles.Add("Base", new DocumentStyle { Id = "Base", Name = "Base", Paragraph = inherited });
            document.Styles.Add("Leaf", new DocumentStyle { Id = "Leaf", Name = "Leaf", BasedOnStyleId = "Base" });
        }
        var source = new Paragraph { StyleId = inheritance == "based-on" ? "Leaf" : null,
            MarkFormatting = RunFormatting.Default with { FontSizePt = 9 } };
        source.Runs.Add(new Run("cached-source") { FieldKind = RunFieldKind.PageNumber });
        source.Runs.Add(new Run("literal", RunFormatting.Default with { Italic = true }));
        document.Blocks.Add(source); document.Blocks.Add(new Paragraph("unrelated body"));
        var session = new DocumentEditingSession(); session.LoadDocument(document); return (document, source, session);
    }
    private static ParagraphBreaksInitialState Seed(TextDocument document, Paragraph source) =>
        ParagraphBreaksDialogPlanner.BuildInitialState(DocumentParagraphFormattingResolver.Resolve(document, source), CultureInfo.InvariantCulture);
    private static ParagraphBreaksDialogInput Input(ParagraphBreaksInitialState s) => new(s.LeftText, s.RightText,
        s.SpecialIndex, s.SpecialAmountText, s.SpaceBeforeText, s.SpaceAfterText, s.LineSpacingText,
        s.KeepWithNext, s.KeepLinesTogether, s.WidowControl, s.PageBreakBefore, s.SuppressAutoHyphens, s.SuppressLineNumbers, s.ContextualSpacing)
        { InitialState = s };
    private static ParagraphBreaksDialogResult Result(ParagraphBreaksDialogInput input)
    {
        ParagraphBreaksDialogPlanner.TryBuildResult(input, CultureInfo.InvariantCulture, out var result, out var error).Should().BeTrue();
        error.Should().BeNull(); return result!;
    }
    private static bool Apply(DocumentEditingSession session, IReadOnlyList<int> indices, ParagraphBreaksDialogResult r) =>
        session.Paragraphs.ApplyDialogFormatting(indices, r.LeftPt, r.RightPt, r.FirstLinePt, r.SpaceBeforePt, r.SpaceAfterPt,
            r.LineSpacing, r.KeepWithNext, r.KeepLinesTogether, r.WidowControl, r.PageBreakBefore, r.SuppressAutoHyphens, r.SuppressLineNumbers, r.ContextualSpacing, r.Intent);
    private static string Raw(Paragraph p) => JsonSerializer.Serialize(new { p.StyleId, p.MarkFormatting, Runs = p.Runs.ToArray() });
    private static string Snapshot(TextDocument d) => JsonSerializer.Serialize(new { Blocks = d.Blocks.Cast<object>().ToArray(), d.DefaultParagraph, d.Styles });
}
