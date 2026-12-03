using System.Text.Json;
using FreeW.App.Presentation.DocumentView;
using FreeW.App.Presentation.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Presentation.Tests;

public sealed class RunNumericZeroResetTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void BasedOnZeroOverridesAnAncestorWithoutFlatteningTheUnsetRun(bool position)
    {
        var document = TextDocument.CreateEmpty(); document.Blocks.Clear();
        document.DefaultRun = Author(RunFormatting.Default, position, 3);
        var ancestor = Author(RunFormatting.Default, position, 2);
        var reset = Author(RunFormatting.Default, position, 0);
        document.Styles["Ancestor"] = new DocumentStyle { Id = "Ancestor", Name = "Ancestor", Run = ancestor };
        document.Styles["Reset"] = new DocumentStyle
        {
            Id = "Reset", Name = "Reset", BasedOnStyleId = "Ancestor", Run = reset,
        };
        var raw = RunFormatting.Default with { NoProof = true };
        var paragraph = new Paragraph { StyleId = "Reset" };
        var run = new Run("source", raw); paragraph.Runs.Add(run); document.Blocks.Add(paragraph);

        var effective = DocumentRunFormattingResolver.Resolve(document, paragraph, run);

        Value(effective, position).Should().Be(0); Marked(effective, position).Should().BeTrue();
        run.Formatting.Should().BeSameAs(raw); Marked(raw, position).Should().BeFalse();
        document.Styles["Ancestor"].Run.Should().BeSameAs(ancestor);
        document.Styles["Reset"].Run.Should().BeSameAs(reset);
        run.Formatting = Author(raw, position, 4);
        Value(DocumentRunFormattingResolver.Resolve(document, paragraph, run), position).Should().Be(4);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AuthoringNonzeroAfterZeroClearsOnlyItsMarkerAndKeepsLegacySerialization(bool position)
    {
        var original = RunFormatting.Default with
        {
            NoProof = true, ExplicitlyOff = RunToggleOverrides.Bold,
            TextEffects = new RunTextEffects { Glow = "raw preserved effect" },
        };
        var reset = Author(original, position, 0);
        var positive = Author(reset, position, 2);
        var legacy = position ? original with { PositionPt = 2 } : original with { CharacterSpacingPt = 2 };

        Marked(reset, position).Should().BeTrue(); Value(reset, position).Should().Be(0);
        positive.Should().Be(legacy); Marked(positive, position).Should().BeFalse();
        positive.TextEffects.Should().BeSameAs(original.TextEffects);
        using var defaults = JsonDocument.Parse(JsonSerializer.Serialize(original));
        using var authored = JsonDocument.Parse(JsonSerializer.Serialize(reset));
        using var oldShape = JsonDocument.Parse(JsonSerializer.Serialize(positive));
        var name = position ? nameof(RunFormatting.PositionExplicitZero) : nameof(RunFormatting.CharacterSpacingExplicitZero);
        defaults.RootElement.TryGetProperty(name, out _).Should().BeFalse();
        authored.RootElement.GetProperty(name).GetBoolean().Should().BeTrue();
        oldShape.RootElement.TryGetProperty(name, out _).Should().BeFalse();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SharedRunAndParagraphMarkResetSurvivesCloneAndOneUndoGroup(bool position)
    {
        var document = TextDocument.CreateEmpty(); document.Blocks.Clear();
        var raw = RunFormatting.Default with { NoProof = true, TextEffects = new RunTextEffects { Glow = "kept" } };
        var paragraph = new Paragraph { MarkFormatting = raw };
        paragraph.Runs.Add(new Run("abc", raw) { HyperlinkUrl = "https://example.invalid/target" });
        document.Blocks.Add(paragraph);
        var session = new DocumentEditingSession(); session.LoadDocument(document);
        var range = new DocumentTextRange(new DocumentTextPosition(0, 0), new DocumentTextPosition(0, 3));

        session.TryApplyRunFormatting([range], [0], format => Author(format, position, 0)).Should().BeTrue();

        var expected = Author(raw, position, 0);
        paragraph.Runs.Should().ContainSingle().Which.Formatting.Should().Be(expected);
        ParagraphMarkFormatting.GetRawSeed(paragraph).Should().Be(expected);
        var clone = DocumentModelCloner.CloneParagraph(paragraph, RevisionClonePolicy.Preserve);
        clone.Runs.Single().Formatting.Should().Be(expected); clone.MarkFormatting.Should().Be(expected);
        clone.Runs.Single().Formatting = Author(clone.Runs.Single().Formatting, position, 5);
        paragraph.Runs.Single().Formatting.Should().Be(expected);
        paragraph.Runs.Single().HyperlinkUrl.Should().Be("https://example.invalid/target");
        session.Commands.Undo().Should().BeTrue(); session.Commands.CanUndo.Should().BeFalse();
        paragraph.Runs.Single().Formatting.Should().Be(raw); paragraph.MarkFormatting.Should().Be(raw);
        session.Commands.Redo().Should().BeTrue();
        paragraph.Runs.Single().Formatting.Should().Be(expected); paragraph.MarkFormatting.Should().Be(expected);
    }

    private static RunFormatting Author(RunFormatting format, bool position, double value) =>
        position ? format.WithPositionPt(value) : format.WithCharacterSpacingPt(value);
    private static double Value(RunFormatting format, bool position) => position ? format.PositionPt : format.CharacterSpacingPt;
    private static bool Marked(RunFormatting format, bool position) =>
        position ? format.PositionExplicitZero : format.CharacterSpacingExplicitZero;
}
