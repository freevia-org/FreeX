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
