using System.Windows;
using System.Windows.Controls;
using FreeW.App.Presentation.Ribbon;

namespace FreeW.App.Host;

internal static class MailMergeEmlProgressDialog
{
    public static MailMergeEmlExportResult Run(Window? owner, MailMergeEmlExportRequest request)
    {
        using var cancellation = new CancellationTokenSource();
        var dialog = new Window { Title = UiText.Get("MailMerge_DraftExport_Title"), Width = 340, SizeToContent = SizeToContent.Height,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false };
        if (owner is not null) dialog.Owner = owner;
        var cancel = new Button { Content = UiText.Cancel, MinWidth = 80, Margin = new Thickness(0, 12, 0, 0), HorizontalAlignment = HorizontalAlignment.Right };
        var panel = new StackPanel { Margin = new Thickness(16) };
        panel.Children.Add(new TextBlock { Text = UiText.Get("MailMerge_DraftExport_Progress") });
        panel.Children.Add(cancel);
        dialog.Content = panel;
        MailMergeEmlExportResult? result = null;
        var finished = false;
        cancel.Click += (_, _) => { cancellation.Cancel(); cancel.IsEnabled = false; };
        dialog.Closing += (_, e) =>
        {
            if (!finished) { e.Cancel = true; cancellation.Cancel(); cancel.IsEnabled = false; }
        };
        dialog.ContentRendered += async (_, _) =>
        {
            try { result = await request.ExecuteAsync(cancellation.Token); }
            catch (Exception ex) { result = new([], [UiText.Format("MailMerge_DraftExport_FailedFormat", ex.Message)], []); }
            finally { finished = true; dialog.Close(); }
        };
        dialog.ShowDialog();
        return result ?? new([], [UiText.Get("MailMerge_DraftExport_DidNotStart")], []);
    }
}
