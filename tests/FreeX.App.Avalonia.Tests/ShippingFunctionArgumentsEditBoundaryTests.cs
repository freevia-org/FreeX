using Avalonia.Controls;
using Avalonia.Input;
using static FreeX.App.Avalonia.Tests.ShippingFunctionArgumentsEditBoundaryFixture;

namespace FreeX.App.Avalonia.Tests;

/// <summary>WPF-grounded staged-edit and cancellation contracts through shipping fx/chooser/arguments controls.</summary>
[Collection("AvaloniaHeadless")]
public sealed class ShippingFunctionArgumentsEditBoundaryTests
{
    [Fact]
    public Task ArgumentsInitialFocus_AfterPickerClose_ReceivesText_AndDoesNotStealLaterFocus() =>
        Run(async fixture =>
        {
            var before = fixture.Capture();
            var picker = await fixture.OpenPickerAsync();
            var arguments = await fixture.ChooseSumAsync(picker);
            await DrainAsync();
            arguments.IsActive.Should().BeTrue();
            var first = Find<TextBox>(arguments, "FunctionArgumentBox0");
            var second = Find<TextBox>(arguments, "FunctionArgumentBox1");
            arguments.FocusManager.GetFocusedElement().Should().BeSameAs(first,
                "closing the picker must leave its successor focused on the first argument");
            first.Text.Should().BeNullOrEmpty();
            global::Avalonia.Headless.HeadlessWindowExtensions.KeyTextInput(arguments, "7");
            await DrainAsync();
            first.Text.Should().Be("7", "text input must reach the initial argument without manually focusing it");
            second.Text.Should().BeNullOrEmpty();
            Find<TextBlock>(arguments, "FunctionArgumentsPreviewText").Text.Should().Be("=SUM(7)");
            fixture.AssertModelUnchanged(before);

            var help = Find<Button>(arguments, "FunctionArgumentsHelpButton");
            help.Focus().Should().BeTrue();
            arguments.Activate();
            await Task.Delay(250);
            await DrainAsync();
            arguments.FocusManager.GetFocusedElement().Should().BeSameAs(help,
                "initial focus must not steal an explicit later focus choice on activation");
            first.Text.Should().Be("7");
            Click(arguments, "FunctionArgumentsCancelButton");
            await fixture.AssertClosedAsync();
            fixture.AssertModelUnchanged(before);
        }, "en-US");

    [Theory]
    [InlineData("en-US", false)]
    [InlineData("fr-FR", false)]
    [InlineData("en-US", true)]
    [InlineData("fr-FR", true)]
    public Task ArgumentsAccepted_StagesFormulaUntilEditorEscape_WithoutHistoryMutation(string culture, bool enterAccept) =>
        Run(async fixture =>
        {
            var before = fixture.Capture();
            var picker = await fixture.OpenPickerAsync();
            var arguments = await fixture.ChooseSumAsync(picker);
            Find<TextBox>(arguments, "FunctionArgumentBox0").Text = "B1";
            Find<TextBox>(arguments, "FunctionArgumentBox1").Text = "C1";
            if (enterAccept)
                arguments.RaiseEvent(new KeyEventArgs { RoutedEvent = global::Avalonia.Input.InputElement.KeyDownEvent, Key = Key.Enter });
            else Click(arguments, "FunctionArgumentsOkButton");
            await fixture.AssertClosedAsync();
            fixture.AssertStaged(before);
            await fixture.EditKeyAsync(Key.Escape);
            fixture.AssertModelUnchanged(before);
            fixture.Session.FormulaEditAddress.Should().BeNull();
            fixture.FormulaBox.Text.Should().Be("11");
        }, culture);

    [Theory]
    [InlineData("en-US")]
    [InlineData("fr-FR")]
    public Task ArgumentsAccepted_EditorEnterCommitsOneCommand_WithUndoRedoAndXlsx(string culture) =>
        Run(async fixture =>
        {
            var before = fixture.Capture();
            var picker = await fixture.OpenPickerAsync();
            var arguments = await fixture.ChooseSumAsync(picker);
            Find<TextBox>(arguments, "FunctionArgumentBox0").Text = "B1";
            Find<TextBox>(arguments, "FunctionArgumentBox1").Text = "C1";
            Click(arguments, "FunctionArgumentsOkButton");
            await fixture.AssertClosedAsync();
            fixture.AssertStaged(before);
            await fixture.EditKeyAsync(Key.Enter);
            fixture.Session.FormulaEditAddress.Should().BeNull();
            fixture.AssertCommittedAndReloaded(before);
            var accepted = fixture.ModelSignature();
            fixture.Session.UndoLastEdit().Success.Should().BeTrue();
            await DrainAsync();
            fixture.ModelSignature().Should().Be(before.Model);
            fixture.Session.UndoStackDepth.Should().Be(before.UndoDepth);
            fixture.Session.RedoLastEdit().Success.Should().BeTrue();
            await DrainAsync();
            fixture.ModelSignature().Should().Be(accepted);
            fixture.AssertCommittedAndReloaded(before);
        }, culture);

