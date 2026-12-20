using FreeX.Core.IO;
using FreeX.Core.Model;
using Xunit;

namespace FreeX.Core.IO.Tests;

public sealed class WorksheetTextImportRoundTripTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TextImportSourcesSurviveRepeatedSaveAndLoad(bool xlsx)
    {
        IFileAdapter adapter = xlsx ? new XlsxFileAdapter() : new NativeJsonAdapter();
        var workbook = new Workbook("Imports");
        var sheet = workbook.AddSheet("Data");
        var first = new WorksheetTextImportSource(3, 2, "/data/one.csv", "Comma", "Utf8",
            null, false, '"', ".", ",", 4, 2) { LocalAccessId = Guid.NewGuid() };
        var second = first with { Row = 12, FilePath = "/data/two.csv", Delimiter = "Custom", CustomDelimiter = '|' };
        sheet.TextImportSources.AddRange([first, second]);

        using var firstSave = new MemoryStream();
        adapter.Save(workbook, firstSave);
        firstSave.Position = 0;
        var loaded = adapter.Load(firstSave);
        Assert.Equal(new[] { first, second }, loaded.Sheets[0].TextImportSources);

        loaded.Sheets[0].TextImportSources.RemoveAt(0);
        using var secondSave = new MemoryStream();
        adapter.Save(loaded, secondSave);
        secondSave.Position = 0;
        var reloaded = adapter.Load(secondSave);
        Assert.Equal(new[] { second }, reloaded.Sheets[0].TextImportSources);

        reloaded.Sheets[0].TextImportSources.Clear();
        using var thirdSave = new MemoryStream();
        adapter.Save(reloaded, thirdSave);
        thirdSave.Position = 0;
        Assert.Empty(adapter.Load(thirdSave).Sheets[0].TextImportSources);
    }
}
