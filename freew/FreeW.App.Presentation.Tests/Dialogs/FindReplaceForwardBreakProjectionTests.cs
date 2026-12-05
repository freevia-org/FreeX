using System.Text.Json;
using FreeW.App.Presentation.Dialogs;
using FreeW.Core.Model;

namespace FreeW.App.Presentation.Tests.Dialogs;

public sealed class FindReplaceForwardBreakProjectionTests
{
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void ForwardManualBreakAndFollowingTextShareTheCanonicalProjection(bool column, bool includeLiteral)
    {
        var paragraph = new Paragraph("A"); var marker = column ? Run.ColumnBreak() : Run.PageBreak();
        paragraph.Runs.Add(marker); paragraph.Runs.Add(new Run("TOKEN"));
        var document = new TextDocument { Header = HeaderFooter.FromOrderedBlocks([paragraph]) };
        var code = column ? "^n" : "^m"; var request = new FindReplaceSearchRequest(code + (includeLiteral ? "TOKEN" : ""), new());
        var before = JsonSerializer.Serialize(paragraph);
        var match = FindReplaceStoryPlanner.FindNext(document, request);
        match.Should().NotBeNull(); match!.Start.Should().Be(1); match.Length.Should().Be(includeLiteral ? 6 : 1);
        match.MatchedText.Should().Be((column ? "\u000E" : "\f") + (includeLiteral ? "TOKEN" : ""));
        FindReplaceStoryPlanner.IsCurrent(document, request, match).Should().BeTrue();
        FindReplaceStoryPlanner.FindPrevious(document, new(code, new()), match.Beginning).Should().BeNull();
        paragraph.Runs[1].Should().BeSameAs(marker); paragraph.PlainText.Should().Be("ATOKEN");
        JsonSerializer.Serialize(paragraph).Should().Be(before);
    }
}
