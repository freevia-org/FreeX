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
        // Saving replaces the package snapshot. Undo must still recover the deleted
        // run's authored formatting, including across another edit and save.
        var delete = new SetTextBoxTextCommand(loadedSheet.Id, box.Id, "Bold");
        delete.Apply(context).Success.Should().BeTrue();
        using (var deleted = new MemoryStream()) adapter.Save(loaded, deleted);
        var replace = new SetTextBoxTextCommand(loadedSheet.Id, box.Id, "Bolder");
        replace.Apply(context).Success.Should().BeTrue();
        using (var replaced = new MemoryStream()) adapter.Save(loaded, replaced);
        replace.Revert(context);
        using (var restored = new MemoryStream()) adapter.Save(loaded, restored);
        delete.Revert(context);
        AssertRuns(loaded, "Red");

        // Deleting and retyping can restore the same plain text with different
        // formatting. This must invalidate the source-copy fingerprint.
        var removeAgain = new SetTextBoxTextCommand(loadedSheet.Id, box.Id, "Bold");
        var retype = new SetTextBoxTextCommand(loadedSheet.Id, box.Id, "BoldRed");
        removeAgain.Apply(context);
        retype.Apply(context);
        ReadBody(loaded).Descendants(Drawing + "srgbClr").Should().BeEmpty();
        retype.Revert(context);
        removeAgain.Revert(context);
        AssertRuns(loaded, "Red");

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

        foreach (var (text, bold, red) in new[]
                 {
                     ("BoXldRed", "BoXld", "Red"),
                     ("BoXXRed", "BoXX", "Red"),
                     ("BRed", "B", "Red"),
                     ("BoldRxxd", "Bold", "Rxxd"),
                     ("XBoldRed", "XBold", "Red")
                 })
        {
            var edit = new SetTextBoxTextCommand(loadedSheet.Id, box.Id, text);
            edit.Apply(context).Success.Should().BeTrue();
            using var saved = new MemoryStream();
            adapter.Save(loaded, saved);
            saved.Position = 0;
            using var zip = new ZipArchive(saved, ZipArchiveMode.Read);
            using var drawing = zip.GetEntry("xl/drawings/drawing1.xml")!.Open();
            var runs = XDocument.Load(drawing).Descendants(SpreadsheetDrawing + "txBody").Single()
                .Descendants(Drawing + "r").ToArray();
            string TextOf(XElement run) => run.Element(Drawing + "t")!.Value;
            string.Concat(runs.Select(TextOf)).Should().Be(text);
            string.Concat(runs.Where(run => run.Element(Drawing + "rPr")?.Attribute("b")?.Value == "1")
                .Select(TextOf)).Should().Be(bold);
            string.Concat(runs.Where(run => run.Descendants(Drawing + "srgbClr").Any(color =>
                    color.Attribute("val")?.Value == "FF0000")).Select(TextOf)).Should().Be(red);
            edit.Revert(context);
        }

        using (var fieldSource = new MemoryStream())
        {
            fieldSource.Write(source.ToArray());
            fieldSource.Position = 0;
            using (var zip = new ZipArchive(fieldSource, ZipArchiveMode.Update, leaveOpen: true))
            {
                var entry = zip.GetEntry("xl/drawings/drawing1.xml")!;
                XDocument xml;
                using (var stream = entry.Open())
                    xml = XDocument.Load(stream);
                var paragraph = xml.Descendants(SpreadsheetDrawing + "txBody").Single().Element(Drawing + "p")!;
                var field = new XElement(Drawing + "fld",
                    new XAttribute("id", "{11111111-1111-1111-1111-111111111111}"),
                    new XAttribute("type", "slidenum"),
                    new XElement(Drawing + "rPr", new XAttribute("i", "1")),
                    new XElement(Drawing + "t", "Field"));
                paragraph.Elements(Drawing + "r").Last().AddAfterSelf(field);
                entry.Delete();
                using var output = zip.CreateEntry("xl/drawings/drawing1.xml").Open();
                xml.Save(output);
            }
            fieldSource.Position = 0;
            var withField = adapter.Load(fieldSource);
            var fieldSheet = withField.Sheets.Single();
            var fieldBox = fieldSheet.TextBoxes.Single();
            var fieldContext = new CommandContext(withField);
            new SetTextBoxTextCommand(fieldSheet.Id, fieldBox.Id, "BoXldRedField")
                .Apply(fieldContext).Success.Should().BeTrue();
            var preserved = ReadBody(withField).Descendants(Drawing + "fld").Single();
            preserved.Attribute("id")!.Value.Should().Be("{11111111-1111-1111-1111-111111111111}");
            preserved.Element(Drawing + "t")!.Value.Should().Be("Field");

            new SetTextBoxTextCommand(fieldSheet.Id, fieldBox.Id, "BoXldRedFiXeld")
                .Apply(fieldContext).Success.Should().BeTrue();
            var edited = ReadBody(withField);
            edited.Descendants(Drawing + "fld").Should().BeEmpty();
            string.Concat(edited.Descendants(Drawing + "t").Select(t => t.Value))
                .Should().Be("BoXldRedFiXeld");
            string.Concat(edited.Descendants(Drawing + "r")
                    .Where(run => run.Element(Drawing + "rPr")?.Attribute("i")?.Value == "1")
                    .Select(run => run.Element(Drawing + "t")!.Value))
                .Should().Be("FiXeld");
        }

        using (var linkedSource = new MemoryStream())
        {
            XNamespace rel = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
            XNamespace packageRel = "http://schemas.openxmlformats.org/package/2006/relationships";
            linkedSource.Write(source.ToArray());
            linkedSource.Position = 0;
            using (var zip = new ZipArchive(linkedSource, ZipArchiveMode.Update, leaveOpen: true))
            {
                var drawingEntry = zip.GetEntry("xl/drawings/drawing1.xml")!;
                XDocument drawing;
                using (var stream = drawingEntry.Open()) drawing = XDocument.Load(stream);
                drawing.Descendants(Drawing + "rPr").Last().Add(new XElement(Drawing + "hlinkClick", new XAttribute(rel + "id", "rIdTextProbe")));
                drawingEntry.Delete();
                using (var stream = zip.CreateEntry("xl/drawings/drawing1.xml").Open()) drawing.Save(stream);
                var rels = new XDocument(new XElement(packageRel + "Relationships",
                    new XElement(packageRel + "Relationship", new XAttribute("Id", "rIdTextProbe"),
                        new XAttribute("Type", rel.NamespaceName + "/hyperlink"), new XAttribute("Target", "https://example.com/text"),
                        new XAttribute("TargetMode", "External"))));
                using var newRelStream = zip.CreateEntry("xl/drawings/_rels/drawing1.xml.rels").Open();
                rels.Save(newRelStream);
            }
            linkedSource.Position = 0;
            var linked = adapter.Load(linkedSource);
            var linkedSheet = linked.Sheets.Single();
            var linkedBox = linkedSheet.TextBoxes.Single();
            var linkedContext = new CommandContext(linked);
            var removeLink = new SetTextBoxTextCommand(linkedSheet.Id, linkedBox.Id, "Bold");
            removeLink.Apply(linkedContext);
            using (var deleted = new MemoryStream()) adapter.Save(linked, deleted);
            removeLink.Revert(linkedContext);
            using var restored = new MemoryStream();
            adapter.Save(linked, restored);
            restored.Position = 0;
            using var result = new ZipArchive(restored, ZipArchiveMode.Read);
            using var drawingStream = result.GetEntry("xl/drawings/drawing1.xml")!.Open();
            var id = (string)XDocument.Load(drawingStream).Descendants(Drawing + "hlinkClick").Single().Attribute(rel + "id")!;
            using var relStream = result.GetEntry("xl/drawings/_rels/drawing1.xml.rels")!.Open();
            XDocument.Load(relStream).Descendants(packageRel + "Relationship").Single(r => (string?)r.Attribute("Id") == id)
                .Attribute("Target")!.Value.Should().Be("https://example.com/text");

            // Both duplicate-sheet and range paste create new drawing parts. Their
            // run hyperlinks must bind in those parts rather than reuse source IDs.
            new DuplicateSheetCommand(linkedSheet.Id).Apply(linkedContext).Success.Should().BeTrue();
            new PasteTextBoxesCommand(linkedSheet.Id, new GridRange(linkedBox.Anchor, linkedBox.Anchor),
                new CellAddress(linkedSheet.Id, 20, 20), [linkedBox], transpose: false)
                .Apply(linkedContext).Success.Should().BeTrue();
            using var clonedOutput = new MemoryStream();
            adapter.Save(linked, clonedOutput);
            clonedOutput.Position = 0;
            using var clonedZip = new ZipArchive(clonedOutput, ZipArchiveMode.Read);
            var boxes = 0;
            foreach (var drawingPart in clonedZip.Entries.Where(e => e.FullName.StartsWith("xl/drawings/drawing", StringComparison.Ordinal) && e.FullName.EndsWith(".xml", StringComparison.Ordinal)))
            {
                using var partStream = drawingPart.Open();
                var part = XDocument.Load(partStream);
                var bodies = part.Descendants(SpreadsheetDrawing + "txBody").ToArray();
                if (bodies.Length == 0) continue;
                var relPath = "xl/drawings/_rels/" + drawingPart.Name + ".rels";
                using var partRelsStream = clonedZip.GetEntry(relPath)!.Open();
                var partRels = XDocument.Load(partRelsStream).Descendants(packageRel + "Relationship").ToDictionary(r => (string)r.Attribute("Id")!);
                foreach (var body in bodies)
                {
                    boxes++;
                    body.Descendants(Drawing + "srgbClr").Single().Attribute("val")!.Value.Should().Be("FF0000");
                    body.Descendants(Drawing + "rPr").First().Attribute("b")!.Value.Should().Be("1");
                    var linkId = (string)body.Descendants(Drawing + "hlinkClick").Single().Attribute(rel + "id")!;
                    partRels[linkId].Attribute("Target")!.Value.Should().Be("https://example.com/text");
                }
            }
            boxes.Should().Be(3);

            using var internalSource = new MemoryStream();
            internalSource.Write(linkedSource.ToArray());
            internalSource.Position = 0;
            using (var zip = new ZipArchive(internalSource, ZipArchiveMode.Update, leaveOpen: true))
            {
                var entry = zip.GetEntry("xl/drawings/_rels/drawing1.xml.rels")!;
                XDocument rels;
                using (var stream = entry.Open()) rels = XDocument.Load(stream);
                var link = rels.Descendants(packageRel + "Relationship").Single();
                link.SetAttributeValue("Target", "Sheet1!A1");
                link.SetAttributeValue("TargetMode", null);
                entry.Delete();
                using var streamOut = zip.CreateEntry("xl/drawings/_rels/drawing1.xml.rels").Open();
                rels.Save(streamOut);
            }
            internalSource.Position = 0;
            var internalBook = adapter.Load(internalSource);
            var originalSheet = internalBook.Sheets.Single();
            new DuplicateSheetCommand(originalSheet.Id).Apply(new CommandContext(internalBook)).Success.Should().BeTrue();
            using var internalOutput = new MemoryStream();
            adapter.Save(internalBook, internalOutput);
            internalOutput.Position = 0;
            using var internalZip = new ZipArchive(internalOutput, ZipArchiveMode.Read);
            var targets = new List<string>();
            foreach (var entry in internalZip.Entries.Where(e => e.FullName.StartsWith("xl/drawings/_rels/drawing", StringComparison.Ordinal) && e.FullName.EndsWith(".rels", StringComparison.Ordinal)))
            {
                using var stream = entry.Open();
                targets.AddRange(XDocument.Load(stream).Descendants(packageRel + "Relationship")
                    .Where(r => (string?)r.Attribute("Type") == rel.NamespaceName + "/hyperlink")
                    .Select(r => (string)r.Attribute("Target")!));
            }
            targets.Should().Contain("Sheet1!A1");
            targets.Should().Contain("'Sheet1 (2)'!A1");
        }

        XElement ReadBody(Workbook model)
        {
            using var saved = new MemoryStream();
            adapter.Save(model, saved);
            saved.Position = 0;
            using var zip = new ZipArchive(saved, ZipArchiveMode.Read);
            using var drawing = zip.GetEntry("xl/drawings/drawing1.xml")!.Open();
            return XDocument.Load(drawing).Descendants(SpreadsheetDrawing + "txBody").Single();
        }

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
