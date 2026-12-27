using Avalonia;
using Avalonia.Input;
using Free.Shared.AppServices;
using Free.Shared.Shell.Avalonia;
using FreeW.App.Avalonia.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

public sealed class ExternalTextDropTests
{
    [Fact]
    public async Task Drop_capture_preserves_original_png_bytes_without_a_platform_bitmap()
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var png = Convert.FromBase64String(
                "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+/l2cAAAAASUVORK5CYII=");
            using var transfer = new DataTransfer();
            var item = new DataTransferItem();
            item.Set(AvaloniaPlatformClipboard.OriginalPngFormat, png);
            transfer.Add(item);
            var content = DocumentView.CaptureDropContent(transfer);
            content.Image.Should().NotBeNull();
            content.Image!.PngBytes.Should().Equal(png);
            content.Image.PngBytes.Should().NotBeSameAs(png);
        });
        ran.Should().BeTrue();
    }

    [Fact]
    public async Task Html_drop_preserves_formatting_and_undoes()
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            using var transfer = new DataTransfer();
            var item = new DataTransferItem();
            item.SetText("Bold");
            item.Set(AvaloniaPlatformClipboard.CreateStringFormat(
                new PlatformClipboardFormat("text/html", PlatformClipboardDataKind.Text)), "<p><b>Bold</b></p>");
            transfer.Add(item);
            var content = DocumentView.CaptureDropContent(transfer);
            var document = TextDocument.CreateEmpty();
            var view = new DocumentView();
            view.LoadDocument(document);
            view.Measure(new Size(816, 2000));
            view.MoveCaretToBlockForTest(0, 0);
            var caret = view.CaretRectForTest!.Value;
            view.TryDropContent(new Point(caret.X, caret.Y + caret.Height / 2), content).Should().BeTrue();
            document.Paragraphs.SelectMany(p => p.Runs).Any(r => r.Text == "Bold" && r.Formatting?.Bold == true)
                .Should().BeTrue();
            view.Undo();
            document.Paragraphs.Should().OnlyContain(p => p.PlainText.Length == 0);
        });
        ran.Should().BeTrue();
    }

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
