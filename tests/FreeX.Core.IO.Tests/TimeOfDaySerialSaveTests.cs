using System.IO.Compression;
using System.Text.RegularExpressions;
using FluentAssertions;
using FreeX.Core.IO;
using FreeX.Core.Model;

namespace FreeX.Core.IO.Tests;

/// <summary>
/// A typed time such as "3:45 PM" is the serial 0.65625 with no date part. Saving it to .xlsx wrote
/// -0.34375 (one day early), so desktop Excel showed the time on a negative date (#######).
/// Found by the Excel/FreeX side-by-side harness.
/// </summary>
public class TimeOfDaySerialSaveTests
{
    [Theory]
    [InlineData(0.65625)]
    [InlineData(0.5213541666666667)]
    [InlineData(0)]
    public void XlsxSave_TimeOnlySerial_WritesTheSameSerialAndReloadsIt(double serial)
    {
        var workbook = new Workbook("TimeOnly");
        var sheet = workbook.AddSheet("S1");
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new DateTimeValue(serial));

        using var stream = new MemoryStream();
        new XlsxFileAdapter().Save(workbook, stream);

        stream.Position = 0;
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen: true))
        {
            using var reader = new StreamReader(zip.GetEntry("xl/worksheets/sheet1.xml")!.Open());
            var xml = reader.ReadToEnd();
            var written = Regex.Match(xml, "r=\"A1\"[^>]*>\\s*<(?:x:)?v>([^<]+)<").Groups[1].Value;
            double.Parse(written, System.Globalization.CultureInfo.InvariantCulture)
                .Should().BeApproximately(serial, 1e-9);
        }

        stream.Position = 0;
        var reloaded = new XlsxFileAdapter().Load(stream).GetSheetAt(0).GetValue(1, 1);
        var reloadedSerial = reloaded switch
        {
            DateTimeValue d => d.Value,
            NumberValue n => n.Value,
            _ => double.NaN,
        };
        reloadedSerial.Should().BeApproximately(serial, 1e-9);
    }
}
