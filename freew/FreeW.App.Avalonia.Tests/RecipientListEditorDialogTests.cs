using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using FreeW.App.Avalonia;
using FreeW.App.Presentation.Ribbon;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

public sealed class RecipientListEditorDialogTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(FreeWHeadlessApp).Assembly);

    [Fact]
    public Task Grid_edits_survive_cancelled_save_and_are_returned_after_acceptance() => Session.Dispatch(() =>
    {
        var editor = new RecipientListEditorSession();
        var saves = 0;
        MergeData? accepted = null;
        var dialog = RecipientListEditorDialog.Create(editor,
            (_, _) => Task.FromResult(++saves > 1), data => accepted = data);
        dialog.Show();
        try
        {
            var cells = dialog.GetLogicalDescendants().OfType<TextBox>().ToArray();
            cells[0].Text = "Ada";
            var add = dialog.GetLogicalDescendants().OfType<Button>().Single(button =>
                AutomationProperties.GetAutomationId(button) == RecipientListEditorSession.NewEntryAutomationId);
            add.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            cells = dialog.GetLogicalDescendants().OfType<TextBox>().ToArray();
            cells[editor.Columns.Count].Text = "Grace";
            var ok = dialog.GetLogicalDescendants().OfType<Button>().Single(button => button.IsDefault);
            ok.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            dialog.IsVisible.Should().BeTrue();
            accepted.Should().BeNull();
            ok.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            accepted.Should().NotBeNull();
            accepted!.Count.Should().Be(2);
            accepted.Rows[0][editor.Columns[0]].Should().Be("Ada");
            accepted.Rows[1][editor.Columns[0]].Should().Be("Grace");
        }
        finally
        {
            if (dialog.IsVisible) dialog.Close();
        }
    }, CancellationToken.None);
}
