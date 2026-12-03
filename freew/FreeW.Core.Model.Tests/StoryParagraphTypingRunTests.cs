using FreeW.Core.Model;

namespace FreeW.Core.Model.Tests;

public sealed class StoryParagraphTypingRunTests
{
    private static readonly RunFormatting Mark = new()
    {
        FontSizePt = 20, LanguageTag = "en-GB", NoProof = true,
        TextEffects = new RunTextEffects { ContextualAlternates = "<raw-mark />", Shadow = "<shadow />" },
    };
    private static readonly RunFormatting Literal = new() { FontSizePt = 12, Bold = true };

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public void OrdinaryEmptyParagraphUsesRawMarkWithoutChangingSource(int emptyRuns)
    {
        var source = new Paragraph { MarkFormatting = Mark, StyleId = "SourceStyle" };
        source.BookmarkNames.Add("source");
        for (var index = 0; index < emptyRuns; index++)
            source.Runs.Add(new Run(string.Empty, Literal)
            { StyleId = "EmptyRunStyle", HyperlinkUrl = "https://example.invalid/empty" });
        var original = source.Runs.ToArray();

        var typed = StoryParagraphRunEditPlanner.TypingRun(source, 0, "X");

        typed.Text.Should().Be("X");
        typed.Formatting.Should().BeSameAs(Mark);
        typed.StyleId.Should().BeNull();
        typed.HyperlinkUrl.Should().BeNull();
        typed.Control.Should().BeNull();
        source.Runs.Should().Equal(original);
        source.MarkFormatting.Should().BeSameAs(Mark);
        source.StyleId.Should().Be("SourceStyle");
        source.BookmarkNames.Should().Equal("source");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void OrdinaryEmptyParagraphWithoutMarkUsesLastEmptyLiteralOrDefault(bool hasRun)
    {
        var source = new Paragraph();
        if (hasRun)
        {
            source.Runs.Add(new Run(string.Empty, Mark));
            source.Runs.Add(new Run(string.Empty, Literal));
        }

        var typed = StoryParagraphRunEditPlanner.TypingRun(source, 0, "X");

        typed.Formatting.Should().BeSameAs(hasRun ? Literal : RunFormatting.Default);
        source.MarkFormatting.Should().BeNull();
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void AuthoredMarkDoesNotReplaceNonemptyLiteralFormattingOrMetadata(int offset)
    {
        var source = new Paragraph { MarkFormatting = Mark };
        var literal = new Run("A", Literal)
        { StyleId = "CharacterStyle", HyperlinkAnchor = "anchor" };
        source.Runs.Add(literal);

        var typed = StoryParagraphRunEditPlanner.TypingRun(source, offset, "X");

        typed.Formatting.Should().BeSameAs(Literal);
        typed.StyleId.Should().Be(literal.StyleId);
        typed.HyperlinkAnchor.Should().Be(literal.HyperlinkAnchor);
        source.Runs.Should().ContainSingle().Which.Should().BeSameAs(literal);
    }

    [Fact]
    public void AuthoredMarkDoesNotOverrideAnEmptyContentControl()
    {
        var source = new Paragraph { MarkFormatting = Mark };
        var control = new Run(string.Empty, Literal)
        { Control = new ContentControl(ContentControlKind.PlainText), StyleId = "ControlStyle" };
        source.Runs.Add(control);

        var typed = StoryParagraphRunEditPlanner.TypingRun(source, 0, "X");

        typed.Formatting.Should().BeSameAs(Literal);
        typed.Control.Should().BeSameAs(control.Control);
        typed.StyleId.Should().Be(control.StyleId);
    }

    [Fact]
    public void EmptyAtomicFieldDoesNotUseTheOrdinaryEmptyParagraphMark()
    {
        var source = new Paragraph { MarkFormatting = Mark };
        var field = Run.ComplexFieldRun(" PAGE ", string.Empty);
        source.Runs.Add(field);

        var typed = StoryParagraphRunEditPlanner.TypingRun(source, 0, "X");

        typed.Formatting.Should().BeSameAs(RunFormatting.Default);
        typed.ComplexField.Should().BeNull();
        source.Runs.Should().ContainSingle().Which.Should().BeSameAs(field);
    }

    [Fact]
    public void AtomicFieldKeepsRemoteLiteralFormattingWithoutItsIdentity()
    {
        var source = new Paragraph { MarkFormatting = Mark };
        source.Runs.Add(new Run("A", Literal)
        { StyleId = "RemoteStyle", HyperlinkAnchor = "remote" });
        var field = Run.ComplexFieldRun(" PAGE ", "23");
        source.Runs.Add(field);

        var typed = StoryParagraphRunEditPlanner.TypingRun(source, 3, "X");

        typed.Formatting.Should().BeSameAs(Literal);
        typed.StyleId.Should().BeNull();
        typed.HyperlinkAnchor.Should().BeNull();
        typed.ComplexField.Should().BeNull();
    }
}
