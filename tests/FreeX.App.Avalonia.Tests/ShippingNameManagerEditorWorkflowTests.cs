using System.Reflection;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using FreeX.App.Presentation.DefinedNames;
using FreeX.Core.Model;
using Fixture = FreeX.App.Avalonia.Tests.ShippingFunctionArgumentsEditBoundaryFixture;

namespace FreeX.App.Avalonia.Tests;

[Collection("AvaloniaHeadless")]
public sealed class ShippingNameManagerEditorWorkflowTests
{
    [Theory]
    [InlineData("en-US", false)]
    [InlineData("fr-FR", false)]
    [InlineData("en-US", true)]
    [InlineData("fr-FR", true)]
    public Task ManagerNewOrEdit_EditorIsOwnedByManager_AndCancelReturnsIt(string culture, bool edit) =>
        WithManager(culture, async (fixture, owner, manager) =>
        {
            if (edit) await CreateNameAsync(fixture, owner, manager);
            var before = fixture.Capture();
            Fixture.Click(manager, edit ? "NameManagerEditButton" : "NameManagerNewButton");
            var editor = await DialogAsync(owner, "DefineNameDialog");
            editor.Owner.Should().BeSameAs(manager, "WPF New/Edit owns the editor from Name Manager");
            manager.OwnedWindows.Should().ContainSingle().Which.Should().BeSameAs(editor);
            editor.IsDialog.Should().BeTrue("the editor must be a modal child of Name Manager");
            Fixture.Find<TextBox>(editor, "DefineNameNameBox").Text.Should().Be(edit ? "ParityNativeRate" : string.Empty);
            Fixture.Click(editor, "DefineNameCancelButton");
            await Fixture.DrainAsync();
            editor.IsVisible.Should().BeFalse();
            manager.IsVisible.Should().BeTrue();
            manager.IsActive.Should().BeTrue();
            manager.OwnedWindows.Should().BeEmpty();
            owner.OwnedWindows.Should().ContainSingle().Which.Should().BeSameAs(manager);
            fixture.AssertModelUnchanged(before);
        });

    [Theory]
    [InlineData("en-US")]
    [InlineData("fr-FR")]
    public Task AcceptedNew_EditCancel_PreservesSelectedIdentityCommandsAndRefersTo(string culture) =>
        WithManager(culture, async (fixture, owner, manager) =>
        {
            await CreateNameAsync(fixture, owner, manager);
            var before = fixture.Capture();
            var names = Fixture.Find<ListBox>(manager, "NameManagerNamesList");
            var selected = names.SelectedItem;
            selected.Should().NotBeNull();
            var beforeRefersTo = Fixture.Find<TextBox>(manager, "NameManagerSelectedRefersToBox").Text;
            beforeRefersTo.Should().NotBeNullOrWhiteSpace();
            Fixture.Click(manager, "NameManagerEditButton");
            var editor = await DialogAsync(owner, "DefineNameDialog");
            Fixture.Find<TextBox>(editor, "DefineNameRefersToBox").Text = "=" + fixture.Sheet.Name + "!$B$1";
            Fixture.Click(editor, "DefineNameCancelButton");
            await Fixture.DrainAsync();
            names.SelectedItem.Should().NotBeNull();
            Fixture.Find<Button>(manager, "NameManagerEditButton").IsEnabled.Should().BeTrue(
                "replacing ItemsSource must not leave the visibly selected row with disabled commands");
            Fixture.Find<Button>(manager, "NameManagerDeleteButton").IsEnabled.Should().BeTrue();
            Fixture.Find<TextBox>(manager, "NameManagerSelectedRefersToBox").Text.Should().Be(beforeRefersTo);
            fixture.AssertModelUnchanged(before);
            // This must work without deselecting, clicking the same row, or reopening the manager.
            Fixture.Click(manager, "NameManagerEditButton");
            editor = await DialogAsync(owner, "DefineNameDialog");
            Fixture.Find<TextBox>(editor, "DefineNameRefersToBox").Text.Should().Be(beforeRefersTo);
            Fixture.Click(editor, "DefineNameCancelButton");
            await Fixture.DrainAsync();
            fixture.AssertModelUnchanged(before);
        });

