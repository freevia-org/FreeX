extern alias ProductionAvalonia;

using System.Globalization;
using System.Reflection;
using Avalonia.Controls;
using FreeX.App.Services;
using FreeX.Core.Model;
using Fixture = FreeX.App.Avalonia.Tests.ShippingFunctionArgumentsEditBoundaryFixture;

namespace FreeX.App.Avalonia.Tests;

/// <summary>Actual shipping user-facing New consumer, shared by Backstage Blank workbook and
/// application New. Managed creation-state proof; no native picker/startup activation claim.</summary>
[Collection("AvaloniaHeadless")]
public sealed class ShippingNewWorkbookCreationTests
{
    [Theory]
    [InlineData("en-US")]
    [InlineData("fr-FR")]
    public Task New_UsesCurrentCreationOptionsAndCreatesACleanIndependentWorkbook(string culture) =>
        Fixture.Run(async fixture =>
        {
            var window = (Window)TopLevel.GetTopLevel(fixture.FormulaBox)!;
            var runtime = Read<FreeXOptionsRuntimeSession>(window, "_optionsRuntimeSession");
            var options = runtime.LiveOptions;
            // Only this fixture's runtime snapshot changes; no store writes or real identity.
            options.DefaultSheetCount = 3;
            options.DefaultFontName = "Arial";
            options.DefaultFontSize = 14;
            options.UserName = "synthetic-new-workbook-author";
            var oldSession = Read<WorkbookSession>(window, "_session");
            var oldModel = fixture.Capture();

            await CreateNewAsync(window);

            var created = Read<WorkbookSession>(window, "_session");
            created.Should().NotBeSameAs(oldSession);
            created.Workbook.Should().NotBeSameAs(oldSession.Workbook);
            created.Workbook.SheetCount.Should().Be(3);
            // New workbooks take the UI culture's default sheet names, as Excel does (fr-FR: Feuil1).
            var sheetPrefix = DefaultDocumentNames.GetPrefixes(CultureInfo.GetCultureInfo(culture)).Sheet;
            created.Workbook.Sheets.Select(sheet => sheet.Name).Should().Equal(
                sheetPrefix + "1", sheetPrefix + "2", sheetPrefix + "3");
            var style = created.Workbook.GetStyle(StyleId.Default);
            style.FontName.Should().Be("Arial");
            style.FontSize.Should().Be(14);
            style.FontScheme.Should().Be(CellFontScheme.None);
            created.Workbook.FileSharing.Should().NotBeNull();
            created.Workbook.FileSharing!.UserName.Should().Be("synthetic-new-workbook-author");
            created.CurrentFilePath.Should().BeNull();
            created.IsDirty.Should().BeFalse();
            created.UndoStackDepth.Should().Be(0);
            runtime.LiveOptions.Should().BeSameAs(options);
            fixture.AssertModelUnchanged(oldModel);
        }, culture);

    [Fact]
    public Task RepeatedNew_AdvancesTheAppSessionBookNameWithoutDependingOnTestOrder() =>
        Fixture.Run(async fixture =>
        {
            var window = (Window)TopLevel.GetTopLevel(fixture.FormulaBox)!;
            await CreateNewAsync(window);
            var first = Read<WorkbookSession>(window, "_session");
            var firstName = first.Workbook.Name;
            firstName.Should().StartWith(WorkbookFactory.DefaultWorkbookNamePrefix);
            var firstNumber = int.Parse(firstName[WorkbookFactory.DefaultWorkbookNamePrefix.Length..],
                NumberStyles.None, CultureInfo.InvariantCulture);
            firstNumber.Should().BeGreaterThan(1, "startup has already consumed Book1, as in WPF");

            await CreateNewAsync(window);

            var second = Read<WorkbookSession>(window, "_session");
            second.Should().NotBeSameAs(first);
            second.Workbook.Name.Should().Be(WorkbookFactory.DefaultWorkbookNamePrefix + (firstNumber + 1));
            second.DisplayName.Should().Be(second.Workbook.Name);
            second.IsDirty.Should().BeFalse();
            second.CurrentFilePath.Should().BeNull();
            second.UndoStackDepth.Should().Be(0);
            window.OwnedWindows.Should().BeEmpty();
        }, "en-US");

    private static async Task CreateNewAsync(Window window)
    {
        var task = (Task)window.GetType().GetMethod("CreateNewWorkbookAsync",
            BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(window, null)!;
        await task.WaitAsync(TimeSpan.FromSeconds(5));
        await Fixture.DrainAsync();
    }

    private static T Read<T>(Window window, string name) =>
        (T)window.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(window)!;
}
