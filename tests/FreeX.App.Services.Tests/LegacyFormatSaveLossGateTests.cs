using FluentAssertions;
using FreeX.Core.IO;
using FreeX.Core.Model;

namespace FreeX.App.Services.Tests;

/// <summary>
/// Excel's Compatibility Checker: an Excel 97-2003 save that loses content shows what is lost
/// before the file is replaced, and Cancel leaves the file as it was. The list is the writer's own
/// report from that save; losses already agreed to for the workbook and format are not asked again.
/// </summary>
public sealed class LegacyFormatSaveLossGateTests
{
    [Fact]
    public async Task Cancel_LeavesTheFileAsItWas()
    {
        using var temp = new TestTemporaryDirectory();
        var path = Path.Combine(temp.Path, "Book.xls");
        File.WriteAllBytes(path, [1, 2, 3]);
        IReadOnlyList<string>? shown = null;

        var save = () => Save(LongText(), path, losses => { shown = losses; return false; });

        await save.Should().ThrowAsync<WorkbookSaveDeclinedException>();
        shown.Should().ContainSingle().Which.Should().Contain("32,767");
        File.ReadAllBytes(path).Should().Equal(1, 2, 3);
        Directory.GetFiles(temp.Path).Should().ContainSingle();
    }

    [Fact]
    public async Task Continue_SavesWithoutReportingTheLossesAgain_AndTheNextSaveIsNotAsked()
    {
        using var temp = new TestTemporaryDirectory();
        var path = Path.Combine(temp.Path, "Book.xls");
        var workbook = LongText();
        var asked = 0;

        var warnings = await Save(workbook, path, _ => { asked++; return true; });
        var again = await Save(workbook, path, _ => { asked++; return true; });

        asked.Should().Be(1);
        warnings.Should().BeEmpty();
        again.Should().BeEmpty();
        new LegacyXlsFileAdapter().Load(File.OpenRead(path)).Sheets[0].GetValue(1, 1).Should().BeOfType<TextValue>();
    }

    [Fact]
    public async Task ALossNotAgreedToBefore_IsAskedAboutOnItsOwn()
    {
        using var temp = new TestTemporaryDirectory();
        var path = Path.Combine(temp.Path, "Book.xls");
        var workbook = LongText();
        await Save(workbook, path, _ => true);
        workbook.Sheets[0].SetCell(new CellAddress(workbook.Sheets[0].Id, 70000, 1), new NumberValue(1));
        IReadOnlyList<string>? shown = null;

        await Save(workbook, path, losses => { shown = losses; return true; });

        shown.Should().ContainSingle().Which.Should().Contain("65,536");
    }

    [Fact]
    public async Task ASaveThatLosesNothing_IsNotAsked()
    {
        using var temp = new TestTemporaryDirectory();
        var workbook = new Workbook("Book1");
        workbook.AddSheet("Sheet1").SetCell(new CellAddress(workbook.Sheets[0].Id, 1, 1), new NumberValue(1));
        var asked = false;

        await Save(workbook, Path.Combine(temp.Path, "Book.xls"), _ => asked = true);

        asked.Should().BeFalse();
    }

    [Fact]
    public async Task OtherFormats_AreNotAsked()
    {
        using var temp = new TestTemporaryDirectory();
        var asked = false;

        var workbook = new Workbook("Book1");
        workbook.AddSheet("Sheet1").SetCell(new CellAddress(workbook.Sheets[0].Id, 70000, 1), new NumberValue(1));

        await Save(workbook, Path.Combine(temp.Path, "Book.xlsx"), _ => asked = true);

        asked.Should().BeFalse();
    }

    // A cell with more text than an Excel 97-2003 cell holds: the writer shortens it and says so.
    private static Workbook LongText()
    {
        var workbook = new Workbook("Book1");
        var sheet = workbook.AddSheet("Sheet1");
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue(new string('x', 40000)));
        return workbook;
    }

    private static Task<IReadOnlyList<string>> Save(Workbook workbook, string path, Func<IReadOnlyList<string>, bool> confirm) =>
        new WorkbookSaveService().SaveAsync(
            path,
            path.EndsWith(".xls", StringComparison.Ordinal) ? new LegacyXlsFileAdapter() : new XlsxFileAdapter(),
            workbook,
            confirmLegacyFormatLosses: losses => Task.FromResult(confirm(losses)));
}
