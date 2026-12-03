using System.Globalization;
using System.Text.Json;
using FreeW.App.Presentation.Dialogs;
using FreeW.App.Presentation.DocumentView;
using FreeW.App.Presentation.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Presentation.Tests;

public sealed class RunNumberDefaultResetTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ExplicitDefaultInBasedOnChainOverridesInheritedNumbersWithoutFlatteningTheRun(bool spacing)
    {
        var document = TextDocument.CreateEmpty(); document.Blocks.Clear();
        var ancestor = Nondefault(RunFormatting.Default, spacing);
        var reset = Reset(RunFormatting.Default, spacing);
        document.DefaultRun = ancestor;
        document.Styles["Ancestor"] = new DocumentStyle { Id = "Ancestor", Name = "Ancestor", Run = ancestor };
        document.Styles["Reset"] = new DocumentStyle
        { Id = "Reset", Name = "Reset", BasedOnStyleId = "Ancestor", Run = reset };
        var paragraph = new Paragraph { StyleId = "Reset" };
        var raw = RunFormatting.Default with { NoProof = true };
        var run = new Run("source", raw); paragraph.Runs.Add(run); document.Blocks.Add(paragraph);

        var effective = DocumentRunFormattingResolver.Resolve(document, paragraph, run);

        IsReset(effective, spacing).Should().BeTrue();
        RunOpenTypeFeaturePlanner.Build(effective).HasFeatures.Should().BeFalse();
        run.Formatting.Should().BeSameAs(raw); document.Styles["Ancestor"].Run.Should().BeSameAs(ancestor);
        document.Styles["Reset"].Run.Should().BeSameAs(reset);
        run.Formatting = ancestor;
        IsReset(DocumentRunFormattingResolver.Resolve(document, paragraph, run), spacing).Should().BeFalse();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ChangedDefaultIndexProducesAnAuthoredResetButUnchangedIndexPreservesAbsence(bool spacing)
    {
        var current = Nondefault(RunFormatting.Default, spacing);
        var session = FontDialogPlanner.CreateSession(current, CultureInfo.InvariantCulture);
        var state = spacing ? session.InitialState with { NumberSpacingIndex = 0 }
            : session.InitialState with { NumberFormIndex = 0 };
        var result = session.PlanAcceptance(state).Result!;
        IsReset(result.Formatting, spacing).Should().BeTrue();
        var command = session.BuildApplyPlan(result).Commands.Should().ContainSingle().Which;
        command.Should().BeOfType<FontDialogApplyCommand.ApplyAdvanced>();
        IsReset(((FontDialogApplyCommand.ApplyAdvanced)command).Formatting, spacing).Should().BeTrue();
        var empty = FontDialogPlanner.CreateSession(RunFormatting.Default, CultureInfo.InvariantCulture);
        var unchanged = empty.PlanAcceptance(empty.InitialState).Result!;
        unchanged.Formatting.Should().Be(RunFormatting.Default);
        empty.BuildApplyPlan(unchanged).Commands.Should().BeEmpty();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void UntouchedExplicitDefaultSurvivesIndependentAdvancedChangeAndLaterNondefaultSelection(bool spacing)
    {
        var raw = Reset(RunFormatting.Default, spacing) with
        { NoProof = true, TextEffects = new RunTextEffects { Glow = "unchanged raw effect" } };
        var session = FontDialogPlanner.CreateSession(raw, CultureInfo.InvariantCulture);
        var result = session.PlanAcceptance(session.InitialState with { CharacterSpacingText = "2" }).Result!;
        IsReset(result.Formatting, spacing).Should().BeTrue();
        result.Formatting.TextEffects.Should().BeSameAs(raw.TextEffects); result.Formatting.NoProof.Should().BeTrue();
        var command = session.BuildApplyPlan(result).Commands.OfType<FontDialogApplyCommand.ApplyAdvanced>().Single();
        IsReset(command.Formatting, spacing).Should().BeTrue(); command.Formatting.CharacterSpacingPt.Should().Be(2);
        var changed = spacing ? session.InitialState with { NumberSpacingIndex = 2 }
            : session.InitialState with { NumberFormIndex = 1 };
        var selected = session.PlanAcceptance(changed).Result!.Formatting;
        if (spacing) selected.NumberSpacing.Should().Be(NumberSpacing.Tabular);
        else selected.NumberForm.Should().Be(NumberForm.Lining);
        selected.TextEffects.Should().BeSameAs(raw.TextEffects);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SharedRunAndParagraphMarkResetSurvivesCloneAndOneUndoGroup(bool spacing)
    {
        var document = TextDocument.CreateEmpty(); document.Blocks.Clear();
        var raw = RunFormatting.Default with { NoProof = true, TextEffects = new RunTextEffects { Glow = "kept" } };
        var paragraph = new Paragraph { MarkFormatting = raw };
        paragraph.Runs.Add(new Run("abc", raw) { HyperlinkUrl = "https://example.invalid/target" });
        document.Blocks.Add(paragraph);
        var session = new DocumentEditingSession(); session.LoadDocument(document);
        var range = new DocumentTextRange(new DocumentTextPosition(0, 0), new DocumentTextPosition(0, 3));
        session.TryApplyRunFormatting([range], [0], format => Reset(format, spacing)).Should().BeTrue();
        var expected = Reset(raw, spacing);
        paragraph.Runs.Single().Formatting.Should().Be(expected); paragraph.MarkFormatting.Should().Be(expected);
        var clone = DocumentModelCloner.CloneParagraph(paragraph, RevisionClonePolicy.Preserve);
        clone.Runs.Single().Formatting.Should().Be(expected); clone.MarkFormatting.Should().Be(expected);
        clone.Runs.Single().Formatting = Nondefault(clone.Runs.Single().Formatting, spacing);
        paragraph.Runs.Single().Formatting.Should().Be(expected);
        paragraph.Runs.Single().HyperlinkUrl.Should().Be("https://example.invalid/target");
        session.Commands.Undo().Should().BeTrue(); session.Commands.CanUndo.Should().BeFalse();
        paragraph.Runs.Single().Formatting.Should().Be(raw); paragraph.MarkFormatting.Should().Be(raw);
        session.Commands.Redo().Should().BeTrue();
        paragraph.Runs.Single().Formatting.Should().Be(expected); paragraph.MarkFormatting.Should().Be(expected);
        JsonSerializer.Deserialize<RunFormatting>(JsonSerializer.Serialize(expected)).Should().Be(expected);
    }

    private static RunFormatting Nondefault(RunFormatting format, bool spacing) => spacing
        ? format with { NumberSpacing = NumberSpacing.Proportional } : format with { NumberForm = NumberForm.OldStyle };
    private static RunFormatting Reset(RunFormatting format, bool spacing) => spacing
        ? format with { NumberSpacing = NumberSpacing.DefaultExplicit } : format with { NumberForm = NumberForm.DefaultExplicit };
    private static bool IsReset(RunFormatting format, bool spacing) => spacing
        ? format.NumberSpacing == NumberSpacing.DefaultExplicit : format.NumberForm == NumberForm.DefaultExplicit;
}
