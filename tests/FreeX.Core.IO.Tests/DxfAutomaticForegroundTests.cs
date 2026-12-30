using FluentAssertions;
using System.Xml.Linq;
namespace FreeX.Core.IO.Tests;
/// <summary>
/// A dxf whose solid fill has an automatic foreground names no fill when the background is the
/// window color Excel writes beside it (a filter by automatic font color), but a real background
/// color there, as other writers save a conditional format's fill, stays the fill.
/// </summary>
public sealed class DxfAutomaticForegroundTests
{
    static readonly XNamespace M = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    static Model.CellStyle Read(string fill) => XlsxDifferentialStyleReader.ReadDifferentialStyle(XElement.Parse($"<dxf xmlns=\"{M}\"><fill><patternFill patternType=\"solid\">{fill}</patternFill></fill></dxf>"), M);
    [Fact]
    public void AutomaticForeground_NamesNoFillOnlyBesideTheWindowColor()
    {
        Read("<fgColor auto=\"1\"/><bgColor indexed=\"65\"/>").FillColor.Should().BeNull();
        Read("<fgColor auto=\"1\"/>").FillColor.Should().BeNull();
        Read("<fgColor auto=\"1\"/><bgColor rgb=\"FFFFC7CE\"/>").FillColor.Should().NotBeNull();
        Read("<fgColor rgb=\"FF000000\"/><bgColor indexed=\"65\"/>").FillColor.Should().Be(new Model.CellColor(0, 0, 0));
        Read("<fgColor rgb=\"FFFFFFFF\"/><bgColor indexed=\"65\"/>").FillColor.Should().Be(new Model.CellColor(255, 255, 255));
    }
}
