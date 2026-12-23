using System.Text;
using FreeX.Core.Commands;
using FreeX.Core.Model;
using FluentAssertions;

namespace FreeX.App.Avalonia.Tests;

public sealed class ClipboardHtmlMultiAreaTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void SerializeAreas_CompactsRangesAndPreservesMergesStylesAndUtf8(bool sideBySide)
    {
        var workbook = new Workbook("Book1");
        var sheet = workbook.AddSheet("Sheet1");
        CellAddress Address(uint row, uint col) => new(sheet.Id, row, col);
        var first = new GridRange(Address(1, 1), Address(1, 2));
        var last = sideBySide
            ? new GridRange(Address(1, 5), Address(1, 5))
            : new GridRange(Address(5, 1), Address(5, 1));
        sheet.AddMergedRegion(first);
        var style = new CellStyle { Bold = true, FillColor = new CellColor(170, 187, 204) };
        var firstViewport = new ViewportModel(
            [new DisplayCell(1, 1, new TextValue("café"), "café", null, default, null, style),
             new DisplayCell(1, 3, new TextValue("Unselected"), "Unselected", null, default, null)],
            [], []);
        var lastViewport = new ViewportModel(
            [new DisplayCell(last.Start.Row, last.Start.Col, new TextValue("日本語"), "日本語", null, default, null)],
            [], []);

        var payload = ClipboardHtmlSerializer.SerializeAreas(
            [(first, firstViewport), (last, lastViewport)], sideBySide, sheet, workbook.Theme);

        payload.Should().NotBeNull();
        var html = payload!.Fragment;
        html.Should().Contain("colspan=\"2\"").And.Contain("font-weight:bold;")
            .And.Contain("background-color:#AABBCC").And.NotContain("Unselected");
        html.IndexOf("café", StringComparison.Ordinal).Should().BeLessThan(html.IndexOf("日本語", StringComparison.Ordinal));
        html.Split("<tr>").Length.Should().Be(sideBySide ? 2 : 3);
        var bytes = Encoding.UTF8.GetBytes(payload.CfHtml);
        int Offset(string name) => int.Parse(payload.CfHtml.Split("\r\n")
            .Single(line => line.StartsWith(name, StringComparison.Ordinal))[name.Length..]);
        var start = Offset("StartFragment:");
        var end = Offset("EndFragment:");
        Encoding.UTF8.GetString(bytes, start, end - start).Should().Be(html);
    }

    [Fact]
    public void SerializeAreas_EmptyAndSingleArea_MatchExistingContract()
    {
        var workbook = new Workbook("Book1");
        var sheet = workbook.AddSheet("Sheet1");
        var address = new CellAddress(sheet.Id, 1, 1);
        var range = new GridRange(address, address);
        var viewport = new ViewportModel(
            [new DisplayCell(1, 1, new NumberValue(42), "42", null, default, null)], [], []);

        ClipboardHtmlSerializer.SerializeAreas([], true, sheet, workbook.Theme).Should().BeNull();
        ClipboardHtmlSerializer.SerializeAreas([(range, viewport)], true, sheet, workbook.Theme)
            .Should().Be(ClipboardHtmlSerializer.Serialize(viewport, sheet, range, workbook.Theme));
    }
}
