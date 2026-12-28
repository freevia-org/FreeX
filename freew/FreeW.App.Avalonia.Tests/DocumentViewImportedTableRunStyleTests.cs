using Avalonia;
using FreeW.App.Avalonia.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

public sealed class DocumentViewImportedTableRunStyleTests
{
    [Fact]
    public async Task Layout_ConditionalRunStyle_RespectsParagraphCharacterAndDirectFormatting()
    {
        await HeadlessUiThread.Run(() =>
        {
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            document.Styles["Imported"] = new DocumentStyle
            {
                Id = "Imported", Name = "Imported", Type = StyleType.Table,
                PreservedTableStyleXml = """
                    <w:style xmlns:w="http://schemas.openxmlformats.org/wordprocessingml/2006/main">
                      <w:tblStylePr w:type="firstRow"><w:rPr><w:rFonts w:ascii="Arial"/><w:sz w:val="36"/><w:b/><w:color w:val="123456"/></w:rPr></w:tblStylePr>
                      <w:tblStylePr w:type="band1Horz"><w:rPr><w:sz w:val="28"/><w:i/></w:rPr></w:tblStylePr>
                    </w:style>
                    """
            };
            document.Styles["ParagraphStyle"] = new DocumentStyle
            {
                Id = "ParagraphStyle", Name = "ParagraphStyle", Type = StyleType.Paragraph,
                Run = RunFormatting.Default with { FontSizePt = 16 }
            };
            document.Styles["CharacterStyle"] = new DocumentStyle
            {
                Id = "CharacterStyle", Name = "CharacterStyle", Type = StyleType.Character,
                Run = RunFormatting.Default with { ColorHex = "#ABCDEF" }
            };
            var table = Table.Create(3, 1);
            table.TableStyleId = "Imported";
            table.Formatting = table.Formatting with { HeaderRow = true, BandedRows = true };
            table.Rows[0].Cells[0].Paragraphs.Clear();
            var header = new Paragraph("Header");
            table.Rows[0].Cells[0].Paragraphs.Add(header);
            var styled = new Paragraph("Override") { StyleId = "ParagraphStyle" };
            styled.Runs[0].StyleId = "CharacterStyle";
            styled.Runs[0].Formatting = RunFormatting.Default with
            {
                FontSizePt = 10, ExplicitlyOff = RunToggleOverrides.Bold
            };
            header.Runs.AddRange(styled.Runs);
            var paragraph = new Paragraph("Paragraph") { StyleId = "ParagraphStyle" };
            table.Rows[1].Cells[0].Paragraphs.Clear();
            table.Rows[1].Cells[0].Paragraphs.Add(paragraph);
            document.Blocks.Add(table);
            var view = new DocumentView();
            view.LoadDocument(document);
            view.Measure(new Size(800, 4000));
            view.Arrange(new Rect(0, 0, 800, 4000));

            var formats = view.GetPlacedFormattingForBlock(0);
            formats.Should().Contain(f => f.FontFamily == "Arial" && f.FontSizePt == 18 && f.Bold && f.ColorHex == "#123456");
            formats.Should().Contain(f => f.FontSizePt == 10 && !f.Bold && f.ColorHex == "#ABCDEF");
            formats.Should().Contain(f => f.FontSizePt == 16 && f.Italic);
            header.Runs[0].Formatting.Should().Be(RunFormatting.Default);
        });
    }
}
