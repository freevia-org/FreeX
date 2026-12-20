using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Free.Shared.AppServices;
using FreeW.App.Avalonia;
using FreeW.App.Presentation.Backstage;
using FreeW.App.Presentation.Dialogs;
using FreeW.App.Presentation.Shell;
using FreeW.App.Presentation.Options;

namespace FreeW.App.Avalonia.Tests;

public sealed class EncryptDocumentDialogTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(FreeWHeadlessApp).Assembly);

    [Fact]
    public Task Backstage_exposes_encryption_and_open_password_prompt() => Session.Dispatch(() =>
    {
        var persistence = new DocumentPersistenceWorkflow();
        var window = new MainWindow([], null,
            InMemoryApplicationOptionsStore<FreeWOptions>.ForProductFile(PlatformApplicationDataPathProvider.LocalInstance),
            documentPersistence: persistence);
        try
        {
            window.BuildBackstageCallbacks().EncryptWithPassword.Should().NotBeNull();
            persistence.RequestPasswordAsync.Should().NotBeNull();
        }
        finally { window.Close(); }
    }, CancellationToken.None);

    [Fact]
    public Task Password_confirmation_rejects_mismatch_and_accepts_matching_values() => Session.Dispatch(() =>
    {
        var dialog = new EncryptDocumentDialog(BackstageInfoSafetyPanePlanner.ResolveText());
        dialog.Show();
        try
        {
            TextBox Box(string id) => dialog.GetLogicalDescendants().OfType<TextBox>()
                .Single(box => AutomationProperties.GetAutomationId(box) == id);
            var password = Box(EncryptDocumentDialogPlanner.PasswordAutomationId);
            var confirmation = Box(EncryptDocumentDialogPlanner.ConfirmationAutomationId);
            var ok = dialog.GetLogicalDescendants().OfType<Button>().Single(button => button.IsDefault);
            password.Text = "secret";
            confirmation.Text = "different";
            ok.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            dialog.Result.Should().BeNull();
            dialog.IsVisible.Should().BeTrue();
            confirmation.Text = "secret";
            ok.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            dialog.Result!.Kind.Should().Be(EncryptDocumentDecisionKind.SetPassword);
        }
        finally { if (dialog.IsVisible) dialog.Close(); }
    }, CancellationToken.None);
}
