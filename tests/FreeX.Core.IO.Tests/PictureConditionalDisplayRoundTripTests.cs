using FreeX.Core.IO;
using FluentAssertions;
using FreeX.Core.Model;

namespace FreeX.Core.IO.Tests;

public sealed class PictureConditionalDisplayRoundTripTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void PictureConditionalDisplaySurvivesRoundTrip(bool xlsx)
    {
        var workbook = new Workbook("Book");
        var sheet = workbook.AddSheet("Sheet1");
        var cell = new PictureCellSnapshot(0, 0, "42", IsNumericOrDate: true)
        {
            ConditionalIcon = new("3TrafficLights1", 2, 3, true),
            ConditionalDataBar = new(0, 0.6, new RgbColor(10, 20, 30), true, true, false,
                true, 0.5, new RgbColor(40, 50, 60), new RgbColor(1, 2, 3), new RgbColor(4, 5, 6), true)
        };
        sheet.Pictures.Add(new PictureModel
        {
            Kind = PictureKind.CellRangeSnapshot, Anchor = new(sheet.Id, 3, 3),
            Width = 100, Height = 40, SourceRowCount = 1, SourceColumnCount = 1, Cells = { cell }
        });
        IFileAdapter adapter = xlsx ? new XlsxFileAdapter() : new NativeJsonAdapter();
        using var stream = new MemoryStream();
        adapter.Save(workbook, stream);
        stream.Position = 0;
        var loaded = adapter.Load(stream).GetSheetAt(0).Pictures.Single().Cells.Single();
        loaded.IsNumericOrDate.Should().BeTrue();
        loaded.ConditionalIcon.Should().Be(cell.ConditionalIcon);
        loaded.ConditionalDataBar.Should().Be(cell.ConditionalDataBar);
    }
}
