using System.Threading;
using Avalonia.Headless;
using Avalonia.Input;
using FreeW.App.Avalonia.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

public sealed class DocumentViewTypingUndoTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(FreeWHeadlessApp).Assembly);

    [Fact]
    public async Task Adjacent_typing_is_one_undo_and_redo()
    {
        await Session.Dispatch(() =>
        {
            var view = NewView("hello world");
            view.SetBodySelectionForTest(0, 0, 0, 5);
            Type(view, "G", "a", "m", "m", "a");
            Assert.Equal("Gamma world", view.Document.PlainText);
            view.Undo();
            Assert.Equal("hello world", view.Document.PlainText);
            view.Redo();
            Assert.Equal("Gamma world", view.Document.PlainText);
        }, CancellationToken.None);
    }

    [Fact]
    public async Task Explicit_boundary_preserves_previous_undo_step()
    {
        await Session.Dispatch(() =>
        {
            var view = NewView("");
            Type(view, "a", "b");
            view.EndTypingUndoGroup();
            Type(view, "c", "d");
            view.Undo();
            Assert.Equal("ab", view.Document.PlainText);
            view.Undo();
            Assert.Equal("", view.Document.PlainText);
        }, CancellationToken.None);
    }

    private static DocumentView NewView(string text)
    {
        var document = TextDocument.CreateEmpty();
        document.Blocks.Clear();
        document.Blocks.Add(new Paragraph(text));
        var view = new DocumentView { AutoCorrectEnabled = false };
        view.LoadDocument(document);
        return view;
    }

    private static void Type(DocumentView view, params string[] characters)
    {
        foreach (var character in characters)
            view.RaiseEvent(new TextInputEventArgs { RoutedEvent = InputElement.TextInputEvent, Text = character });
    }
}
