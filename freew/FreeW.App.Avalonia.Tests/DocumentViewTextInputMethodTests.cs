using System.Threading;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Input.TextInput;
using FreeW.App.Avalonia.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

public sealed class DocumentViewTextInputMethodTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(FreeWHeadlessApp).Assembly);

    [Fact]
    public async Task Composition_does_not_change_document_until_committed()
    {
        await Session.Dispatch(() =>
        {
            var view = NewView("hello world");
            view.SetBodySelectionForTest(0, 6, 0, 11);
            var client = RequestClient(view);
            client.SupportsPreedit.Should().BeTrue();
            client.SupportsSurroundingText.Should().BeTrue();
            client.SurroundingText.Should().Be("hello world");
            client.Selection.Should().Be(new TextSelection(6, 11));

            client.SetPreeditText("\u65e5\u672c", 1);
            view.Document.PlainText.Should().Be("hello world");
            client.SetPreeditText(null);
            view.Document.PlainText.Should().Be("hello world");

            view.RaiseEvent(new TextInputEventArgs { RoutedEvent = InputElement.TextInputEvent, Text = "\u65e5\u672c" });
            view.Document.PlainText.Should().Be("hello \u65e5\u672c");
            view.Undo();
            view.Document.PlainText.Should().Be("hello world");
        }, CancellationToken.None);
    }

    [Fact]
    public async Task Selection_is_clamped_and_cannot_span_paragraphs()
    {
        await Session.Dispatch(() =>
        {
            var view = NewView("first");
            view.Document.Blocks.Add(new Paragraph("second"));
            var client = RequestClient(view);
            client.Selection = new TextSelection(99, -4);
            client.Selection.Should().Be(new TextSelection(5, 0));
            client.SurroundingText.Should().Be("first");

            view.SetBodySelectionForTest(0, 1, 1, 2);
            client.SupportsSurroundingText.Should().BeFalse();
            client.SurroundingText.Should().BeEmpty();
        }, CancellationToken.None);
    }

    private static DocumentView NewView(string text)
    {
        var document = TextDocument.CreateEmpty();
        document.Blocks.Clear();
        document.Blocks.Add(new Paragraph(text));
        var view = new DocumentView();
        view.LoadDocument(document);
        return view;
    }

    private static TextInputMethodClient RequestClient(DocumentView view)
    {
        var args = new TextInputMethodClientRequestedEventArgs
        {
            RoutedEvent = InputElement.TextInputMethodClientRequestedEvent
        };
        view.RaiseEvent(args);
        return args.Client ?? throw new InvalidOperationException("Text input client was not provided.");
    }
}
