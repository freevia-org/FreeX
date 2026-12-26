using System.IO;
using Avalonia;
using Avalonia.Input;
using FreeW.App.Avalonia.Editing;
using FreeW.Core.IO;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

public sealed class FieldCommandSelectionTests
{
    [Fact]
    public async Task LockAndUnlinkRespectMixedHeaderSelection()
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var document = TextDocument.CreateEmpty();
            document.Properties.Title = "Title";
            var simple = Run.TitleField("A");
            var complex = Run.ComplexFieldRun(" DOCPROPERTY Title ", "B");
            var reference = Run.CrossReferenceFieldRun(
                new CrossReferenceField(CrossRefFieldKind.Ref, "_Ref1", CrossRefInsertAs.Text, true), "C");
            var unselected = Run.SubjectField("D");
            var header = new HeaderFooter();
            header.Paragraphs.Add(new Paragraph
            {
                Runs = { simple, new Run(" / "), complex, new Run(" / "), reference, new Run(" / "), unselected }
            });
            document.FinalSectionHeadersFooters.Header = header;
            var view = new DocumentView();
            view.LoadDocument(document);
            view.Measure(new Size(816, 4000));
            view.PlaceCaretInHeaderFooter(footer: false);
            for (var index = 0; index < 9; index++)
                view.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Right,
                    KeyModifiers = KeyModifiers.Shift });

            view.SetFieldLockAtCaret(true);
            simple.FieldLocked.Should().BeTrue();
            complex.ComplexField!.IsLocked.Should().BeTrue();
            reference.FieldLocked.Should().BeTrue();
            unselected.FieldLocked.Should().BeFalse();

            using var stream = new MemoryStream();
            DocxWriter.Write(document, stream);
            stream.Position = 0;
            var reopened = DocxReader.Read(stream);
            reopened.FinalSectionHeadersFooters.Header!.Paragraphs[0].Runs
                .Single(run => run.CrossReference is not null).FieldLocked.Should().BeTrue();

            view.SetFieldLockAtCaret(false);
            view.UnlinkFieldAtCaret();
            simple.FieldKind.Should().Be(RunFieldKind.None);
            complex.ComplexField.Should().BeNull();
            reference.CrossReference.Should().BeNull();
            unselected.FieldKind.Should().Be(RunFieldKind.Subject);
        });
        ran.Should().BeTrue();
    }
}