    [Theory]
    [InlineData("en-US")]
    [InlineData("fr-FR")]
    public Task ArgumentsAccepted_WithPendingFormula_ReplacesOnlyStagedTextWithoutEarlyCommit(string culture) =>
        Run(async fixture =>
        {
            var before = fixture.Capture();
            await fixture.BeginPendingAsync("=B1*C1");
            var picker = await fixture.OpenPickerAsync();
            fixture.AssertModelUnchanged(before);
            var arguments = await fixture.ChooseSumAsync(picker);
            Find<TextBox>(arguments, "FunctionArgumentBox0").Text = "B1";
            Find<TextBox>(arguments, "FunctionArgumentBox1").Text = "C1";
            Click(arguments, "FunctionArgumentsOkButton");
            await fixture.AssertClosedAsync();
            fixture.AssertStaged(before);
            await fixture.EditKeyAsync(Key.Escape);
            fixture.AssertModelUnchanged(before);
        }, culture);

    public static IEnumerable<object[]> CancelPaths()
    {
        foreach (var culture in new[] { "en-US", "fr-FR" })
            foreach (var arguments in new[] { false, true })
                foreach (var cancel in new[] { "button", "escape", "close" })
                    yield return [culture, arguments, cancel];
    }

    [Theory]
    [MemberData(nameof(CancelPaths))]
    public Task CancelPickerOrArguments_PreservesExistingPendingFormulaAndHistory(
        string culture, bool arguments, string cancel) => Run(async fixture =>
        {
            var before = fixture.Capture();
            const string pending = "=B1*C1";
            await fixture.BeginPendingAsync(pending);
            var picker = await fixture.OpenPickerAsync();
            fixture.AssertModelUnchanged(before);
            var dialog = arguments ? await fixture.ChooseSumAsync(picker) : picker;
            if (arguments) Find<TextBox>(dialog, "FunctionArgumentBox0").Text = "B1";
            if (cancel == "escape") Escape(dialog);
            else if (cancel == "close") dialog.Close();
            else Click(dialog, arguments ? "FunctionArgumentsCancelButton" : "InsertFunctionCancelButton");
            await fixture.AssertClosedAsync();
            fixture.AssertModelUnchanged(before);
            fixture.Session.FormulaEditAddress.Should().Be(fixture.Address("A1"));
            fixture.FormulaBox.Text.Should().Be(pending);
            await fixture.EditKeyAsync(Key.Escape);
            fixture.AssertModelUnchanged(before);
        }, culture);

    [Theory]
    [InlineData("en-US")]
    [InlineData("fr-FR")]
    public Task IncompletePendingFormula_CanOpenAndCancelPicker_WithoutCommitOrValidation(string culture) =>
        Run(async fixture =>
        {
            var before = fixture.Capture();
            const string pending = "=SUM(";
            await fixture.BeginPendingAsync(pending);
            var picker = await fixture.OpenPickerAsync();
            fixture.AssertModelUnchanged(before);
            Click(picker, "InsertFunctionCancelButton");
            await fixture.AssertClosedAsync();
            fixture.AssertModelUnchanged(before);
            fixture.Session.FormulaEditAddress.Should().Be(fixture.Address("A1"));
            fixture.FormulaBox.Text.Should().Be(pending);
            await fixture.EditKeyAsync(Key.Escape);
            fixture.AssertModelUnchanged(before);
        }, culture);

    [Theory]
    [InlineData("en-US", false)]
    [InlineData("fr-FR", false)]
    [InlineData("en-US", true)]
    [InlineData("fr-FR", true)]
    public Task CancelWithoutPendingEdit_IsAnUnchangedControl(string culture, bool arguments) => Run(async fixture =>
        {
            var before = fixture.Capture();
            var picker = await fixture.OpenPickerAsync();
            var dialog = arguments ? await fixture.ChooseSumAsync(picker) : picker;
            Click(dialog, arguments ? "FunctionArgumentsCancelButton" : "InsertFunctionCancelButton");
            await fixture.AssertClosedAsync();
            fixture.AssertModelUnchanged(before);
        }, culture);
}
