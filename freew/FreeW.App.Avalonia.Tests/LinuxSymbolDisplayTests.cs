using System.Linq;
using Avalonia;
using Free.Shared.Pdf;
using FreeW.App.Avalonia.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

public class LinuxSymbolDisplayTests
{
    [Fact]
    public void SymbolEncoding_MapsOnlyKnownPrivateUseGlyphsWhenEnabled()
    {
        var format = RunFormatting.Default with { SymbolFont = "Symbol" };
        Assert.Equal('\u03b1', LinuxSymbolDisplay.Glyph('\uf061', format, true));
        Assert.Equal('\u03b2', LinuxSymbolDisplay.Glyph('\uf062', format, true));
        Assert.Equal('\uf061', LinuxSymbolDisplay.Glyph('\uf061', format, false));
        Assert.Equal('\uf061', LinuxSymbolDisplay.Glyph('\uf061', RunFormatting.Default, true));
        Assert.Equal('\uf0fe', LinuxSymbolDisplay.Glyph('\uf0fe', format, true));
    }

    [Theory]
    [InlineData("Wingdings", '\uf0fc', '\u2713')]
    [InlineData("Wingdings", '\uf0fe', '\u2611')]
    [InlineData("Wingdings 2", '\uf050', '\u2713')]
    [InlineData("wingdings 2", '\uf052', '\u2611')]
    public void Dingbats_UseDirectUnicodeEquivalentsOnlyOnLinux(string font, char source, char expected)
    {
        var format = RunFormatting.Default with { SymbolFont = font };
        Assert.Equal(expected, LinuxSymbolDisplay.Glyph(source, format, true));
        Assert.Equal(source, LinuxSymbolDisplay.Glyph(source, format, false));
        var display = LinuxSymbolDisplay.Formatting(format, true);
        Assert.Equal(expected, LinuxSymbolDisplay.Glyph(source, display, true));
        Assert.Equal("DejaVu Sans", display.FontFamily);
    }

    [Fact]
    public void Dingbats_DoNotGuessUnmappedOrUnrelatedGlyphs()
    {
        var format = RunFormatting.Default with { SymbolFont = "Wingdings" };
        Assert.Equal('\uf0ff', LinuxSymbolDisplay.Glyph('\uf0ff', format, true));
        Assert.Equal('A', LinuxSymbolDisplay.Glyph('A', RunFormatting.Default with { FontFamily = "Wingdings" }, true));
        Assert.Equal('\u00ff', LinuxSymbolDisplay.Glyph('\u00ff', format, true));
        Assert.Equal('\uf0fc', LinuxSymbolDisplay.Glyph('\uf0fc', format with { SymbolFont = "Other" }, true));
    }

    [Theory]
    [InlineData("Symbol", '\u0061', '\u03b1')]
    [InlineData("Wingdings", '\u00fc', '\u2713')]
    [InlineData("Wingdings 2", '\u0050', '\u2713')]
    public void ExplicitSymbols_MapLowByteWithoutChangingOrdinaryFontText(string font, char source, char expected)
    {
        var format = RunFormatting.Default with { SymbolFont = font };
        Assert.Equal(expected, LinuxSymbolDisplay.Glyph(source, format, true));
        Assert.Equal(source, LinuxSymbolDisplay.Glyph(source, format, false));
        Assert.Equal(source, LinuxSymbolDisplay.Glyph(source, RunFormatting.Default with { FontFamily = font }, true));
    }

    [Fact]
    public async System.Threading.Tasks.Task LinuxBodyAndNotes_RenderUnicodeWithoutChangingTheModel()
    {
        if (!System.OperatingSystem.IsLinux()) return;
        var ran = await HeadlessUiThread.Run(() =>
        {
            var doc = TextDocument.CreateEmpty();
            doc.Blocks.Clear();
            var paragraph = new Paragraph();
            var format = RunFormatting.Default with { SymbolFont = "Symbol" };
            paragraph.Runs.Add(new Run("\uf061", format));
            paragraph.Runs.Add(new Run("\uf0fc", RunFormatting.Default with { SymbolFont = "Wingdings" }));
            paragraph.Runs.Add(new Run("\u0052", RunFormatting.Default with { SymbolFont = "Wingdings 2" }));
            paragraph.Runs.Add(Run.FootnoteReference(1));
            doc.Blocks.Add(paragraph);
            var note = new Footnote(1);
            note.Content.Add(new Paragraph { Runs = { new Run("\uf062", format) } });
            doc.Footnotes[1] = note;
            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(816, 4000));
            var text = string.Concat(view.BuildPdfContent().Pages.SelectMany(page => page.Ops).OfType<PdfText>().Select(op => op.Text));
            Assert.Contains("\u03b1", text);
            Assert.Contains("\u03b2", text);
            Assert.Contains("\u2713", text);
            Assert.Contains("\u2611", text);
            Assert.Equal("\uf061", paragraph.Runs[0].Text);
            Assert.Equal("\uf062", note.Content[0].Runs[0].Text);
            Assert.Equal("\u0052", paragraph.Runs[2].Text);
        });
        Assert.True(ran);
    }
}
