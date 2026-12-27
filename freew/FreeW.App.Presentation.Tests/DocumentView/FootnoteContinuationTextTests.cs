using FreeW.App.Presentation.DocumentView;
using FreeW.Core.Model;

namespace FreeW.App.Presentation.Tests.DocumentView;

public sealed class FootnoteContinuationTextTests
{
    [Theory]
    [InlineData(50, 2)]
    [InlineData(60, 1)]
    public void InterNoteSpacing_ConsumesBandOnlyBetweenNotesOnTheSamePage(double firstBand, int pageCount)
    {
        var document = new TextDocument();
        document.Footnotes[1] = new Footnote(1, "First");
        document.Footnotes[2] = new Footnote(2, "Second");

        var plan = DocumentNoteRegionPlanner.BuildFootnoteContinuation(
            document, [1, 2], 1, 480, firstBand, 60,
            measureFragment: _ => 16, interNoteSpacingDip: 15);

        plan.Pages.Should().HaveCount(pageCount);
        plan.Pages.SelectMany(page => page.Fragments).Select(fragment => fragment.NoteId)
            .Should().Equal(1, 2);
        plan.Pages[0].EstimatedHeightDip.Should().Be(pageCount == 1 ? 55 : 24);
        if (pageCount == 2)
            plan.Pages[1].EstimatedHeightDip.Should().Be(16);
    }

    [Theory]
    [InlineData(23, 23, 2)]
    [InlineData(80, 80, 1)]
    public void Continuations_KeepTerminalEmptyParagraph(double firstHeight, double nextHeight, int pageCount)
    {
        var document = new TextDocument();
        var note = new Footnote(1);
        note.Content.Add(new Paragraph("Text"));
        note.Content.Add(new Paragraph());
        document.Footnotes[1] = note;

        var plan = DocumentNoteRegionPlanner.BuildFootnoteContinuation(document, [1], 1, 480, firstHeight, nextHeight);
        var fragments = plan.Pages.SelectMany(page => page.Fragments).ToArray();
        plan.Pages.Should().HaveCount(pageCount);
        string.Concat(fragments.Select(fragment => fragment.Text + fragment.BoundarySeparator)).Should().Be("Text\n");
        fragments[^1].EndsNote.Should().BeTrue();
        if (pageCount == 2)
        {
            fragments[0].EndsNote.Should().BeFalse();
            fragments[1].Text.Should().BeEmpty();
            fragments[1].SourceOffset.Should().Be(5);
        }
        else
            fragments[0].Text.Should().Be("Text\n");
    }

    [Fact]
    public void MeasuredBands_BreakAtWordsUsingGlyphWidths()
    {
        var document = new TextDocument();
        const string source = "WWWW iiiii WWWW";
        document.Footnotes[1] = new Footnote(1, source);
        var plan = DocumentNoteRegionPlanner.BuildFootnoteContinuation(
            document, [1], 1, 60, 23, 23,
            measureText: (_, text) => text.Sum(ch => ch == 'W' ? 12.0 : ch == ' ' ? 3.0 : 2.0));
        var fragments = plan.Pages.SelectMany(p => p.Fragments).ToArray();
        fragments.Select(f => f.Text).Should().Equal("WWWW", "iiiii", "WWWW");
        string.Concat(fragments.Select(f => f.Text + f.BoundarySeparator)).Should().Be(source);
    }

    [Fact]
    public void MeasuredBands_KeepCombiningSequencesTogether()
    {
        var document = new TextDocument();
        const string source = "a\u0301b\u0301c\u0301";
        document.Footnotes[1] = new Footnote(1, source);
        var plan = DocumentNoteRegionPlanner.BuildFootnoteContinuation(
            document, [1], 1, 1, 23, 23, measureText: (_, text) => text.Length);
        var fragments = plan.Pages.SelectMany(p => p.Fragments).ToArray();
        fragments.Select(f => f.Text).Should().Equal("a\u0301", "b\u0301", "c\u0301");
    }

