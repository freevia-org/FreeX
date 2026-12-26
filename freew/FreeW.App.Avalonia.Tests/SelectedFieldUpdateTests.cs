using Avalonia;
using Avalonia.Input;
using FreeW.App.Avalonia.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

public sealed class SelectedFieldUpdateTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task UpdateCurrentFieldDoesNotRefreshUnselectedFields(bool select)
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var document = TextDocument.CreateEmpty();
            document.Properties.Title = "New title";
            document.Properties.Subject = "New subject";
            var body = Run.TitleField("Body");
            document.Blocks.Clear();
            document.Blocks.Add(new Paragraph { Runs = { new Run("Plain text") } });
            document.Blocks.Add(new Paragraph { Runs = { body } });
            var first = Run.TitleField("A");
            var second = Run.SubjectField("B");
            var third = Run.TitleField("C");
            var header = new HeaderFooter();
            header.Paragraphs.Add(new Paragraph
            {
                Runs = { first, new Run(" / "), second, new Run(" / "), third }
            });
            document.FinalSectionHeadersFooters.Header = header;
            var view = new DocumentView();
            view.LoadDocument(document);
            view.Measure(new Size(816, 4000));

            view.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Right,
                KeyModifiers = KeyModifiers.Shift });
            view.UpdateFieldAtCaret();
            body.Text.Should().Be("Body");

            view.PlaceCaretInHeaderFooter(footer: false);
            if (select)
                for (var index = 0; index < 5; index++)
                    view.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Right,
                        KeyModifiers = KeyModifiers.Shift });
            view.UpdateFieldAtCaret();

            first.Text.Should().Be("New title");
            second.Text.Should().Be(select ? "New subject" : "B");
            third.Text.Should().Be("C");
            body.Text.Should().Be("Body");
        });
        ran.Should().BeTrue();
    }
}
