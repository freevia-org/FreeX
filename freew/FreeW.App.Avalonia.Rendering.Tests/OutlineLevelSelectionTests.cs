using Avalonia.Headless;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Rendering.Tests;

public sealed class OutlineLevelSelectionTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(EmbeddedFontSkiaApp).Assembly);

    [Theory]
    [InlineData(7, false)]
    [InlineData(8, false)]
    [InlineData(9, false)]
    [InlineData(7, true)]
    [InlineData(8, true)]
    [InlineData(9, true)]
    public Task ExplicitLevelSelectionReachesDeepHeadingsAndRestoresDirectMetadataWithOwnerHistory(
        int level, bool directBodyOverride) => Session.Dispatch(() =>
    {
        var document = DocumentEmbeddedFontTests.Document();
        document.Blocks.Clear();
        var formatting = ParagraphFormatting.Default with
        {
            OutlineLevel = directBodyOverride ? 9 : null,
            SpaceAfterPt = 7, SpaceAfterIsSet = true,
        };
        var mark = DocumentEmbeddedFontTests.Formatting() with { Italic = true };
        var paragraph = new Paragraph { StyleId = "Heading2", Formatting = formatting, MarkFormatting = mark };
        var literal = new Run("source ", DocumentEmbeddedFontTests.Formatting(true));
        var field = new Run("cached-source", DocumentEmbeddedFontTests.Formatting())
            { FieldKind = RunFieldKind.PageNumber, FieldLocked = true };
        paragraph.Runs.AddRange([literal, field]);
        document.Blocks.Add(paragraph);
        using var view = BodyTableGlyphPdfSaveTests.Layout(document);
        view.CanUndo.Should().BeFalse();

        view.SetHeadingLevel(0, level);

        ParagraphOutlineResolver.ResolveLevel(paragraph, document).Should().Be(level);
        paragraph.StyleId.Should().Be($"Heading{level}");
        (paragraph.Formatting with { OutlineLevel = formatting.OutlineLevel }).Should().Be(formatting);
        AssertPayload();
        var applied = paragraph.Formatting;
        view.CanUndo.Should().BeTrue();
        view.Undo();
        paragraph.StyleId.Should().Be("Heading2");
        paragraph.Formatting.Should().Be(formatting);
        view.CanUndo.Should().BeFalse();
        view.CanRedo.Should().BeTrue();
        AssertPayload();
        view.Redo();
        ParagraphOutlineResolver.ResolveLevel(paragraph, document).Should().Be(level);
        paragraph.Formatting.Should().Be(applied);
        AssertPayload();

        void AssertPayload()
        {
            document.Blocks.Should().ContainSingle().Which.Should().BeSameAs(paragraph);
            paragraph.Runs.Should().Equal(literal, field);
            literal.Text.Should().Be("source "); literal.Formatting.Bold.Should().BeTrue();
            field.Text.Should().Be("cached-source");
            field.FieldKind.Should().Be(RunFieldKind.PageNumber); field.FieldLocked.Should().BeTrue();
            paragraph.MarkFormatting.Should().BeSameAs(mark);
        }
    }, CancellationToken.None);
}
