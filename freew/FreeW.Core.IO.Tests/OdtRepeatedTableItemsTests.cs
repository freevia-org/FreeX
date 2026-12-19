using System.IO;
using System.IO.Compression;
using System.Text;

namespace FreeW.Core.IO.Tests;

public sealed class OdtRepeatedTableItemsTests
{
    [Fact]
    public void RepeatedRowsAndCells_RoundTripAsIndependentCells()
    {
        using var input = Package("""
            <table:table table:name="T">
              <table:table-row table:number-rows-repeated="3">
                <table:table-cell table:number-columns-repeated="2"><text:p>repeat</text:p></table:table-cell>
                <table:table-cell><text:p>last</text:p></table:table-cell>
              </table:table-row>
              <table:table-row><table:table-cell><text:p>tail</text:p></table:table-cell></table:table-row>
            </table:table>
            """);
        var adapter = OdtFileAdapter.Odt();
        var doc = adapter.Load(input);
        var table = doc.Blocks.OfType<Table>().Single();
        table.Rows.Should().HaveCount(4);
        foreach (var row in table.Rows.Take(3))
            row.Cells.Select(c => c.Paragraphs.Single().PlainText).Should().Equal("repeat", "repeat", "last");
        table.Rows[0].Cells[0].Should().NotBeSameAs(table.Rows[1].Cells[0]);
        table.Rows[0].Cells[0].Should().NotBeSameAs(table.Rows[0].Cells[1]);

        using var saved = new MemoryStream();
        adapter.Save(doc, saved);
        saved.Position = 0;
        var reloaded = adapter.Load(saved).Blocks.OfType<Table>().Single();
        reloaded.Rows.Select(r => string.Join("|", r.Cells.Select(c => c.Paragraphs.Single().PlainText)))
            .Should().Equal("repeat|repeat|last", "repeat|repeat|last", "repeat|repeat|last", "tail");
    }

    [Fact]
    public void RepeatedRows_AdvanceVerticalMergeState()
    {
        using var input = Package("""
            <table:table table:name="T">
              <table:table-row><table:table-cell table:number-rows-spanned="3"><text:p>top</text:p></table:table-cell></table:table-row>
              <table:table-row table:number-rows-repeated="2"><table:covered-table-cell/></table:table-row>
            </table:table>
            """);
        var table = OdtFileAdapter.Odt().Load(input).Blocks.OfType<Table>().Single();
        table.Rows.Select(r => r.Cells.Single().VerticalMerge).Should().Equal(
            VerticalMergeState.Restart, VerticalMergeState.Continue, VerticalMergeState.Continue);
    }

    [Theory]
    [InlineData("2000000000", "1")]
    [InlineData("1000", "1000")]
    [InlineData("1", "2147483648")]
    [InlineData("0", "1")]
    [InlineData("-1", "1")]
    [InlineData("bad", "1")]
    public void InvalidOrExcessiveRepeats_AreRejected(string rows, string cells)
    {
        using var input = Package($"""
            <table:table table:name="T">
              <table:table-row table:number-rows-repeated="{rows}">
                <table:table-cell table:number-columns-repeated="{cells}"><text:p>x</text:p></table:table-cell>
              </table:table-row>
            </table:table>
            """);
        var act = () => OdtFileAdapter.Odt().Load(input);
        act.Should().Throw<InvalidDataException>();
    }

    [Fact]
    public void RepeatedLargeContent_IsRejectedBeforeExpansion()
    {
        using var input = Package($"""
            <table:table table:name="T"><table:table-row table:number-rows-repeated="1000">
              <table:table-cell><text:p>{new string('x', 100_000)}</text:p></table:table-cell>
            </table:table-row></table:table>
            """);
        var act = () => OdtFileAdapter.Odt().Load(input);
        act.Should().Throw<InvalidDataException>();
    }

    private static MemoryStream Package(string table)
    {
        var stream = new MemoryStream();
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        using (var writer = new StreamWriter(zip.CreateEntry("content.xml").Open(), Encoding.UTF8))
            writer.Write($"""
                <office:document-content xmlns:office="urn:oasis:names:tc:opendocument:xmlns:office:1.0"
                  xmlns:text="urn:oasis:names:tc:opendocument:xmlns:text:1.0"
                  xmlns:table="urn:oasis:names:tc:opendocument:xmlns:table:1.0">
                  <office:body><office:text>{table}</office:text></office:body>
                </office:document-content>
                """);
        stream.Position = 0;
        return stream;
    }
}
