using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using FluentAssertions;
using Free.Shared.AppServices;
using FreeX.App.Services;

using FreeX.App.Presentation.DefinedNames;
using FreeX.Core.Model;

namespace FreeX.App.Avalonia.Tests;

/// <summary>
/// Regression tests for R74-commands-name-manager-4-3 (src/FreeX.App.Avalonia/MainWindow.PasteNames.cs,
/// ApplyPasteNameReference): Formulas ▸ Use in Formula ▸ Paste Names wrote the selected defined
/// name's current RefersTo address into the target cell as static TEXT
/// (<c>Cell.FromValue(new TextValue(item.RefersTo))</c>) rather than a live "=Name" formula, so the
/// pasted cell never re-evaluated when the name's target was later redefined. A selected name now
/// stages a live reference like WPF; these tests commit it through the editor's ordinary Enter route.
/// </summary>
[Collection("AvaloniaHeadless")]
public sealed class R74_PasteNameLiveFormulaTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);

    [Fact]
    public Task ApplyPasteNameReference_WritesALiveNameFormula_NotStaticText() => Run(async window =>
    {
        var sheet = window.Session.Workbook.AddSheet("CleanFixture");
        window.Session.SelectSheet(sheet.Id);
        var namedRange = new GridRange(new CellAddress(sheet.Id, 1, 1), new CellAddress(sheet.Id, 10, 1));
        window.Session.Workbook.DefineNamedRange("Revenue", namedRange);

        var targetAddress = new CellAddress(sheet.Id, 20, 5);
        window.Session.SelectCell(targetAddress);

        var applied = (bool)InvokeApplyPasteNameReference(window, new PasteNamesItem("Revenue", "Sheet1!A1:A10"))!;

        applied.Should().BeTrue();
        window.Session.FormulaEditAddress.Should().Be(targetAddress);
        sheet.GetCell(targetAddress).Should().BeNull("choosing a name stages it until Enter");
        await PressFormulaEnterAsync(window);
        var cell = sheet.GetCell(targetAddress);
        cell.Should().NotBeNull();
        cell!.FormulaText.Should().Be("Revenue",
                "Paste Names must insert a live '=Name' formula so the cell re-evaluates as the name changes, not the static RefersTo text");
    });

    // Sibling no-regression: the pasted formula must actually evaluate to the named range's live
    // value (not merely exist as inert formula text).
    [Fact]
    public Task ApplyPasteNameReference_PastedFormulaEvaluatesTheNamedRangesCurrentValue() => Run(async window =>
    {
        var sheet = window.Session.Workbook.AddSheet("CleanFixture");
        window.Session.SelectSheet(sheet.Id);
        var sourceCell = new CellAddress(sheet.Id, 1, 1);
        window.Session.Workbook.DefineNamedRange("Revenue", new GridRange(sourceCell, sourceCell));
        sheet.SetCell(sourceCell, Cell.FromValue(new NumberValue(42)));

        var targetAddress = new CellAddress(sheet.Id, 20, 5);
        window.Session.SelectCell(targetAddress);

        InvokeApplyPasteNameReference(window, new PasteNamesItem("Revenue", "Sheet1!A1"));
        window.Session.FormulaEditAddress.Should().Be(targetAddress);
        sheet.GetCell(targetAddress).Should().BeNull("the model is unchanged before Enter");
        await PressFormulaEnterAsync(window);
        window.Session.RecalculateWorkbook();

        sheet.GetCell(targetAddress)!.Value.Should().Be(new NumberValue(42),
                "the pasted '=Name' formula must evaluate live off the name's current target, exactly like any other formula reference to it");
    });

    private static Task Run(Func<MainWindow, Task> test) => Session.Dispatch(async () =>
    {
        using var temp = new TestTemporaryDirectory("freex-r74-live-name-");
        var product = AppProduct.Current;
        var options = Environment.GetEnvironmentVariable(AppOptionsStore.OptionsPathEnvironmentVariable);
        var colors = Environment.GetEnvironmentVariable(RecentColorsStore.RecentColorsPathEnvironmentVariable);
        MainWindow? window = null;
        try
        {
            var profile = Path.Combine(temp.Path, "profile");
            AppProduct.Current = new AppProductIdentity(profile, "FREEX_DIAGNOSTICS", "FreeX");
            Environment.SetEnvironmentVariable(AppOptionsStore.OptionsPathEnvironmentVariable, Path.Combine(profile, "options.json"));
            Environment.SetEnvironmentVariable(RecentColorsStore.RecentColorsPathEnvironmentVariable, Path.Combine(profile, "colors.json"));
            RecentFilesStore.DefaultStorePath.Should().Be(Path.Combine(profile, "recent.json"));
            AppOptionsStore.StorePath.Should().Be(Path.Combine(profile, "options.json"));
            RecentColorsStore.DefaultStorePath.Should().Be(Path.Combine(profile, "colors.json"));
            window = new MainWindow([]);
            window.Show();
            await test(window);
        }
        finally
        {
            try
            {
                if (window is not null)
                {
                    window.AllowCloseWithoutDirtyPromptForParityCapture();
                    window.Close();
                    await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
                }
            }
            finally
            {
                AppProduct.Current = product;
                Environment.SetEnvironmentVariable(AppOptionsStore.OptionsPathEnvironmentVariable, options);
                Environment.SetEnvironmentVariable(RecentColorsStore.RecentColorsPathEnvironmentVariable, colors);
            }
        }
        return true;
    }, CancellationToken.None);

    private static async Task PressFormulaEnterAsync(MainWindow window)
    {
        var editor = (TextBox)typeof(MainWindow).GetField("_formulaBox", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(window)!;
        editor.Focus().Should().BeTrue();
        var key = new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Enter, Source = editor };
        editor.RaiseEvent(key);
        await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Input);
        await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
        key.Handled.Should().BeTrue();
    }

    private static object? InvokeApplyPasteNameReference(MainWindow window, PasteNamesItem item) =>
        typeof(MainWindow)
            .GetMethod("ApplyPasteNameReference", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(window, [item]);
}
