using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using FreeW.App.Avalonia.Editing;
using FreeW.Core.Model;
using System.Threading;

namespace FreeW.App.Avalonia.Tests;

public sealed class ContentControlKeyboardActivationTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(FreeWHeadlessApp).Assembly);

    [Fact]
    public async Task Space_toggles_the_shape_control_without_touching_the_body_control()
        => await Session.Dispatch(() =>
        {
            var doc = TextDocument.CreateEmpty();
            doc.Blocks.Clear();
            var body = new Paragraph { Runs = { Run.CheckBoxControl(@checked: false, tag: "Body") } };
            doc.Blocks.Add(body);
            var shape = new Shape(ShapeKind.TextBox, 200, 100)
            {
                Placement = new FloatingPlacement { Wrapping = ImageWrapping.InFront }
            };
            shape.TextParagraphs.Add(new Paragraph
            {
                Runs = { Run.CheckBoxControl(@checked: false, tag: "Shape") }
            });
            doc.Blocks.Add(new Paragraph { Runs = { new Run("") { Shape = shape } } });
            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(816, 4000));
            view.MoveCaretToBlockForTest(0, 0);
            view.SelectFloating(1, 0);
            view.EnterSelectedShapeTextEditing().Should().BeTrue();
            view.SetShapeParagraphSelectionForTest(0, 0, 0, 0);
            view.SimulateTextInputForTest(" ");

            body.Runs[0].Control!.Checked.Should().BeFalse();
            var currentShape = ((Paragraph)doc.Blocks[1]).Runs[0].Shape!;
            currentShape.TextParagraphs[0].Runs[0].Control!.Checked.Should().BeTrue();
            view.Undo();
            ((Paragraph)doc.Blocks[1]).Runs[0].Shape!.TextParagraphs[0].Runs[0].Control!.Checked.Should().BeFalse();
        }, CancellationToken.None);

    [Fact]
    public async Task F4_opens_the_shape_dropdown_without_operating_on_the_body_control()
        => await Session.Dispatch(() =>
        {
            var doc = TextDocument.CreateEmpty();
            doc.Blocks.Clear();
            var choices = new[] { new ContentControlListItem("Red", "R"), new ContentControlListItem("Green", "G") };
            var body = new Paragraph { Runs = { Run.DropDownListControl(choices, tag: "Body") } };
            doc.Blocks.Add(body);
            var shape = new Shape(ShapeKind.TextBox, 200, 100)
            {
                Placement = new FloatingPlacement { Wrapping = ImageWrapping.InFront }
            };
            shape.TextParagraphs.Add(new Paragraph { Runs = { Run.DropDownListControl(choices, tag: "Shape") } });
            doc.Blocks.Add(new Paragraph { Runs = { new Run("") { Shape = shape } } });
            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(816, 4000));
            view.MoveCaretToBlockForTest(0, 0);
            view.SelectFloating(1, 0);
            view.EnterSelectedShapeTextEditing().Should().BeTrue();
            view.SetShapeParagraphSelectionForTest(0, 0, 0, 0);
            view.SimulateKeyForTest(Key.F4);
            var menu = view.ActiveContextMenuForTests.Should().NotBeNull().And.Subject.As<ContextMenu>();
            var green = menu.Items.OfType<MenuItem>().Single(item => item.Header?.ToString() == "Green");
            green.RaiseEvent(new global::Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent));
            body.Runs[0].Text.Should().Be("Red");
            ((Paragraph)doc.Blocks[1]).Runs[0].Shape!.TextParagraphs[0].Runs[0].Text.Should().Be("Green");
        }, CancellationToken.None);

    [Fact]
    public async Task Space_toggles_a_protected_table_checkbox_and_undo_restores_it()
        => await Session.Dispatch(() =>
        {
            var (view, paragraph) = BuildTable(Run.CheckBoxControl(@checked: false, tag: "Approved"));
            view.PlaceCaretInCell(0, 0, 0, 0, 0);
            view.SimulateKeyForTest(Key.Tab);
            view.SimulateTextInputForTest(" ");
            paragraph.Runs[0].Control!.Checked.Should().BeTrue();
            view.Undo();
            paragraph.Runs[0].Control!.Checked.Should().BeFalse();
        }, CancellationToken.None);

    [Fact]
    public async Task F4_opens_the_selected_protected_table_dropdown()
        => await Session.Dispatch(() =>
        {
            var (view, paragraph) = BuildTable(Run.DropDownListControl(
                [new ContentControlListItem("Red", "R"), new ContentControlListItem("Green", "G")], tag: "Colour"));
            view.PlaceCaretInCell(0, 0, 0, 0, 0);
            view.SimulateKeyForTest(Key.Tab);
            view.SimulateKeyForTest(Key.F4);
            var menu = view.ActiveContextMenuForTests.Should().NotBeNull().And.Subject.As<ContextMenu>();
            var green = menu.Items.OfType<MenuItem>().Single(item => item.Header?.ToString() == "Green");
            green.RaiseEvent(new global::Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent));
            paragraph.Runs[0].Text.Should().Be("Green");
            view.Undo();
            paragraph.Runs[0].Text.Should().Be("Red");
        }, CancellationToken.None);

    private static (DocumentView, Paragraph) BuildTable(Run control)
    {
        var paragraph = new Paragraph();
        paragraph.Runs.Add(control);
        var cell = new TableCell();
        cell.Paragraphs.Clear();
        cell.Paragraphs.Add(paragraph);
        var row = new TableRow();
        row.Cells.Add(cell);
        var table = new Table();
        table.Rows.Add(row);
        var doc = TextDocument.CreateEmpty();
        doc.Blocks.Clear();
        doc.Blocks.Add(table);
        var view = new DocumentView();
        view.LoadDocument(doc);
        view.SetProtection(ProtectionMode.FillingForms);
        view.Measure(new Size(816, 4000));
        return (view, paragraph);
    }
}
