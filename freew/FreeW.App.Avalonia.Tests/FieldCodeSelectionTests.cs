using Avalonia;
using Avalonia.Input;
using FreeW.App.Avalonia.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

public sealed class FieldCodeSelectionTests
{
    [Fact]
    public async Task ToggleCodesAppliesToAllSelectedSimpleAndComplexFields()
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var document = TextDocument.CreateEmpty();
            var simple = Run.TitleField("A");
            var complex = Run.ComplexFieldRun(" DOCPROPERTY Title ", "B");
            var unselected = Run.SubjectField("C");
            var header = new HeaderFooter();
            header.Paragraphs.Add(new Paragraph
            {
                Runs = { simple, new Run(" / "), complex, new Run(" / "), unselected }
            });
            document.FinalSectionHeadersFooters.Header = header;
            var view = new DocumentView();
            view.LoadDocument(document);
            view.Measure(new Size(816, 4000));
            view.PlaceCaretInHeaderFooter(footer: false);
            for (var index = 0; index < 5; index++)
                view.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Right,
                    KeyModifiers = KeyModifiers.Shift });

            view.ToggleFieldCodeAtCaret();
            simple.FieldCodeVisible.Should().BeTrue();
            complex.ComplexField!.ShowCode.Should().BeTrue();
            unselected.FieldCodeVisible.Should().BeFalse();

            view.ToggleFieldCodeAtCaret();
            simple.FieldCodeVisible.Should().BeFalse();
            complex.ComplexField!.ShowCode.Should().BeFalse();
        });
        ran.Should().BeTrue();
    }
}
