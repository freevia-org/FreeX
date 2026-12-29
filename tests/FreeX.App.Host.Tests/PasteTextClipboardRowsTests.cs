using FluentAssertions;

namespace FreeX.App.Host.Tests;

public sealed class PasteTextClipboardRowsTests
{
    [Fact]
    public void TextOnlyPasteUsesPlainTextEvenWhenHtmlTableIsAvailable()
    {
        const string text = "A\tB\nC\tD";
        const string html = "<table><tr><td>HTML</td></tr></table>";

        var rows = MainWindow.ParseExternalClipboardRows(text, html, textOnly: true);

        rows.Should().HaveCount(2);
        rows[0].Should().Equal("A", "B");
        rows[1].Should().Equal("C", "D");
    }

    [Fact]
    public void NormalPasteStillUsesHtmlTableStructure()
    {
        const string html = "<table><tr><td>Line1<br>Line2</td><td>B</td></tr></table>";

        var rows = MainWindow.ParseExternalClipboardRows("Line1\nLine2\tB", html, textOnly: false);

        rows.Should().HaveCount(1);
        rows[0].Should().Equal("Line1\nLine2", "B");
    }
}
