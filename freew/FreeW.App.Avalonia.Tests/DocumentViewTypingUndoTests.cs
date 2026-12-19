using Avalonia.Input;
using FreeW.App.Avalonia.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

public sealed class DocumentViewTypingUndoTests
{
    private static DocumentView CreateView()
    {
        var view = new DocumentView { AutoCorrectOptions = AutoCorrectOptions.AllOff };
        view.LoadDocument(TextDocument.CreateEmpty());
        return view;
    }

    [Fact]
    public async Task Consecutive_text_input_undoes_and_redoes_as_one_typing_action()
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var view = CreateView();
            view.SimulateTextInputForTest("abcdefghijklmnopqrstuvwxy");
            view.Document.PlainText.Should().Be("Abcdefghijklmnopqrstuvwxy");
            view.Undo();
            view.Document.PlainText.Should().BeEmpty();
            view.Redo();
            view.Document.PlainText.Should().Be("Abcdefghijklmnopqrstuvwxy");
        });
        ran.Should().BeTrue();
    }

    [Fact]
    public async Task Navigation_and_selection_replacement_separate_typing_groups()
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var view = CreateView();
            view.SimulateTextInputForTest("first");
            view.SimulateKeyForTest(Key.Left);
            view.SimulateKeyForTest(Key.Right);
            view.SimulateTextInputForTest("second");
            view.Undo();
            view.Document.PlainText.Should().Be("First");
            view.SetBodySelectionForTest(0, 0, 0, 5);
            view.SimulateTextInputForTest("X");
            view.SimulateTextInputForTest("Y");
            view.Undo();
            view.Document.PlainText.Should().Be("X");
            view.Undo();
            view.Document.PlainText.Should().Be("First");
        });
        ran.Should().BeTrue();
    }

    [Fact]
    public async Task Programmatic_insert_and_undo_do_not_join_later_typing()
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var view = CreateView();
            view.SimulateTextInputForTest("one");
            view.InsertText(" paste");
            view.SimulateTextInputForTest(" two");
            view.Undo();
            view.Document.PlainText.Should().Be("One paste");
            view.Undo();
            view.Document.PlainText.Should().Be("One");
            view.SimulateTextInputForTest("!");
            view.Undo();
            view.Document.PlainText.Should().Be("One");
        });
        ran.Should().BeTrue();
    }
}
