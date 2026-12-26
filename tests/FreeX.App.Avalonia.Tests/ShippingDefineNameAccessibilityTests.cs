using System.Reflection;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.VisualTree;
using Fixture = FreeX.App.Avalonia.Tests.ShippingFunctionArgumentsEditBoundaryFixture;

namespace FreeX.App.Avalonia.Tests;

[Collection("AvaloniaHeadless")]
public sealed class ShippingDefineNameAccessibilityTests
{
    [Theory]
    [InlineData("en-US", false)]
    [InlineData("fr-FR", false)]
    [InlineData("en-US", true)]
    [InlineData("fr-FR", true)]
    public Task NewAndEdit_ExposeLocalizedFieldNamesAndLabelPeers_IndependentOfValues(string culture, bool edit) =>
        Fixture.Run(async fixture =>
        {
            var owner = (Window)TopLevel.GetTopLevel(fixture.FormulaBox)!;
            var opener = (Task)owner.GetType()
                .GetMethod("ShowNameManagerDialogAsync", BindingFlags.Instance | BindingFlags.NonPublic)!
                .Invoke(owner, null)!;
            try
            {
                var manager = await DialogAsync(owner, "NameManagerDialog");
                if (edit)
                {
                    Fixture.Click(manager, "NameManagerNewButton");
                    var create = await DialogAsync(manager, "DefineNameDialog");
                    Fixture.Find<TextBox>(create, "DefineNameNameBox").Text = "AccessibleRate";
                    Fixture.Find<TextBox>(create, "DefineNameRefersToBox").Text = "=" + fixture.Sheet.Name + "!$A$1";
                    Fixture.Click(create, "DefineNameOkButton");
                    await Fixture.DrainAsync();
                    create.IsVisible.Should().BeFalse();
                    Fixture.Find<ListBox>(manager, "NameManagerNamesList").SelectedIndex = 0;
                }

                var before = fixture.Capture();
                Fixture.Click(manager, edit ? "NameManagerEditButton" : "NameManagerNewButton");
                var editor = await DialogAsync(manager, "DefineNameDialog");
                var name = Fixture.Find<TextBox>(editor, "DefineNameNameBox");
                name.Text.Should().Be(edit ? "AccessibleRate" : string.Empty);
                editor.FocusManager!.GetFocusedElement().Should().BeSameAs(name);

                AssertField<TextBox>(editor, "DefineNameNameBox", "NameDefinition_NameAutomationName", "InsertLoc_NameFieldLabel");
                AssertField<ComboBox>(editor, "DefineNameScopeBox", "NameDefinition_ScopeAutomationName", "InsertLoc_ScopeFieldLabel");
                AssertField<TextBox>(editor, "DefineNameCommentBox", "NameDefinition_CommentAutomationName", "InsertLoc_CommentFieldLabel");
                AssertField<TextBox>(editor, "DefineNameRefersToBox", "NameDefinition_RefersToAutomationName", "InsertLoc_RefersToFieldLabel");

                // Accessible names describe the fields, including when their editable values are empty.
                foreach (var id in new[] { "DefineNameNameBox", "DefineNameCommentBox", "DefineNameRefersToBox" })
                    Fixture.Find<TextBox>(editor, id).Text = string.Empty;
                await Fixture.DrainAsync();
                AssertField<TextBox>(editor, "DefineNameNameBox", "NameDefinition_NameAutomationName", "InsertLoc_NameFieldLabel");
                AssertField<TextBox>(editor, "DefineNameCommentBox", "NameDefinition_CommentAutomationName", "InsertLoc_CommentFieldLabel");
                AssertField<TextBox>(editor, "DefineNameRefersToBox", "NameDefinition_RefersToAutomationName", "InsertLoc_RefersToFieldLabel");

                Fixture.Click(editor, "DefineNameCancelButton");
                await Fixture.DrainAsync();
                editor.IsVisible.Should().BeFalse();
                manager.IsVisible.Should().BeTrue();
                fixture.AssertModelUnchanged(before);
            }
            finally
            {
                CloseOwned(owner);
                await opener.WaitAsync(TimeSpan.FromSeconds(3));
                await Fixture.DrainAsync();
            }
        }, culture);

    private static void AssertField<T>(Window editor, string id, string nameKey, string labelKey) where T : Control
    {
        var expectedName = UiText.Get(nameKey);
        var expectedLabel = UiText.Get(labelKey);
        expectedName.Should().NotBeNullOrWhiteSpace();
        expectedLabel.Should().NotBeNullOrWhiteSpace();
        var field = Fixture.Find<T>(editor, id);
        var peer = ControlAutomationPeer.CreatePeerForElement(field)!;
        peer.GetName().Should().Be(expectedName);
        var label = AutomationProperties.GetLabeledBy(field).Should().BeOfType<TextBlock>().Subject;
        label.Text.Should().Be(expectedLabel);
        editor.GetVisualDescendants().Should().Contain(label);
        peer.GetLabeledBy().Should().BeSameAs(ControlAutomationPeer.CreatePeerForElement(label));
    }

    private static async Task<Window> DialogAsync(Window owner, string id)
    {
        for (var attempt = 0; attempt < 30; attempt++)
        {
            await Fixture.DrainAsync();
            var dialog = owner.OwnedWindows.FirstOrDefault(window => AutomationProperties.GetAutomationId(window) == id);
            if (dialog is not null)
                return dialog;
            await Task.Delay(10);
        }
        throw new InvalidOperationException("Actual shipping dialog did not open: " + id);
    }

    private static void CloseOwned(Window owner)
    {
        foreach (var child in owner.OwnedWindows.ToArray())
        {
            CloseOwned(child);
            if (child.IsVisible)
                child.Close();
        }
    }
}