    [Theory]
    [InlineData("AB\u6F22\u5B57\u8A9E", 3, "AB\u6F22|\u5B57\u8A9E")]
    [InlineData("\u6F22\u5B57\u3001\u8A9E", 2, "\u6F22|\u5B57\u3001|\u8A9E")]
    public void MeasuredBands_WrapCjkWithoutStrandingClosingPunctuation(
        string source, double width, string expected)
    {
        var document = new TextDocument();
        document.Footnotes[1] = new Footnote(1, source);
        var plan = DocumentNoteRegionPlanner.BuildFootnoteContinuation(
            document, [1], 1, width, 23, 23, measureText: (_, text) => text.Length);
        var fragments = plan.Pages.SelectMany(page => page.Fragments).ToArray();

        fragments.Select(fragment => fragment.Text).Should().Equal(expected.Split('|'));
        string.Concat(fragments.Select(fragment => fragment.Text + fragment.BoundarySeparator)).Should().Be(source);
    }

    [Fact]
    public void Continuations_PreserveParagraphsWhitespaceAndSourceOffsets()
    {
        var document = new TextDocument();
        var note = new Footnote(1);
        note.Content.Add(new Paragraph("First  paragraph with\ttabs and several words."));
        note.Content.Add(new Paragraph("Second paragraph with more words and  spaces."));
        document.Footnotes[1] = note;
        var source = "First  paragraph with\ttabs and several words.\nSecond paragraph with more words and  spaces.";

        var plan = DocumentNoteRegionPlanner.BuildFootnoteContinuation(document, [1], 1, 192, 36, 30);
        var fragments = plan.Pages.SelectMany(page => page.Fragments).ToArray();
        fragments.Length.Should().BeGreaterThan(1);
        foreach (var fragment in fragments)
            source.Substring(fragment.SourceOffset, fragment.Text.Length).Should().Be(fragment.Text);
        string.Concat(fragments.Select(fragment => fragment.Text + fragment.BoundarySeparator)).Should().Be(source);
        fragments.Should().Contain(fragment => fragment.Text.Contains("  "));
        fragments[^1].EndsNote.Should().BeTrue();
    }

    [Fact]
    public void SequentialBands_SplitLongUnbrokenTextWithoutDroppingSurrogates()
    {
        var document = new TextDocument();
        var source = new string('x', 27) + "\U0001F642" + new string('y', 50);
        document.Footnotes[1] = new Footnote(1, source);
        var pages = Enumerable.Range(1, 10)
            .Select(page => ((IReadOnlyList<int>)(page == 1 ? new[] { 1 } : Array.Empty<int>()), 23.0, page))
            .ToArray();
        var fragments = DocumentNoteRegionPlanner.BuildSequentialFootnoteBands(document, pages, 192)
            .SelectMany(page => page.Fragments).ToArray();

        string.Concat(fragments.Select(fragment => fragment.Text)).Should().Be(source);
        fragments[^1].EndsNote.Should().BeTrue();
        foreach (var fragment in fragments)
            source.Substring(fragment.SourceOffset, fragment.Text.Length).Should().Be(fragment.Text);
    }

    [Fact]
    public void SequentialBands_ReflowContinuationAtEachPagesWidth()
    {
        var document = new TextDocument();
        const string source = "aaaa bbbb cccc dddd eeee ffff gggg hhhh";
        document.Footnotes[1] = new Footnote(1, source);
        var pages = new (IReadOnlyList<int> FootnoteIds, double BandHeightDip, int PageNumber, double ContentWidthDip)[]
        {
            ([1], 23, 1, 6),
            ([], 23, 2, 24),
            ([], 80, 3, 24)
        };

        var bands = DocumentNoteRegionPlanner.BuildSequentialFootnoteBands(document, pages, (_, text) => text.Length);
        bands[0].Fragments.Single().Text.Should().Be("aaaa");
        bands[1].SeparatorKind.Should().Be(DocumentFootnoteSeparatorKind.Continuation);
        bands[1].Fragments.Single().Text.Should().Be("bbbb cccc dddd eeee");
        var fragments = bands.SelectMany(band => band.Fragments).ToArray();
        string.Concat(fragments.Select(fragment => fragment.Text + fragment.BoundarySeparator)).Should().Be(source);
        fragments[^1].EndsNote.Should().BeTrue();
    }
}
