using System.Text;
using System.Text.RegularExpressions;
using FluentAssertions;
using FreeX.Core.Model;

namespace FreeX.Core.IO.Tests;

/// <summary>
/// FreeX 0.9.x saved every Excel chart as keeping its automatic title, so an untitled chart with
/// several series showed "Chart Title" where Excel shows none. Such files have no
/// AutoTitleKeptFromTitleElement field; on them the flag is dropped from charts with several series
/// and no title text.
/// </summary>
public sealed class NativeJsonLegacyAutomaticTitleTests
{
    [Theory]
    [InlineData("A1:C4", false, false)]
    [InlineData("A1:B4", false, true)]
    [InlineData("A1:C4", true, true)]
    public void Load_AutomaticTitleFlag_FollowsTheFileVersion(string dataRange, bool savedByThisVersion, bool expected)
    {
        var json = SaveChart(dataRange, title: null);
        if (!savedByThisVersion)
            json = RemoveNewField(json);

        LoadChart(json).AutoTitleKept.Should().Be(expected);
    }

    [Fact]
    public void Load_LegacyChartWithTitleText_KeepsTheFlag()
    {
        LoadChart(RemoveNewField(SaveChart("A1:C4", title: "Sales"))).AutoTitleKept.Should().BeTrue();
    }

    [Fact]
    public void Save_ChartWithoutAutomaticTitle_DoesNotWriteTheField()
    {
        var workbook = new Workbook("Plain");
        var sheet = workbook.AddSheet("Data");
        sheet.Charts.Add(new ChartModel { DataRange = GridRange.Parse("A1:C4", sheet.Id) });
        using var stream = new MemoryStream();
        new NativeJsonAdapter().Save(workbook, stream);

        Encoding.UTF8.GetString(stream.ToArray()).Should().NotContain("AutoTitleKeptFromTitleElement");
    }

    private static string SaveChart(string dataRange, string? title)
    {
        var workbook = new Workbook("Titles");
        var sheet = workbook.AddSheet("Data");
        sheet.SetCell(new CellAddress(sheet.Id, 1, 2), new TextValue("North"));
        sheet.SetCell(new CellAddress(sheet.Id, 1, 3), new TextValue("South"));
        for (uint row = 2; row <= 4; row++)
        {
            sheet.SetCell(new CellAddress(sheet.Id, row, 1), new TextValue("Q" + row));
            sheet.SetCell(new CellAddress(sheet.Id, row, 2), new NumberValue(row));
            sheet.SetCell(new CellAddress(sheet.Id, row, 3), new NumberValue(row * 2));
        }

        sheet.Charts.Add(new ChartModel
        {
            DataRange = GridRange.Parse(dataRange, sheet.Id),
            FirstRowIsHeader = true,
            FirstColIsCategories = true,
            AutoTitleKept = true,
            Title = title
        });
        using var stream = new MemoryStream();
        new NativeJsonAdapter().Save(workbook, stream);
        var json = Encoding.UTF8.GetString(stream.ToArray());
        json.Should().Contain("\"AutoTitleKeptFromTitleElement\":true");
        return json;
    }

    private static string RemoveNewField(string json) =>
        Regex.Replace(json, "\"AutoTitleKeptFromTitleElement\":true,?", "");

    private static ChartModel LoadChart(string json) =>
        new NativeJsonAdapter().Load(new MemoryStream(Encoding.UTF8.GetBytes(json))).GetSheetAt(0).Charts.Single();
}