    [Theory]
    [InlineData("en-US")]
    [InlineData("fr-FR")]
    public Task NestedEditor_RangePickerCancelRetainsManagerOwnerAndOriginalTarget(string culture) =>
        WithManager(culture, async (fixture, owner, manager) =>
        {
            var before = fixture.Capture();
            Fixture.Click(manager, "NameManagerNewButton");
            var editor = await DialogAsync(owner, "DefineNameDialog");
            editor.Owner.Should().BeSameAs(manager);
            var target = Fixture.Find<TextBox>(editor, "DefineNameRefersToBox");
            var original = target.Text;
            Fixture.Click(editor, "DefineNameRefersToPickerButton");
            await Fixture.DrainAsync();
            var controller = owner.GetType().GetField("_dialogRangeSelectionController", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(owner)!;
            ((bool)controller.GetType().GetProperty("IsActive")!.GetValue(controller)!).Should().BeTrue();
            owner.IsEnabled.Should().BeTrue("the existing range picker must enable its workbook input owner");
            Press(owner, Key.Escape, PhysicalKey.Escape);
            await Fixture.DrainAsync();
            ((bool)controller.GetType().GetProperty("IsActive")!.GetValue(controller)!).Should().BeFalse();
            editor.Owner.Should().BeSameAs(manager);
            editor.IsVisible.Should().BeTrue();
            editor.IsHitTestVisible.Should().BeTrue();
            target.Text.Should().Be(original);
            editor.FocusManager!.GetFocusedElement().Should().BeSameAs(target);
            editor.IsDialog.Should().BeTrue();
            manager.OwnedWindows.Should().ContainSingle().Which.Should().BeSameAs(editor);
            Fixture.Click(editor, "DefineNameCancelButton");
            await Fixture.DrainAsync();
            manager.IsActive.Should().BeTrue();
            fixture.AssertModelUnchanged(before);
        });

    [Theory]
    [InlineData("en-US")]
    [InlineData("fr-FR")]
    public Task DirectDefineName_RemainsOwnedByWorkbook(string culture) =>
        Fixture.Run(async fixture =>
        {
            var owner = (Window)TopLevel.GetTopLevel(fixture.FormulaBox)!;
            var before = fixture.Capture();
            var method = owner.GetType().GetMethod("ShowDefineNameDialogAsync", BindingFlags.Instance | BindingFlags.NonPublic)!;
            // The product proposal adds only an optional owner argument; the baseline has one seed argument.
            var opener = (Task)method.Invoke(owner, new object?[method.GetParameters().Length])!;
            try
            {
                var editor = await DialogAsync(owner, "DefineNameDialog");
                editor.Owner.Should().BeSameAs(owner);
                Fixture.Click(editor, "DefineNameCancelButton");
                await opener.WaitAsync(TimeSpan.FromSeconds(3));
                await Fixture.DrainAsync();
                owner.OwnedWindows.Should().BeEmpty();
                fixture.AssertModelUnchanged(before);
            }
            finally
            {
                CloseOwned(owner);
                await opener.WaitAsync(TimeSpan.FromSeconds(3));
            }
        }, culture);

    [Theory]
    [InlineData("en-US")]
    [InlineData("fr-FR")]
    public Task AcceptedNew_AutomaticallySelectsCommittedNameAndItsSummary(string culture) =>
        WithManager(culture, async (fixture, owner, manager) =>
        {
            await AcceptNewAndAssertSelectionAsync(fixture, owner, manager);
            fixture.Session.Workbook.NamedRanges["ParityNativeRate"].Should()
                .Be(GridRange.Parse("A1:A1", fixture.Sheet.Id));
            var namesAfterCommit = NamesSignature(fixture);
            var selected = Fixture.Find<ListBox>(manager, "NameManagerNamesList").SelectedItem as DefinedNameRow;
            selected!.Value.Should().Be("11");
            selected.Scope.IsWorkbook.Should().BeTrue();
            // Focus the actual selected composite item to isolate the manager's Escape route.
            var item = Fixture.Find<ListBox>(manager, "NameManagerNamesList")
                .GetVisualDescendants().OfType<ListBoxItem>().Single(control => control.IsSelected);
            item.Focus().Should().BeTrue();
            Press(manager, Key.Escape, PhysicalKey.Escape);
            await Fixture.DrainAsync();
            manager.IsVisible.Should().BeFalse();
            owner.OwnedWindows.Should().BeEmpty();
            NamesSignature(fixture).Should().Be(namesAfterCommit, "closing the manager must not alter committed names");
        });

    [Theory]
    [InlineData("en-US")]
    [InlineData("fr-FR")]
    public Task AcceptedEdit_KeepsCommittedIdentitySelectedWithUpdatedValueAndRefersTo(string culture) =>
        WithManager(culture, async (fixture, owner, manager) =>
        {
            fixture.Sheet.SetCell(fixture.Address("B1"), new NumberValue(22));
            fixture.Session.RecalculateWorkbook();
            await AcceptNewAndAssertSelectionAsync(fixture, owner, manager);
            Fixture.Click(manager, "NameManagerEditButton");
            var editor = await DialogAsync(owner, "DefineNameDialog");
            Fixture.Find<TextBox>(editor, "DefineNameRefersToBox").Text = "=" + fixture.Sheet.Name + "!$B$1";
            Fixture.Click(editor, "DefineNameOkButton");
            await Fixture.DrainAsync();
            editor.IsVisible.Should().BeFalse();
            var selected = AssertCurrentNameSelection(manager);
            selected.Value.Should().Be("22");
            fixture.Session.Workbook.NamedRanges["ParityNativeRate"].Should()
                .Be(GridRange.Parse("B1:B1", fixture.Sheet.Id));
            var namesAfterCommit = NamesSignature(fixture);
            Fixture.Click(manager, "NameManagerEditButton");
            editor = await DialogAsync(owner, "DefineNameDialog");
            Fixture.Find<TextBox>(editor, "DefineNameRefersToBox").Text.Should().Be(selected.RefersTo);
            Fixture.Click(editor, "DefineNameCancelButton");
            await Fixture.DrainAsync();
            AssertCurrentNameSelection(manager).Value.Should().Be("22");
            NamesSignature(fixture).Should().Be(namesAfterCommit, "Cancel must preserve the entire defined-name projection");
        });

    [Theory]
    [InlineData("en-US")]
    [InlineData("fr-FR")]
    public Task ManagerRefersToEdits_ApplyCancelAndKeyboardPreserveIdentity(string culture) =>
        WithManager(culture, async (fixture, owner, manager) =>
        {
            await CreateNameAsync(fixture, owner, manager);
            var box = Fixture.Find<TextBox>(manager, "NameManagerSelectedRefersToBox");
            var apply = Fixture.Find<Button>(manager, "NameManagerApplyRefersToButton");
            var cancel = Fixture.Find<Button>(manager, "NameManagerCancelRefersToButton");
            var original = box.Text;
            box.IsReadOnly.Should().BeFalse();
            apply.IsEnabled.Should().BeFalse();
            box.Text = "=" + fixture.Sheet.Name + "!$B$2:$B$4";
            apply.IsEnabled.Should().BeTrue();
            cancel.IsEnabled.Should().BeTrue();
            fixture.Session.Workbook.NamedRanges["ParityNativeRate"].Should()
                .Be(GridRange.Parse("A1:A1", fixture.Sheet.Id));
            Fixture.Click(manager, "NameManagerApplyRefersToButton");
            await Fixture.DrainAsync();
            fixture.Session.Workbook.NamedRanges["ParityNativeRate"].Should()
                .Be(GridRange.Parse("B2:B4", fixture.Sheet.Id));
            AssertCurrentNameSelection(manager).Name.Should().Be("ParityNativeRate");
            var saved = box.Text;
            saved.Should().NotBe(original);
            apply.IsEnabled.Should().BeFalse();

            box.Text = "=" + fixture.Sheet.Name + "!$C$1";
            box.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Escape });
            box.Text.Should().Be(saved);
            cancel.IsEnabled.Should().BeFalse();
            box.Text = "=" + fixture.Sheet.Name + "!$D$1";
            box.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Enter });
            await Fixture.DrainAsync();
            fixture.Session.Workbook.NamedRanges["ParityNativeRate"].Should()
                .Be(GridRange.Parse("D1:D1", fixture.Sheet.Id));
            AssertCurrentNameSelection(manager).Name.Should().Be("ParityNativeRate");
        });

    private static async Task AcceptNewAndAssertSelectionAsync(Fixture fixture, Window owner, Window manager)
    {
        Fixture.Click(manager, "NameManagerNewButton");
        var editor = await DialogAsync(owner, "DefineNameDialog");
        Fixture.Find<TextBox>(editor, "DefineNameNameBox").Text = "ParityNativeRate";
        Fixture.Find<ComboBox>(editor, "DefineNameScopeBox").SelectedIndex = 0;
        Fixture.Find<TextBox>(editor, "DefineNameRefersToBox").Text = "=" + fixture.Sheet.Name + "!$A$1";
        Fixture.Click(editor, "DefineNameOkButton");
        await Fixture.DrainAsync();
        editor.IsVisible.Should().BeFalse();
        AssertCurrentNameSelection(manager).Value.Should().Be("11");
    }

    private static DefinedNameRow AssertCurrentNameSelection(Window manager)
    {
        var list = Fixture.Find<ListBox>(manager, "NameManagerNamesList");
        list.ItemCount.Should().Be(1);
        var selected = list.SelectedItem as DefinedNameRow;
        selected.Should().NotBeNull("accepted New/Edit must select the committed row without clicking it");
        selected!.Name.Should().Be("ParityNativeRate");
        selected.Scope.IsWorkbook.Should().BeTrue();
        Fixture.Find<Button>(manager, "NameManagerEditButton").IsEnabled.Should().BeTrue();
        Fixture.Find<Button>(manager, "NameManagerDeleteButton").IsEnabled.Should().BeTrue();
        Fixture.Find<TextBox>(manager, "NameManagerSelectedRefersToBox").Text.Should().Be(selected.RefersTo);
        return selected;
    }

    private static string NamesSignature(Fixture fixture) => string.Join("\n",
        new DefinedNamesSession(fixture.Session.Workbook, fixture.Sheet.Id).BuildRows()
            .OrderBy(row => row.Name, StringComparer.Ordinal)
            .ThenBy(row => row.Scope.Label, StringComparer.Ordinal)
            .Select(row => $"{row.Name}|{row.Scope.IsWorkbook}|{row.Scope.SheetId}|{row.RefersTo}|{row.Comment}|{row.Kind}"));

    private static async Task CreateNameAsync(Fixture fixture, Window owner, Window manager)
    {
        Fixture.Click(manager, "NameManagerNewButton");
        var editor = await DialogAsync(owner, "DefineNameDialog");
        Fixture.Find<TextBox>(editor, "DefineNameNameBox").Text = "ParityNativeRate";
        Fixture.Find<ComboBox>(editor, "DefineNameScopeBox").SelectedIndex = 0;
        Fixture.Find<TextBox>(editor, "DefineNameRefersToBox").Text = "=" + fixture.Sheet.Name + "!$A$1";
        Fixture.Click(editor, "DefineNameOkButton");
        await Fixture.DrainAsync();
        editor.IsVisible.Should().BeFalse();
        var names = Fixture.Find<ListBox>(manager, "NameManagerNamesList");
        names.ItemCount.Should().Be(1);
        names.SelectedIndex = 0;
        Fixture.Find<Button>(manager, "NameManagerEditButton").IsEnabled.Should().BeTrue();
    }

    private static Task WithManager(string culture, Func<Fixture, Window, Window, Task> test) =>
        Fixture.Run(async fixture =>
        {
            var owner = (Window)TopLevel.GetTopLevel(fixture.FormulaBox)!;
            var opener = (Task)owner.GetType().GetMethod("ShowNameManagerDialogAsync", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(owner, null)!;
            try
            {
                var manager = await DialogAsync(owner, "NameManagerDialog");
                await test(fixture, owner, manager);
            }
            finally
            {
                CloseOwned(owner);
                await opener.WaitAsync(TimeSpan.FromSeconds(3));
                await Fixture.DrainAsync();
            }
        }, culture);

    private static async Task<Window> DialogAsync(Window owner, string id)
    {
        for (var attempt = 0; attempt < 30; attempt++)
        {
            await Fixture.DrainAsync();
            var found = OwnedTree(owner).FirstOrDefault(window => AutomationProperties.GetAutomationId(window) == id);
            if (found is not null) return found;
            await Task.Delay(10);
        }
        throw new InvalidOperationException("Actual shipping dialog did not open: " + id);
    }

    private static IEnumerable<Window> OwnedTree(Window owner)
    {
        foreach (var child in owner.OwnedWindows)
        {
            yield return child;
            foreach (var nested in OwnedTree(child)) yield return nested;
        }
    }

    private static void CloseOwned(Window owner)
    {
        foreach (var child in owner.OwnedWindows.ToArray())
        {
            CloseOwned(child);
            if (child.IsVisible) child.Close();
        }
    }

    private static void Press(Window window, Key key, PhysicalKey physical)
    {
        var releaseOwner = window.Owner ?? window;
        window.KeyPress(key, RawInputModifiers.None, physical, null);
        var releaseTarget = window.IsVisible ? window : releaseOwner;
        if (releaseTarget.IsVisible) releaseTarget.KeyRelease(key, RawInputModifiers.None, physical, null);
    }
}
