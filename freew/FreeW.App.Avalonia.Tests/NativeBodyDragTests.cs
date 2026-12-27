using Avalonia;
using Avalonia.Input;
using FreeW.App.Avalonia.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

public sealed class NativeBodyDragTests
{
    [Theory]
    [InlineData(KeyModifiers.None, DragDropEffects.Copy | DragDropEffects.Move, DragDropEffects.Move)]
    [InlineData(KeyModifiers.Control, DragDropEffects.Copy | DragDropEffects.Move, DragDropEffects.Copy)]
    [InlineData(KeyModifiers.Meta, DragDropEffects.Move, DragDropEffects.None)]
    [InlineData(KeyModifiers.None, DragDropEffects.Copy, DragDropEffects.Copy)]
    public void Native_drag_feedback_advertises_only_the_chosen_effect(
        KeyModifiers modifiers, DragDropEffects allowed, DragDropEffects expected)
    {
        DocumentView.ChooseNativeDragEffect(modifiers, allowed).Should().Be(expected);
    }

    [Theory]
    [InlineData(KeyModifiers.None, DragDropEffects.Copy | DragDropEffects.Move, false)]
    [InlineData(KeyModifiers.Control, DragDropEffects.Copy | DragDropEffects.Move, true)]
    [InlineData(KeyModifiers.Meta, DragDropEffects.Copy | DragDropEffects.Move, true)]
    [InlineData(KeyModifiers.None, DragDropEffects.Copy, true)]
    public void Native_local_drop_honors_copy_modifiers(KeyModifiers modifiers, DragDropEffects effects, bool copy)
    {
        DocumentView.ShouldCopyNativeDrop(modifiers, effects).Should().Be(copy);
    }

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
