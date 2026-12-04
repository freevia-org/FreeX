using System.Globalization;
using System.Text.Json;
using FreeW.App.Presentation.Dialogs;
using FreeW.App.Presentation.DocumentView;
using FreeW.App.Presentation.Editing;

namespace FreeW.App.Presentation.Tests.Dialogs;

/// <summary>Observable inheritance contracts; these do not assume any particular raw presence-flag design.</summary>
public sealed class InheritedParagraphToggleOverrideTests
{
    [Theory]
    [InlineData(ParagraphBreaksDialogEdits.PageBreakBefore, "style")]
    [InlineData(ParagraphBreaksDialogEdits.KeepWithNext, "style")]
    [InlineData(ParagraphBreaksDialogEdits.KeepLinesTogether, "style")]
    [InlineData(ParagraphBreaksDialogEdits.PageBreakBefore, "document-default")]
    [InlineData(ParagraphBreaksDialogEdits.KeepWithNext, "document-default")]
    [InlineData(ParagraphBreaksDialogEdits.KeepLinesTogether, "document-default")]
    public void ClearingAnInheritedFlowToggleOverridesOnlyThatEffectiveValueAndReplaysThroughOwnerHistory(
        ParagraphBreaksDialogEdits field, string inheritance)
    {
        var (document, source, owner) = Create(inheritance);
        var effective = DocumentParagraphFormattingResolver.Resolve(document, source);
        Value(effective, field).Should().BeTrue("the real style/default owner supplies the checked dialog seed");
        Value(source.Formatting, field).Should().BeFalse("the paragraph has no authored true value of its own");
        var initial = ParagraphBreaksDialogPlanner.BuildInitialState(effective, CultureInfo.InvariantCulture);
        var input = new ParagraphBreaksDialogInput(initial.LeftText, initial.RightText, initial.SpecialIndex,
            initial.SpecialAmountText, initial.SpaceBeforeText, initial.SpaceAfterText, initial.LineSpacingText,
            initial.KeepWithNext, initial.KeepLinesTogether, initial.WidowControl, initial.PageBreakBefore,
            initial.SuppressAutoHyphens, initial.SuppressLineNumbers, initial.ContextualSpacing) { InitialState = initial };
        input = field switch
        {
            ParagraphBreaksDialogEdits.PageBreakBefore => input with { PageBreakBefore = false },
            ParagraphBreaksDialogEdits.KeepWithNext => input with { KeepWithNext = false },
            ParagraphBreaksDialogEdits.KeepLinesTogether => input with { KeepLinesTogether = false },
            _ => throw new ArgumentOutOfRangeException(nameof(field)),
        };
        ParagraphBreaksDialogPlanner.TryBuildResult(input, CultureInfo.InvariantCulture, out var result, out var error).Should().BeTrue();
        error.Should().BeNull(); result!.Intent!.Fields.Should().Be(field);
        var before = Snapshot(document); var raw = Raw(source); var ownerChanged = 0;
        owner.Changed += () => ownerChanged++;

        // Check the user-observable effect first. The current bool-only model may call this a no-op;
        // that is the regression, not a reason to require nonexistent raw flags in this test.
        _ = Apply(owner, result);
        Value(DocumentParagraphFormattingResolver.Resolve(document, source), field).Should().BeFalse(
            "unchecking an inherited true value must author an effective false override");
        foreach (var other in Fields.Where(candidate => candidate != field))
            Value(DocumentParagraphFormattingResolver.Resolve(document, source), other).Should().BeTrue();
        Raw(source).Should().Be(raw); ownerChanged.Should().Be(1);
        var after = Snapshot(document); after.Should().NotBe(before);
        owner.Commands.CanUndo.Should().BeTrue(); owner.Commands.Undo().Should().BeTrue();
        Snapshot(document).Should().Be(before); Value(DocumentParagraphFormattingResolver.Resolve(document, source), field).Should().BeTrue();
        owner.Commands.CanUndo.Should().BeFalse(); owner.Commands.CanRedo.Should().BeTrue();
        owner.Commands.Redo().Should().BeTrue(); Snapshot(document).Should().Be(after);
        Value(DocumentParagraphFormattingResolver.Resolve(document, source), field).Should().BeFalse();
        Raw(source).Should().Be(raw); ownerChanged.Should().Be(3);
    }

    private static readonly ParagraphBreaksDialogEdits[] Fields =
        [ParagraphBreaksDialogEdits.PageBreakBefore, ParagraphBreaksDialogEdits.KeepWithNext, ParagraphBreaksDialogEdits.KeepLinesTogether];

    private static (TextDocument Document, Paragraph Source, DocumentEditingSession Owner) Create(string inheritance)
    {
        var document = new TextDocument();
        var inherited = ParagraphFormatting.Default with { PageBreakBefore = true, KeepWithNext = true, KeepLinesTogether = true };
        if (inheritance == "style")
        {
            document.Styles.Add("FlowBase", new DocumentStyle { Id = "FlowBase", Name = "Flow base", Paragraph = inherited });
            document.Styles.Add("FlowDerived", new DocumentStyle { Id = "FlowDerived", Name = "Flow derived", BasedOnStyleId = "FlowBase" });
        }
        else document.DefaultParagraph = inherited;
        // Other direct formatting keeps this case on the ordinary style overlay path, not its
        // all-default shortcut. Clearing a flow toggle must preserve that unrelated paragraph data.
        var source = new Paragraph { StyleId = inheritance == "style" ? "FlowDerived" : null,
            Formatting = ParagraphFormatting.Default with { SpaceBeforePt = 3, SpaceBeforeIsSet = true },
            MarkFormatting = RunFormatting.Default with { FontSizePt = 9 } };
        source.Runs.Add(new Run("cached-source") { FieldKind = RunFieldKind.PageNumber });
        source.Runs.Add(new Run("literal", RunFormatting.Default with { Italic = true }));
        document.Blocks.Add(source); document.Blocks.Add(new Paragraph("unrelated body"));
        var owner = new DocumentEditingSession(); owner.LoadDocument(document); return (document, source, owner);
    }
    private static bool Value(ParagraphFormatting p, ParagraphBreaksDialogEdits field) => field switch
    {
        ParagraphBreaksDialogEdits.PageBreakBefore => p.PageBreakBefore,
        ParagraphBreaksDialogEdits.KeepWithNext => p.KeepWithNext,
        ParagraphBreaksDialogEdits.KeepLinesTogether => p.KeepLinesTogether,
        _ => throw new ArgumentOutOfRangeException(nameof(field)),
    };
    private static bool Apply(DocumentEditingSession owner, ParagraphBreaksDialogResult r) =>
        owner.Paragraphs.ApplyDialogFormatting([0], r.LeftPt, r.RightPt, r.FirstLinePt, r.SpaceBeforePt, r.SpaceAfterPt,
            r.LineSpacing, r.KeepWithNext, r.KeepLinesTogether, r.WidowControl, r.PageBreakBefore, r.SuppressAutoHyphens,
            r.SuppressLineNumbers, r.ContextualSpacing, r.Intent);
    private static string Raw(Paragraph p) => JsonSerializer.Serialize(new
        { p.StyleId, p.MarkFormatting, Runs = p.Runs.ToArray(), Bookmarks = p.BookmarkBoundaries.ToArray() });
    private static string Snapshot(TextDocument d) => JsonSerializer.Serialize(new
        { Blocks = d.Blocks.Cast<object>().ToArray(), d.DefaultParagraph, d.Styles });
}
