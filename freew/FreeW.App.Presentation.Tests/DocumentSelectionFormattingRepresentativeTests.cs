using System.Globalization;
using FreeW.App.Presentation.Dialogs;
using FreeW.App.Presentation.DocumentView;

namespace FreeW.App.Presentation.Tests;

public sealed class DocumentSelectionFormattingRepresentativeTests
{
    private const string AlternatesOn =
        "<w14:cntxtAlts xmlns:w14=\"http://schemas.microsoft.com/office/word/2010/wordml\" w14:val=\"true\" />";
    private const string AlternatesOff =
        "<w14:cntxtAlts xmlns:w14=\"http://schemas.microsoft.com/office/word/2010/wordml\" w14:val=\"false\" />";

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void BoundaryCaretDoesNotOverrideOneOrTwoUniformSelectedEffectiveRuns(int runCount)
    {
        var document = TextDocument.CreateEmpty();
        document.Styles["Selected"] = new DocumentStyle
        {
            Id = "Selected", Name = "Selected", Run = new RunFormatting { FontSizePt = 22, Italic = true },
        };
        var paragraph = new Paragraph { StyleId = "Selected" };
        var preceding = new RunFormatting { FontSizePt = 14, Italic = false, ExplicitlyOff = RunToggleOverrides.Italic };
        var authored = new RunFormatting { NoProof = true };
        paragraph.Runs.Add(new Run("before ", preceding));
        if (runCount == 1) paragraph.Runs.Add(new Run("target", authored));
        else
        {
            paragraph.Runs.Add(new Run("tar", authored));
            paragraph.Runs.Add(new Run("get", authored));
        }
        document.Blocks.Clear(); document.Blocks.Add(paragraph);
        var current = DocumentFormattingProbePlanner.Resolve(document, paragraph, 7).Run;
        current.FontSizePt.Should().Be(14); current.Italic.Should().BeFalse();
        var ranges = new[] { new DocumentFormattingTextRange(paragraph, 7, 13) };
        DocumentSelectionFormattingPlanner.ResolveSelectedFormatting(document, ranges).Should().HaveCount(runCount);

        var selection = DocumentSelectionFormattingPlanner.Build(document, current, ranges);

        selection.Run.FontSizePt.Should().Be(22); selection.Run.Italic.Should().BeTrue();
        selection.SizeIndeterminate.Should().BeFalse(); selection.ItalicIndeterminate.Should().BeFalse();
        var session = FontDialogPlanner.CreateSession(selection, CultureInfo.InvariantCulture);
        session.InitialState.FontSizeText.Should().Be("22");
        session.BuildApplyPlan(session.PlanAcceptance(session.InitialState).Result!).Commands.Should().BeEmpty();
        paragraph.Runs[0].Formatting.Should().BeSameAs(preceding);
        paragraph.Runs.Skip(1).Should().OnlyContain(run => ReferenceEquals(run.Formatting, authored));
        authored.FontSizePt.Should().BeNull();
    }

