namespace FreeW.Core.Model.Tests;

/// <summary>
/// Render-only resolution of an imported <c>w:style w:type="table"</c> definition: band sizes, the
/// <c>w:tblLook</c> gates, and the conditional-format precedence.
/// </summary>
public class ImportedTableStyleTests
{
    private const string Ns = "xmlns:w=\"http://schemas.openxmlformats.org/wordprocessingml/2006/main\"";

    [Fact]
    public void ConditionalCellBorders_CascadeByEdgeAndRespectDirectRemovals()
    {
        var styles = new Dictionary<string, DocumentStyle>
        {
            ["Base"] = new()
            {
                Id = "Base", Name = "Base", Type = StyleType.Table,
                PreservedTableStyleXml = $"<w:style {Ns}><w:tcPr><w:tcBorders><w:left w:val=\"single\" w:color=\"112233\"/></w:tcBorders></w:tcPr>"
                    + "<w:tblStylePr w:type=\"firstRow\"><w:tcPr><w:tcBorders><w:bottom w:val=\"double\" w:sz=\"16\" w:color=\"ABCDEF\"/></w:tcBorders></w:tcPr></w:tblStylePr></w:style>"
            },
            ["Child"] = new()
            {
                Id = "Child", Name = "Child", Type = StyleType.Table, BasedOnStyleId = "Base",
                PreservedTableStyleXml = $"<w:style {Ns}><w:tblStylePr w:type=\"firstRow\"><w:tcPr><w:tcBorders><w:top w:val=\"single\"/><w:left w:val=\"nil\"/></w:tcBorders></w:tcPr></w:tblStylePr>"
                    + "<w:tblStylePr w:type=\"lastRow\"><w:tcPr><w:tcBorders><w:bottom w:val=\"none\"/></w:tcBorders></w:tcPr></w:tblStylePr></w:style>"
            }
        };
        var style = ImportedTableStyle.TryResolve(styles, "Child")!;
        var look = new TableFormatting { HeaderRow = true, LastRow = true };
        var first = style.ResolveCell(look, 0, 3, 0, 1, 2);
        first.Borders!.Bottom.Should().Be(new CellBorderEdge(BorderLineStyle.Double, "#ABCDEF", 2));
        first.Borders.Top.Should().NotBeNull();
        first.Borders.NoLeft.Should().BeTrue();
        first.Borders.Left.Should().BeNull();
        var direct = first.ApplyCellBorders(new CellBorders { NoTop = true, Left = new CellBorderEdge() })!;
        direct.NoTop.Should().BeTrue();
        direct.Top.Should().BeNull();
        direct.NoLeft.Should().BeFalse();
        direct.Left.Should().NotBeNull();
        direct.Bottom.Should().Be(first.Borders.Bottom);
        style.ResolveCell(look, 1, 3, 0, 1, 2).Borders!.Bottom.Should().BeNull();
        var last = style.ResolveCell(look, 2, 3, 0, 1, 2).Borders!;
        last.NoBottom.Should().BeTrue();
        last.Left.Should().NotBeNull();
        style.ResolveCell(new TableFormatting(), 0, 3, 0, 1, 2).Borders!.NoLeft.Should().BeFalse();
    }

    [Fact]
    public void ConditionalRunProperties_CascadeByPropertyAndRetainExplicitResets()
    {
        var styles = new Dictionary<string, DocumentStyle>
        {
            ["Base"] = new()
            {
                Id = "Base", Name = "Base", Type = StyleType.Table,
                PreservedTableStyleXml = $"<w:style {Ns}><w:rPr><w:rFonts w:ascii=\"Arial\" w:eastAsia=\"Gothic\"/><w:sz w:val=\"24\"/><w:b/><w:u w:val=\"single\"/></w:rPr></w:style>"
            },
            ["Child"] = new()
            {
                Id = "Child", Name = "Child", Type = StyleType.Table, BasedOnStyleId = "Base",
                PreservedTableStyleXml = $"<w:style {Ns}><w:tblStylePr w:type=\"band1Horz\"><w:rPr><w:sz w:val=\"30\"/><w:i/></w:rPr></w:tblStylePr>"
                    + "<w:tblStylePr w:type=\"firstRow\"><w:rPr><w:b w:val=\"0\"/><w:u w:val=\"none\"/><w:spacing w:val=\"0\"/><w:vertAlign w:val=\"baseline\"/></w:rPr></w:tblStylePr></w:style>"
            }
        };
        var style = ImportedTableStyle.TryResolve(styles, "Child")!;
        var look = new TableFormatting { HeaderRow = true, BandedRows = true };
        var header = style.ResolveCell(look, 0, 3, 0, 1, 1);
        var effective = header.ApplyRunFormatting(RunFormatting.Default with
        {
            CharacterSpacingPt = 2, VerticalAlign = VerticalAlign.Superscript
        });
        effective.FontFamily.Should().Be("Arial");
        effective.EastAsiaFontFamily.Should().Be("Gothic");
        effective.FontSizePt.Should().Be(12);
        effective.Bold.Should().BeFalse();
        effective.Underline.Should().BeFalse();
        effective.ExplicitlyOff.Should().HaveFlag(RunToggleOverrides.Bold).And.HaveFlag(RunToggleOverrides.Underline);
        effective.CharacterSpacingPt.Should().Be(0);
        effective.VerticalAlign.Should().Be(VerticalAlign.Baseline);
        var band = style.ResolveCell(look, 1, 3, 0, 1, 1).ApplyRunFormatting(RunFormatting.Default);
        band.FontSizePt.Should().Be(15);
        band.Bold.Should().BeTrue();
        band.Italic.Should().BeTrue();
        band.Underline.Should().BeTrue();
    }

