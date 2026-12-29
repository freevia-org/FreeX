using FluentAssertions;
using FreeX.Core.IO;
using FreeX.Core.Model;

namespace FreeX.Core.IO.Tests;

public sealed class TextExportSpillTests
{
    [Theory]
    [InlineData("dif")]
    [InlineData("slk")]
    [InlineData("html")]
    [InlineData("mht")]
    [InlineData("xml")]
    public void Save_PreservesSpillOnlyRowsAndColumns(string format)
    {
        IFileAdapter adapter = format switch
        {
            "dif" => new DifFileAdapter(),
            "slk" => new SlkFileAdapter(),
            "html" => new HtmlFileAdapter(),
            "mht" => new MhtFileAdapter(),
            "xml" => new SpreadsheetXmlFileAdapter(),
            _ => throw new ArgumentOutOfRangeException(nameof(format))
        };
        var workbook = new Workbook("Book1");
        var sheet = workbook.AddSheet("Sheet1");
        var anchor = new CellAddress(sheet.Id, 1, 1);
        sheet.SetFormula(anchor, "SEQUENCE(2,2)");
        sheet.GetCell(anchor)!.Value = new NumberValue(1);
        sheet.SetSpillRange(anchor, new RangeValue(new ScalarValue[,]
        {
            { new NumberValue(1), new NumberValue(2) },
            { new NumberValue(3), new NumberValue(4) }
        }, 1, 1));

        using var stream = new MemoryStream();
        adapter.Save(workbook, stream);
        stream.Position = 0;
        var loaded = adapter.Load(stream).Sheets[0];

        loaded.GetValue(1, 2).Should().Be(new NumberValue(2));
        loaded.GetValue(2, 1).Should().Be(new NumberValue(3));
        loaded.GetValue(2, 2).Should().Be(new NumberValue(4));
    }
}
