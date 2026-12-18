using FreeX.Core.Model;

namespace FreeX.Core.IO.Tests;

public sealed class CrossSheetSparklineNativeTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void NativeAndXlsxRetainSourceAndDateAxisAcrossSheetOrder(bool sourceFirst)
    {
        var workbook = new Workbook("Sparklines");
        Sheet host;
        Sheet source;
        if (sourceFirst)
        {
            source = workbook.AddSheet("Source List");
            host = workbook.AddSheet("Dashboard");
        }
        else
        {
            host = workbook.AddSheet("Dashboard");
            source = workbook.AddSheet("Source List");
        }
        var dates = workbook.AddSheet("Dates");
        source.SetCell(new CellAddress(source.Id, 1, 1), new NumberValue(42));
        host.Sparklines.Add(new SparklineModel
        {
            Location = new CellAddress(host.Id, 2, 2),
            DataRange = GridRange.Parse("A1:C1", source.Id),
            DateAxisRange = GridRange.Parse("A1:C1", dates.Id),
            Kind = SparklineKind.Line
        });

        foreach (IFileAdapter adapter in new IFileAdapter[] { new NativeJsonAdapter(), new XlsxFileAdapter() })
        {
            using var stream = new MemoryStream();
            adapter.Save(workbook, stream);
            stream.Position = 0;
            var loaded = adapter.Load(stream);
            var loadedHost = loaded.GetSheet("Dashboard")!;
            var sparkline = Assert.Single(loadedHost.Sparklines);
            Assert.Equal(loadedHost.Id, sparkline.Location.Sheet);
            Assert.Equal(loaded.GetSheet("Source List")!.Id, sparkline.DataRange.Start.Sheet);
            Assert.Equal(loaded.GetSheet("Source List")!.Id, sparkline.DataRange.End.Sheet);
            Assert.Equal(loaded.GetSheet("Dates")!.Id, sparkline.DateAxisRange!.Value.Start.Sheet);
            Assert.Equal(42, Assert.IsType<NumberValue>(loaded.GetSheet("Source List")!.GetValue(1, 1)).Value);
        }
    }
}
