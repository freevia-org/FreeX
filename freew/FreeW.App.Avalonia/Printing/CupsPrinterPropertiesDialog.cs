using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Free.Shared.AppServices.Printing;
using Free.Shared.Shell.Avalonia;

namespace FreeW.App.Avalonia.Printing;

internal static class CupsPrinterPropertiesDialog
{
    public static async Task<PrinterOptionSelection?> ShowAsync(
        Window owner, string printerName, PrinterOptionsResult result, PrinterOptionSelection? saved)
    {
        var dialog = new Window
        {
            Title = UiText.Get("PrintProperties_Button"),
            Width = 400,
            SizeToContent = SizeToContent.Height,
            CanResize = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner
        };
        var editors = new List<(PrinterOptionDefinition Option, ComboBox Selector)>();
        var fields = new StackPanel { Spacing = 10 };
        if (result.Status == PrinterOptionsStatus.Available)
        {
            foreach (var option in result.Options.Where(o => o.Choices.Count > 0))
            {
                var defaultChoice = option.Choices.FirstOrDefault(c => c.Value == option.DefaultValue);
                var defaultLabel = defaultChoice is null
                    ? UiText.Get("PrintProperties_Default")
                    : UiText.Format("PrintProperties_DefaultWithValue", defaultChoice.Label);
                var selector = new ComboBox
                {
                    ItemsSource = new[] { defaultLabel }.Concat(option.Choices.Select(c => c.Label)).ToArray(),
                    SelectedIndex = 0,
                    HorizontalAlignment = HorizontalAlignment.Stretch
                };
                if (saved?.Values.TryGetValue(option.Key, out var value) == true)
                {
                    for (var i = 0; i < option.Choices.Count; i++)
                        if (option.Choices[i].Value == value) selector.SelectedIndex = i + 1;
                }
                AutomationProperties.SetName(selector, option.Label);
                editors.Add((option, selector));
                fields.Children.Add(new StackPanel
                {
                    Spacing = 4,
                    Children = { new TextBlock { Text = option.Label, TextWrapping = TextWrapping.Wrap }, selector }
                });
            }
        }

        var ok = new Button { Content = UiText.Get("Common_OkText"), IsDefault = true, MinWidth = 72 };
        ok.Click += (_, _) =>
        {
            var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var (option, selector) in editors)
                if (selector.SelectedIndex > 0)
                    values[option.Key] = option.Choices[selector.SelectedIndex - 1].Value;
            dialog.Close(new PrinterOptionSelection(printerName, values));
        };
        var cancel = new Button { Content = UiText.Get("Common_CancelText"), IsCancel = true, MinWidth = 72 };
        cancel.Click += (_, _) => dialog.Close();
        var content = new StackPanel
        {
            Margin = new Thickness(16), Spacing = 12,
            Children = { new TextBlock { Text = printerName, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap } }
        };
        if (editors.Count > 0)
            content.Children.Add(new ScrollViewer { Content = fields, MaxHeight = 360 });
        else
        {
            var status = new TextBlock
            {
                Text = UiText.Get(result.Status is PrinterOptionsStatus.Available or PrinterOptionsStatus.NoOptions
                    ? "PrintProperties_Empty" : "PrintProperties_Unavailable"),
                TextWrapping = TextWrapping.Wrap
            };
            if (!string.IsNullOrWhiteSpace(result.Message)) ToolTip.SetTip(status, result.Message);
            content.Children.Add(status);
        }
        content.Children.Add(new StackPanel
        {
            Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right,
            Spacing = 8, Children = { ok, cancel }
        });
        dialog.Content = content;
        return await dialog.ShowDialog<PrinterOptionSelection?>(owner);
    }
}