    private static ImportedTableStyle Resolve(string tblPr)
    {
        var styles = new Dictionary<string, DocumentStyle>
        {
            ["Bands"] = new()
            {
                Id = "Bands",
                Name = "Bands",
                Type = StyleType.Table,
                PreservedTableStyleXml =
                    $"<w:style {Ns} w:type=\"table\" w:styleId=\"Bands\">{tblPr}"
                    + "<w:tblStylePr w:type=\"firstRow\"><w:tcPr><w:shd w:val=\"clear\" w:fill=\"111111\"/></w:tcPr></w:tblStylePr>"
                    + "<w:tblStylePr w:type=\"band1Horz\"><w:tcPr><w:shd w:val=\"clear\" w:fill=\"AAAAAA\"/></w:tcPr></w:tblStylePr>"
                    + "<w:tblStylePr w:type=\"band2Horz\"><w:tcPr><w:shd w:val=\"clear\" w:fill=\"BBBBBB\"/></w:tcPr></w:tblStylePr>"
                    + "<w:tblStylePr w:type=\"band1Vert\"><w:tcPr><w:shd w:val=\"clear\" w:fill=\"CCCCCC\"/></w:tcPr></w:tblStylePr>"
                    + "</w:style>"
            }
        };
        return ImportedTableStyle.TryResolve(styles, "Bands")!;
    }

    private static string? Fill(ImportedTableStyle style, TableFormatting look, int row, int column = 1) =>
        style.ResolveCell(look, row, rowCount: 6, column, gridSpan: 1, gridColumnCount: 3).FillHex;

    [Fact]
    public void OmittedBandSize_DefaultsToOneRowAndOneColumnPerBand()
    {
        var style = Resolve(tblPr: string.Empty);
        var look = new TableFormatting { HeaderRow = true, BandedRows = true };

        style.RowBandSize.Should().Be(1);
        style.ColumnBandSize.Should().Be(1);
        Fill(style, look, row: 0).Should().Be("#111111");
        Fill(style, look, row: 1).Should().Be("#AAAAAA", "the first body row is band 1");
        Fill(style, look, row: 2).Should().Be("#BBBBBB");
        Fill(style, look, row: 3).Should().Be("#AAAAAA");
    }

    [Fact]
    public void DeclaredBandSize_GroupsRowsPerBand()
    {
        var style = Resolve("<w:tblPr><w:tblStyleRowBandSize w:val=\"2\"/></w:tblPr>");
        var look = new TableFormatting { BandedRows = true };

        new[] { 0, 1, 2, 3, 4 }.Select(row => Fill(style, look, row))
            .Should().Equal("#AAAAAA", "#AAAAAA", "#BBBBBB", "#BBBBBB", "#AAAAAA");
    }

    [Fact]
    public void TblLook_GatesBandsAndOnlyDefinedConditionsPaint()
    {
        var style = Resolve(tblPr: string.Empty);

        Fill(style, new TableFormatting { BandedRows = false }, row: 1)
            .Should().BeNull("w:tblLook noHBand suppresses horizontal bands");
        Fill(style, new TableFormatting { BandedColumns = true }, row: 1, column: 0).Should().Be("#CCCCCC");
        Fill(style, new TableFormatting { BandedColumns = true }, row: 1, column: 1)
            .Should().BeNull("the style defines no band2Vert formatting");
        Fill(style, new TableFormatting { BandedRows = true, BandedColumns = true }, row: 0, column: 0)
            .Should().Be("#AAAAAA", "horizontal bands outrank vertical bands");
    }
}
