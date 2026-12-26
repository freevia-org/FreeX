using Avalonia;
using Avalonia.Input;
using FreeW.App.Avalonia.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

public sealed class FieldSelectionStoryTests
{
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task FieldCommandsUseTheSelectedHeaderOrNestedRange(bool nested, bool unlink)
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var document = TextDocument.CreateEmpty();
            document.Properties.Title = "New title";
            document.Properties.Subject = "New subject";
            var body = Run.ComplexFieldRun(" DOCPROPERTY Title ", "Body");
            document.Blocks.Clear();
            document.Blocks.Add(new Paragraph { Runs = { body } });
            var first = Run.ComplexFieldRun(" DOCPROPERTY Title ", "A");
            var second = Run.ComplexFieldRun(" DOCPROPERTY Subject ", "B");
            var third = Run.ComplexFieldRun(" DOCPROPERTY Title ", "C");
            var paragraph = new Paragraph
            {
                Runs = { first, new Run(" / "), second, new Run(" / "), third }
            };
            if (nested)
            {
                var outer = Table.Create(1, 1);
                var inner = Table.Create(1, 1);
                inner.Rows[0].Cells[0].Paragraphs.Clear();
                inner.Rows[0].Cells[0].Paragraphs.Add(paragraph);
                outer.Rows[0].Cells[0].NestedTables.Add(inner);
                document.Blocks.Add(outer);
            }
            else
            {
                var header = new HeaderFooter();
                header.Paragraphs.Add(paragraph);
                document.FinalSectionHeadersFooters.Header = header;
            }

            var view = new DocumentView();
            view.LoadDocument(document);
            view.Measure(new Size(816, 4000));
            if (nested)
            {
                var point = view.NestedCaretStopsForTest.Single(stop => stop.Text == "A / B / C" && stop.Offset == 0).Point;
                view.PlaceNestedCaretForTest(point).Should().BeTrue();
            }
            else
                view.PlaceCaretInHeaderFooter(footer: false);

            for (var index = 0; index < 5; index++)
                view.RaiseEvent(new KeyEventArgs
                {
                    RoutedEvent = InputElement.KeyDownEvent,
                    Key = Key.Right,
                    KeyModifiers = KeyModifiers.Shift
                });

            if (unlink)
            {
                view.UnlinkFieldAtCaret();
                first.ComplexField.Should().BeNull();
                second.ComplexField.Should().BeNull();
                third.ComplexField.Should().NotBeNull();
            }
            else
            {
                view.UpdateFieldAtCaret();
                first.Text.Should().Be("New title");
                second.Text.Should().Be("New subject");
                third.Text.Should().Be("C");
            }
            body.Text.Should().Be("Body");
        });
        ran.Should().BeTrue();
    }
}
