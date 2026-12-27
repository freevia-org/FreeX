using System.Reflection;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Input;
using FreeW.App.Host.Editing;
using FreeW.Core.Model;
using Xunit;
using WpfTable = System.Windows.Documents.Table;
using ModelTableCell = FreeW.Core.Model.TableCell;

namespace FreeW.App.Host.Tests;

public sealed class TableVerticalNavigationTests
{
    private static readonly MethodInfo OnPreviewKeyDownMethod =
        typeof(DocumentView).GetMethod("OnPreviewKeyDown", BindingFlags.Instance | BindingFlags.NonPublic)
        ?? throw new InvalidOperationException("DocumentView.OnPreviewKeyDown was not found.");

    private static bool InvokeVerticalKey(DocumentView view, Key key)
    {
        var source = PresentationSource.FromVisual(view)
            ?? throw new InvalidOperationException("A shown window is required to create a key event.");
        var args = new KeyEventArgs(Keyboard.PrimaryDevice, source, 0, key)
        {
            RoutedEvent = Keyboard.PreviewKeyDownEvent,
        };
        OnPreviewKeyDownMethod.Invoke(view, [args]);
        return args.Handled;
    }

    [StaFact]
    public void Down_arrow_moves_to_the_ordinary_sibling_cell_in_the_next_row()
    {
        var model = TextDocument.CreateEmpty();
        model.Blocks.Clear();
        var table = FreeW.Core.Model.Table.Create(2, 2);
        table.Rows[0].Cells[1] = new ModelTableCell("top");
        table.Rows[1].Cells[1] = new ModelTableCell("bottom");
        model.Blocks.Add(table);
        var view = new DocumentView();
        view.LoadModel(model);
        var window = new Window
        {
            WindowStyle = WindowStyle.None,
            ShowInTaskbar = false,
            Left = -10000,
            Top = -10000,
            Width = 500,
            Height = 400,
            Content = view,
        };

        try
        {
            window.Show();
            view.UpdateLayout();
            var renderedTable = view.Document.Blocks.OfType<WpfTable>().Single();
            var paragraph = renderedTable.RowGroups[0].Rows[0].Cells[1]
                .Blocks.OfType<System.Windows.Documents.Paragraph>().Single();
            view.CaretPosition = paragraph.ContentStart;
            view.Selection.Select(view.CaretPosition, view.CaretPosition);

            InvokeVerticalKey(view, Key.Down).Should().BeTrue();
            view.CaretTableCell()?.RowIndex.Should().Be(1);
            view.CaretTableCell()?.ColumnIndex.Should().Be(1);

            InvokeVerticalKey(view, Key.Up).Should().BeTrue();
            view.CaretTableCell()?.RowIndex.Should().Be(0);
            view.CaretTableCell()?.ColumnIndex.Should().Be(1);
        }
        finally
        {
            window.Close();
        }
    }
}
