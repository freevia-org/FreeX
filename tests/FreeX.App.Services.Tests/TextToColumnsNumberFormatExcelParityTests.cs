using FreeX.App.Presentation.TextToColumns;
using FreeX.Core.Model;
using FluentAssertions;

namespace FreeX.App.Services.Tests;

/// <summary>
/// Text to Columns gives each converted field the number format typing it would. Results recorded
/// from Excel through COM (Range.TextToColumns, comma-delimited, General columns).
/// </summary>
public sealed class TextToColumnsNumberFormatExcelParityTests
{
    [Theory]
    [InlineData("007,1e3,50%,$1", new[] { "General", "0.00E+00", "0%", "$#,##0_);[Red]($#,##0)" }, new[] { 7, 1000, 0.5, 1 })]
    [InlineData("3:30 PM,1:30,12:00:30", new[] { "h:mm AM/PM", "h:mm", "h:mm:ss" }, new[] { 0.6458333333333334, 0.0625, 0.5003472222222223 })]
    [InlineData("Jan 5,5-Jan", new[] { "d-mmm", "d-mmm" }, new double[] { 0, 0 })]
    [InlineData("12.5%,$1.50", new[] { "0.00%", "$#,##0.00_);[Red]($#,##0.00)" }, new[] { 0.125, 1.5 })]
    public void ConvertedFieldsGetTheFormatTypingThemWouldGive(string source, string[] expectedFormats, double[] expectedValues)
    {
        using var culture = TestCultureScope.CurrentCulture("en-US");
        using var session = Split(source, out var sheet);

        for (var index = 0; index < expectedFormats.Length; index++)
        {
            var address = new CellAddress(sheet.Id, 1, (uint)index + 1);
            var cell = sheet.GetCell(address)!;
            var format = session.Workbook.GetStyle(cell.StyleId).NumberFormat;
            (string.IsNullOrEmpty(format) ? "General" : format).Should().Be(expectedFormats[index], $"field {index + 1}");
            if (expectedValues[index] != 0)
                Serial(sheet.GetValue(address)).Should().BeApproximately(expectedValues[index], 1e-9);
        }
    }

    [Fact]
    public void AnElapsedTimePast24HoursBecomesATime()
    {
        using var culture = TestCultureScope.CurrentCulture("en-US");
        using var session = Split("25:00,x", out var sheet);

        var cell = sheet.GetCell(CellAddress.Parse("A1", sheet.Id))!;
        Serial(cell.Value).Should().BeApproximately(25d / 24, 1e-9);
        session.Workbook.GetStyle(cell.StyleId).NumberFormat.Should().Be("[h]:mm:ss");
    }

    [Fact]
    public void AFormattedDestinationKeepsItsOwnFormat()
    {
        using var culture = TestCultureScope.CurrentCulture("en-US");
        using var session = new WorkbookSessionFactory().CreateNew(240, 320);
        var sheet = session.ActiveSheet;
        var keep = session.Workbook.RegisterStyle(new CellStyle { NumberFormat = "0.000" });
        sheet.SetStyleOnly(1, 2, keep);
        sheet.SetCell(CellAddress.Parse("A1", sheet.Id), Cell.FromValue(new TextValue("x,50%")));

        session.ExecuteTextToColumns(GridRange.Parse("A1:A1", sheet.Id),
            new TextToColumnsDialogResult(TextToColumnsDelimiterKind.Comma, ",", Destination: CellAddress.Parse("A1", sheet.Id))).Success.Should().BeTrue();

        var cell = sheet.GetCell(CellAddress.Parse("B1", sheet.Id))!;
        cell.Value.Should().Be(new NumberValue(0.5));
        session.Workbook.GetStyle(cell.StyleId).NumberFormat.Should().Be("0.000");
    }

    [Fact]
    public void UndoRestoresTheSourceAndClearsTheFormats()
    {
        using var culture = TestCultureScope.CurrentCulture("en-US");
        using var session = Split("a,50%", out var sheet);

        session.UndoLastEdit();

        sheet.GetValue(CellAddress.Parse("A1", sheet.Id)).Should().Be(new TextValue("a,50%"));
        sheet.GetCell(CellAddress.Parse("B1", sheet.Id)).Should().BeNull();
    }

    private static WorkbookSession Split(string source, out Sheet sheet)
    {
        var session = new WorkbookSessionFactory().CreateNew(240, 320);
        sheet = session.ActiveSheet;
        var a1 = CellAddress.Parse("A1", sheet.Id);
        sheet.SetCell(a1, Cell.FromValue(new TextValue(source)));
        session.ExecuteTextToColumns(GridRange.Parse("A1:A1", sheet.Id),
            new TextToColumnsDialogResult(TextToColumnsDelimiterKind.Comma, ",", Destination: a1)).Success.Should().BeTrue();
        return session;
    }

    private static double Serial(ScalarValue value) => value switch
    {
        NumberValue number => number.Value,
        DateTimeValue dateTime => dateTime.Value,
        _ => double.NaN,
    };
}
