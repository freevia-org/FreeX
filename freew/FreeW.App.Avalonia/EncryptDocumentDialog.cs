using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Media;
using Free.Shared.Shell.Avalonia;
using FreeW.App.Presentation.Backstage;
using FreeW.App.Presentation.Dialogs;

namespace FreeW.App.Avalonia;

internal sealed class EncryptDocumentDialog : FreeWDialogWindow
{
    private readonly TextBox _password = new() { PasswordChar = '*' };
    private readonly TextBox _confirmation = new() { PasswordChar = '*' };
    private readonly TextBlock _error = new() { Foreground = Brushes.Firebrick, TextWrapping = TextWrapping.Wrap, IsVisible = false };
    private readonly BackstageInfoSafetyText _text;

    public EncryptDocumentDecision? Result { get; private set; }

    public EncryptDocumentDialog(BackstageInfoSafetyText text)
    {
        _text = text ?? throw new ArgumentNullException(nameof(text));
        Title = text.EncryptDialogTitle;
        Width = 360;
        SizeToContent = SizeToContent.Height;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        CanResize = false;
        ShowInTaskbar = false;
        AutomationProperties.SetAutomationId(this, EncryptDocumentDialogPlanner.WindowAutomationId);
        AutomationProperties.SetAutomationId(_password, EncryptDocumentDialogPlanner.PasswordAutomationId);
        AutomationProperties.SetAutomationId(_confirmation, EncryptDocumentDialogPlanner.ConfirmationAutomationId);
        AutomationProperties.SetAutomationId(_error, EncryptDocumentDialogPlanner.ErrorAutomationId);
        var panel = new StackPanel { Margin = new Thickness(14), Spacing = 8 };
        panel.Children.Add(new TextBlock { Text = text.EncryptDialogPrompt, TextWrapping = TextWrapping.Wrap });
        panel.Children.Add(_password);
        panel.Children.Add(new TextBlock { Text = text.EncryptDialogConfirmPrompt });
        panel.Children.Add(_confirmation);
        panel.Children.Add(new TextBlock { Text = text.EncryptDialogCaution, TextWrapping = TextWrapping.Wrap });
        panel.Children.Add(_error);
        var ok = new Button { Content = UiText.Get("Common_OkText"), IsDefault = true };
        var cancel = new Button { Content = UiText.Get("Common_CancelText"), IsCancel = true };
        ok.Click += (_, _) => Accept();
        cancel.Click += (_, _) => Close();
        panel.Children.Add(AvaloniaCompactDialogChrome.CreateActionRow([ok, cancel], new Thickness(0, 4, 0, 0)));
        Content = panel;
        Opened += (_, _) => _password.Focus();
    }

    private void Accept()
    {
        var decision = EncryptDocumentDialogPlanner.Plan(_password.Text, _confirmation.Text, _text);
        if (decision.Kind == EncryptDocumentDecisionKind.Invalid)
        {
            _error.Text = decision.Error;
            _error.IsVisible = true;
            _confirmation.Text = string.Empty;
            _confirmation.Focus();
            return;
        }
        Result = decision;
        Close();
    }
}
