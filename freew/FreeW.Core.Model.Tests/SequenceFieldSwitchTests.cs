using FluentAssertions;

namespace FreeW.Core.Model.Tests;

public sealed class SequenceFieldSwitchTests
{
    [Fact]
    public void RepeatAfterHeadingReadsPreviousValueWithoutConsumingRestart()
    {
        var doc = TextDocument.CreateEmpty();
        doc.Blocks.Clear();
        Add(doc, "SEQ Figure \\r 8");
        doc.Blocks.Add(new Paragraph("Next chapter") { StyleId = "Heading1" });
        Add(doc, "SEQ figure \\c \\* ROMAN");
        Add(doc, "SEQ Figure \\s 1");
        Add(doc, "SEQ Figure \\n");

        ComplexFieldEngine.Recompute(doc, 2, 0).Should().Be("VIII");
        ComplexFieldEngine.Recompute(doc, 3, 0).Should().Be("1");
        ComplexFieldEngine.Recompute(doc, 4, 0).Should().Be("2");
    }

    [Fact]
    public void ExplicitResetTakesPrecedenceAndOtherNamesDoNotConsumeHeading()
    {
        var doc = TextDocument.CreateEmpty();
        doc.Blocks.Clear();
        Add(doc, "SEQ Figure");
        doc.Blocks.Add(new Paragraph("Chapter") { StyleId = "Heading1" });
        Add(doc, "SEQ Table");
        Add(doc, "SEQ Figure \\s 1 \\r 12");
        Add(doc, "SEQ Figure \\c \\* alphabetic");
        Add(doc, "SEQ Figure \\s 1");

        ComplexFieldEngine.Recompute(doc, 3, 0).Should().Be("12");
        ComplexFieldEngine.Recompute(doc, 4, 0).Should().Be("l");
        ComplexFieldEngine.Recompute(doc, 5, 0).Should().Be("13");
    }

    [Theory]
    [InlineData("SEQ Figure \\r")]
    [InlineData("SEQ Figure \\r invalid")]
    [InlineData("SEQ Figure \\s 10")]
    [InlineData("SEQ Figure \\s \\* ROMAN")]
    public void MalformedNumericSwitchKeepsCachedResult(string instruction)
    {
        var doc = TextDocument.CreateEmpty();
        doc.Blocks.Clear();
        Add(doc, instruction);
        Add(doc, "SEQ Figure");

        ComplexFieldEngine.Recompute(doc, 0, 0).Should().Be("cached");
        ComplexFieldEngine.Recompute(doc, 1, 0).Should().Be("1");
    }

    [Fact]
    public void LockedSequenceKeepsCachedTextAndMetadata()
    {
        var doc = TextDocument.CreateEmpty();
        doc.Blocks.Clear();
        var run = Add(doc, "SEQ Figure \\r 5");
        run.ComplexField = run.ComplexField!.WithLock(true);
        var original = run.ComplexField;
        Add(doc, "SEQ Figure");

        ComplexFieldEngine.Recompute(doc, 0, 0).Should().Be("cached");
        run.ComplexField.Should().BeSameAs(original);
        run.Text.Should().Be("cached");
        ComplexFieldEngine.Recompute(doc, 1, 0).Should().Be("6");
    }

    private static Run Add(TextDocument doc, string instruction)
    {
        var run = Run.ComplexFieldRun(instruction, "cached");
        doc.Blocks.Add(new Paragraph { Runs = { run } });
        return run;
    }
}
