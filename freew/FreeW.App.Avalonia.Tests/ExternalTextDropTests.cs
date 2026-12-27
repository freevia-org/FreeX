using Avalonia;
using FreeW.App.Avalonia.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

public sealed class ExternalTextDropTests
{
    [Fact]
    public async Task Drop_inserts_at_hit_position_and_can_be_undone()
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            var paragraph = new Paragraph("abcd");
            document.Blocks.Add(paragraph);
            var view = new DocumentView();
            view.LoadDocument(document);
            view.Measure(new Size(816, 2000));
            view.MoveCaretToBlockForTest(0, 2);
            var caret = view.CaretRectForTest!.Value;
            view.MoveCaretToBlockForTest(0, 0);
            view.TryDropText(new Point(caret.X, caret.Y + caret.Height / 2), "XY").Should().BeTrue();
            paragraph.PlainText.Should().Be("abXYcd");
            view.Undo();
            paragraph.PlainText.Should().Be("abcd");
        });
        ran.Should().BeTrue();
    }

    [Fact]
    public async Task Empty_drop_does_not_change_document()
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var view = new DocumentView();
            var document = TextDocument.CreateEmpty();
            view.LoadDocument(document);
            view.TryDropText(new Point(0, 0), "").Should().BeFalse();
        });
        ran.Should().BeTrue();
    }
}
