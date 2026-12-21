using FreeW.App.Presentation.DocumentView;
using FreeW.Core.Model;

namespace FreeW.App.Presentation.Tests.DocumentView;

public sealed class FootnoteContinuationTextTests
{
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
}
