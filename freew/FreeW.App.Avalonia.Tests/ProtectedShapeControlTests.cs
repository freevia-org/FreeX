using Avalonia;
using Avalonia.Headless;
using Avalonia.Input;
using FreeW.App.Avalonia.Editing;
using FreeW.Core.Model;
using System.Threading;

namespace FreeW.App.Avalonia.Tests;

public sealed class ProtectedShapeControlTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(FreeWHeadlessApp).Assembly);

    [Fact]
    public async Task Forms_protection_edits_only_selected_text_box_controls()
        => await Session.Dispatch(() =>
        {
            var paragraph = new Paragraph();
            paragraph.Runs.Add(new Run("Name: "));
            paragraph.Runs.Add(Run.PlainTextControl("Ann"));
            paragraph.Runs.Add(Run.PlainTextControl("Bob"));
            paragraph.Runs.Add(new Run(" suffix"));
            var shape = new Shape(ShapeKind.TextBox, 120, 60)
            {
                Placement = new FloatingPlacement { Wrapping = ImageWrapping.Square }
            };
            shape.TextParagraphs.Add(paragraph);
            var document = TextDocument.CreateEmpty();
            var owner = (Paragraph)document.Blocks[0];
            owner.Runs.Add(new Run(string.Empty) { Shape = shape });
            var view = new DocumentView();
            view.LoadDocument(document);
            view.SetProtection(ProtectionMode.FillingForms);
            view.Measure(new Size(816, 4000));
            view.SelectFloating(0, owner.Runs.Count - 1);
            view.EnterSelectedShapeTextEditing().Should().BeTrue();
            view.InsertText("Alice");
            shape.TextParagraphs[0].PlainText.Should().Be("Name: AliceBob suffix");
            view.SimulateKeyForTest(Key.Tab);
            view.InsertText("Ben");
            shape.TextParagraphs[0].PlainText.Should().Be("Name: AliceBen suffix");
            view.BackspaceForTest();
            shape.TextParagraphs[0].PlainText.Should().Be("Name: AliceBe suffix");
            view.Undo();
            shape.TextParagraphs[0].PlainText.Should().Be("Name: AliceBen suffix");
            view.SimulateKeyForTest(Key.Home);
            view.SimulateKeyForTest(Key.Left);
            view.SimulateKeyForTest(Key.Left);
            view.InsertText("BAD");
            shape.TextParagraphs[0].PlainText.Should().Be("Name: AliceBen suffix");
        }, CancellationToken.None);
}
