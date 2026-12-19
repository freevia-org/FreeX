using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using FreeW.App.Presentation.Ribbon;

namespace FreeW.App.Avalonia;

internal static class MailMergeEmlProgressDialog
{
    public static async Task<MailMergeEmlExportResult> RunAsync(Window owner, MailMergeEmlExportRequest request)
    {
        using var cancellation = new CancellationTokenSource();
        var dialog = new Window { Title = UiText.Get("MailMerge_DraftExport_Title"), Width = 340, SizeToContent = SizeToContent.Height,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, CanResize = false, ShowInTaskbar = false };
        var cancel = new Button { Content = UiText.Cancel, MinWidth = 80, Margin = new Thickness(0, 12, 0, 0), HorizontalAlignment = HorizontalAlignment.Right };
        dialog.Content = new StackPanel { Margin = new Thickness(16), Children = { new TextBlock { Text = UiText.Get("MailMerge_DraftExport_Progress") }, cancel } };
        MailMergeEmlExportResult? result = null;
        var finished = false;
        cancel.Click += (_, _) => { cancellation.Cancel(); cancel.IsEnabled = false; };
        dialog.Closing += (_, e) =>
        {
            if (!finished) { e.Cancel = true; cancellation.Cancel(); cancel.IsEnabled = false; }
        };
        dialog.Opened += async (_, _) =>
        {
            try { result = await request.ExecuteAsync(cancellation.Token); }
            catch (Exception ex) { result = new([], [UiText.Format("MailMerge_DraftExport_FailedFormat", ex.Message)], []); }
            finally { finished = true; dialog.Close(); }
        };
        await dialog.ShowDialog(owner);
        return result ?? new([], [UiText.Get("MailMerge_DraftExport_DidNotStart")], []);
    }
}
