using System.IO.Compression;
using System.Xml.Linq;
using FluentAssertions;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.Core.IO.Tests;

public sealed class XlsxTextBoxRunEditTests
{
    private static readonly XNamespace Drawing = "http://schemas.openxmlformats.org/drawingml/2006/main";
    private static readonly XNamespace SpreadsheetDrawing = "http://schemas.openxmlformats.org/drawingml/2006/spreadsheetDrawing";

    [Fact]
    public void AppendAndUndo_PreserveUnchangedRichRuns()
    {
        var workbook = new Workbook("Fixture");
        var sheet = workbook.AddSheet("Sheet1");
        sheet.TextBoxes.Add(new TextBoxModel { Name = "TextBox 1", Text = "BoldRed" });
        using var source = new MemoryStream();
        var adapter = new XlsxFileAdapter();
        adapter.Save(workbook, source);
        source.Position = 0;
        using (var zip = new ZipArchive(source, ZipArchiveMode.Update, leaveOpen: true))
        {
            var entry = zip.GetEntry("xl/drawings/drawing1.xml")!;
            XDocument xml;
            using (var stream = entry.Open())
                xml = XDocument.Load(stream);
            var paragraph = xml.Descendants(SpreadsheetDrawing + "txBody").Single().Element(Drawing + "p")!;
            paragraph.Elements().Where(e => e.Name == Drawing + "r" || e.Name == Drawing + "fld").Remove();
            var end = paragraph.Element(Drawing + "endParaRPr");
            var runs = new[]
            {
                new XElement(Drawing + "r", new XElement(Drawing + "rPr", new XAttribute("b", "1")), new XElement(Drawing + "t", "Bold")),
                new XElement(Drawing + "r", new XElement(Drawing + "rPr", new XElement(Drawing + "solidFill", new XElement(Drawing + "srgbClr", new XAttribute("val", "FF0000")))), new XElement(Drawing + "t", "Red"))
            };
            foreach (var run in runs)
                if (end is null) paragraph.Add(run); else end.AddBeforeSelf(run);
            entry.Delete();
            using var output = zip.CreateEntry("xl/drawings/drawing1.xml").Open();
            xml.Save(output);
        }

        source.Position = 0;
        var loaded = adapter.Load(source);
        var loadedSheet = loaded.Sheets[0];
        var box = loadedSheet.TextBoxes.Single();
        var context = new CommandContext(loaded);
        var command = new SetTextBoxTextCommand(loadedSheet.Id, box.Id, "BoldRed!");
        command.Apply(context).Success.Should().BeTrue();
        var appended = AssertRuns(loaded, "Red!");
        using var appendedStream = new MemoryStream(appended);
        var reloaded = adapter.Load(appendedStream);
        var reloadedSheet = reloaded.Sheets[0];
        var reloadedBox = reloadedSheet.TextBoxes.Single();
        new SetTextBoxTextCommand(reloadedSheet.Id, reloadedBox.Id, "BoldRed")
            .Apply(new CommandContext(reloaded)).Success.Should().BeTrue();
        AssertRuns(reloaded, "Red");
        command.Revert(context);
        AssertRuns(loaded, "Red");

        byte[] AssertRuns(Workbook model, string secondText)
        {
            using var saved = new MemoryStream();
            adapter.Save(model, saved);
            saved.Position = 0;
            using var zip = new ZipArchive(saved, ZipArchiveMode.Read);
            using var drawing = zip.GetEntry("xl/drawings/drawing1.xml")!.Open();
            var body = XDocument.Load(drawing).Descendants(SpreadsheetDrawing + "txBody").Single();
            var runs = body.Descendants(Drawing + "r").ToArray();
            runs.Should().HaveCount(2);
            runs[0].Element(Drawing + "t")!.Value.Should().Be("Bold");
            runs[0].Element(Drawing + "rPr")!.Attribute("b")!.Value.Should().Be("1");
            runs[1].Element(Drawing + "t")!.Value.Should().Be(secondText);
            runs[1].Descendants(Drawing + "srgbClr").Single().Attribute("val")!.Value.Should().Be("FF0000");
            return saved.ToArray();
        }
    }

    private sealed class CommandContext(Workbook workbook) : ICommandContext
    {
        public Workbook Workbook => workbook;
        public Sheet GetSheet(SheetId sheetId) =>
            Workbook.GetSheet(sheetId) ?? throw new KeyNotFoundException($"Sheet {sheetId} not found");
    }
}
