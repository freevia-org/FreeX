using Avalonia;
using FreeW.App.Avalonia.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

public sealed class NativeBodyDragTests
{
    [Fact]
    public async Task Native_move_requires_an_editable_selection_without_tracking()
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var doc = TextDocument.CreateEmpty();
            doc.Blocks.Clear();
            doc.Blocks.Add(new Paragraph("first"));
            doc.Blocks.Add(new Paragraph("second"));
            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(816, 2000));
            view.CanMoveNativeSelection().Should().BeFalse();
            view.SetBodySelectionForTest(0, 1, 1, 3);
            view.CanMoveNativeSelection().Should().BeTrue();
            view.ToggleTrackChanges();
            view.CanMoveNativeSelection().Should().BeFalse();
        });
        ran.Should().BeTrue();
    }
}