    [Fact]
    public void MixedSelectionKeepsFirstSelectedRepresentativeAndUntouchedIntentWithoutMutatingRawEffects()
    {
        var document = TextDocument.CreateEmpty();
        var first = new RunFormatting
        {
            FontSizePt = 22, Bold = true,
            TextEffects = new RunTextEffects { ContextualAlternates = AlternatesOn, Glow = "opaque-first" },
        };
        var second = new RunFormatting
        {
            FontSizePt = 30, Bold = false,
            TextEffects = new RunTextEffects { ContextualAlternates = AlternatesOff, Glow = "opaque-second" },
        };
        var paragraph = new Paragraph();
        paragraph.Runs.Add(new Run("before ", new RunFormatting { FontSizePt = 14 }));
        paragraph.Runs.Add(new Run("a", first)); paragraph.Runs.Add(new Run("b", second));
        document.Blocks.Clear(); document.Blocks.Add(paragraph);
        var current = DocumentFormattingProbePlanner.Resolve(document, paragraph, 7).Run;

        var selection = DocumentSelectionFormattingPlanner.Build(
            document, current, [new DocumentFormattingTextRange(paragraph, 7, 9)]);

        selection.Run.FontSizePt.Should().Be(22); selection.Run.Bold.Should().BeTrue();
        selection.SizeIndeterminate.Should().BeTrue(); selection.BoldIndeterminate.Should().BeTrue();
        selection.ContextualAlternates.Should().BeNull();
        var session = FontDialogPlanner.CreateSession(selection, CultureInfo.InvariantCulture);
        session.InitialState.FontSizeText.Should().BeEmpty();
        session.InitialState.ContextualAlternatesIntent.Should().Be(FontDialogContextualAlternatesIntent.Unchanged);
        var accepted = session.PlanAcceptance(session.InitialState).Result!;
        accepted.ContextualAlternatesIntent.Should().Be(FontDialogContextualAlternatesIntent.Unchanged);
        session.BuildApplyPlan(accepted).Commands.Should().BeEmpty();
        paragraph.Runs[1].Formatting.Should().BeSameAs(first); paragraph.Runs[2].Formatting.Should().BeSameAs(second);
        first.TextEffects!.ContextualAlternates.Should().Be(AlternatesOn); first.TextEffects.Glow.Should().Be("opaque-first");
        second.TextEffects!.ContextualAlternates.Should().Be(AlternatesOff); second.TextEffects.Glow.Should().Be("opaque-second");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void EmptyAndZeroWidthSelectionsPreserveTheExactPendingCallerSeed(bool zeroWidthRange)
    {
        var document = TextDocument.CreateEmpty();
        var paragraph = new Paragraph("before target");
        var pending = new RunFormatting
        {
            FontFamily = "Pending", FontSizePt = 37, ExplicitlyOff = RunToggleOverrides.Bold,
            TextEffects = new RunTextEffects { ContextualAlternates = AlternatesOn, Glow = "pending-opaque" },
        };
        DocumentFormattingTextRange[] ranges = zeroWidthRange
            ? [new DocumentFormattingTextRange(paragraph, 7, 7)] : [];

        var selection = DocumentSelectionFormattingPlanner.Build(document, pending, ranges);

        selection.Run.Should().BeSameAs(pending); selection.Run.FontSizePt.Should().Be(37);
        selection.ContextualAlternates.Should().BeTrue(); selection.SizeIndeterminate.Should().BeFalse();
        var session = FontDialogPlanner.CreateSession(selection, CultureInfo.InvariantCulture);
        session.BuildApplyPlan(session.PlanAcceptance(session.InitialState).Result!).Commands.Should().BeEmpty();
        pending.TextEffects!.Glow.Should().Be("pending-opaque");
    }

    [Fact]
    public void ASelectedEmptyParagraphMarkRemainsAnEffectiveSelectedRepresentative()
    {
        var document = TextDocument.CreateEmpty();
        document.Styles["SelectedMark"] = new DocumentStyle
        {
            Id = "SelectedMark", Name = "SelectedMark", Run = new RunFormatting { FontSizePt = 24, Bold = true },
        };
        var paragraph = new Paragraph { StyleId = "SelectedMark" };
        var current = new RunFormatting { FontSizePt = 14 };

        var selection = DocumentSelectionFormattingPlanner.Build(document, current,
            [new DocumentFormattingTextRange(paragraph, 0, 0, IncludesParagraphMark: true)]);

        selection.Run.Should().Be(DocumentFormattingProbePlanner.Resolve(document, paragraph, 0).Run);
        selection.Run.FontSizePt.Should().Be(24); selection.Run.Bold.Should().BeTrue();
        selection.SizeIndeterminate.Should().BeFalse(); paragraph.Runs.Should().BeEmpty();
        var session = FontDialogPlanner.CreateSession(selection, CultureInfo.InvariantCulture);
        session.BuildApplyPlan(session.PlanAcceptance(session.InitialState).Result!).Commands.Should().BeEmpty();
    }
}
