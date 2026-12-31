using FluentAssertions;
using FreeX.Core.Model;
using NPOI.DDF;
using NPOI.HSSF.UserModel;
using NPOI.POIFS.FileSystem;
using NPOI.SS.UserModel;

namespace FreeX.Core.IO.Tests;

/// <summary>
/// An .xls sheet's notes and drawing objects, as Excel writes them when the sheet has an embedded
/// chart: the chart is a substream of its own, BOF to EOF, between the drawing records, and the
/// notes come after everything.
/// </summary>
public sealed class XlsObjectsAfterAChartTests
{
    [Fact]
    public void NotesAndObjectsAfterAChart_AreRead()
    {
        var sheet = new LegacyXlsFileAdapter().Load(new MemoryStream(SheetWithAChart())).Sheets[0];

        sheet.Comments.Should().ContainKey(new CellAddress(sheet.Id, 2, 2)).WhoseValue.Should().Be("A note");
        sheet.DrawingShapes.Should().HaveCount(2);
        sheet.DrawingShapes.Single(shape => shape.Kind == DrawingShapeKind.Rectangle).ShapeText.Should().Be("Rect text");
        var line = sheet.DrawingShapes.Single(shape => shape.Kind == DrawingShapeKind.Line);
        line.TailArrowhead.Should().Be(new DrawingArrowhead(DrawingArrowheadType.Triangle));
        line.HeadArrowhead.Should().BeNull();
        sheet.TextBoxes.Should().ContainSingle().Which.Text.Should().Be("A text box");
    }

    [Fact]
    public void AChart_IsNotReadAsADropDown()
    {
        var sheet = new LegacyXlsFileAdapter().Load(new MemoryStream(SheetWithAChart())).Sheets[0];

        sheet.FormControls.Should().BeEmpty();
    }

    [Fact]
    public void ShapesAndTextBoxesFromAnXls_AreKeptWhenSavedAsXlsx()
    {
        var workbook = new LegacyXlsFileAdapter().Load(new MemoryStream(SheetWithAChart()));
        using var stream = new MemoryStream();
        new XlsxFileAdapter().Save(workbook, stream);

        var sheet = new XlsxFileAdapter().Load(new MemoryStream(stream.ToArray())).Sheets[0];

        sheet.DrawingShapes.Select(shape => (shape.Kind, shape.ShapeText)).Should().BeEquivalentTo(
            [(DrawingShapeKind.Rectangle, "Rect text"), (DrawingShapeKind.Line, (string?)null)]);
        var line = sheet.DrawingShapes.Single(shape => shape.Kind == DrawingShapeKind.Line);
        (line.HeadArrowhead, line.TailArrowhead).Should().Be((null, new DrawingArrowhead(DrawingArrowheadType.Triangle)));
        sheet.TextBoxes.Should().ContainSingle().Which.Text.Should().Be("A text box");
        sheet.Comments.Should().ContainKey(new CellAddress(sheet.Id, 2, 2));
    }

    [Fact]
    public void ACellEditOnASheetWithAChart_KeepsItsDrawingAndNotesAsTheyWere()
    {
        var source = SheetWithAChart();
        var adapter = new LegacyXlsFileAdapter();
        var workbook = adapter.Load(new MemoryStream(source));
        var sheet = workbook.Sheets[0];
        sheet.SetCell(new CellAddress(sheet.Id, 20, 1), new NumberValue(5));

        using var output = new MemoryStream();
        var result = adapter.SaveWithWarnings(workbook, output);

        result.Warnings.Should().BeEmpty();
        DrawingRecords(output.ToArray()).Should().Equal(DrawingRecords(source));
        var saved = adapter.Load(new MemoryStream(output.ToArray())).Sheets[0];
        saved.Comments.Should().ContainSingle().Which.Value.Should().Be("A note");
        saved.GetCell(new CellAddress(saved.Id, 20, 1))!.Value.Should().Be(new NumberValue(5));
    }

    [Fact]
    public void AChangedNoteOnASheetWithAChart_IsNamed_AndTheFileKeepsItsNote()
    {
        var source = SheetWithAChart();
        var adapter = new LegacyXlsFileAdapter();
        var workbook = adapter.Load(new MemoryStream(source));
        var sheet = workbook.Sheets[0];
        sheet.Comments[new CellAddress(sheet.Id, 2, 2)] = "Changed";

        using var output = new MemoryStream();
        var result = adapter.SaveWithWarnings(workbook, output);

        result.Warnings.Should().ContainSingle(warning => warning.Contains("notes on sheet 'Sheet1' were changed"));
        DrawingRecords(output.ToArray()).Should().Equal(DrawingRecords(source));
    }

    [Fact]
    public void AShapeWithoutText_IsRead()
    {
        using var hssf = new HSSFWorkbook();
        var drawing = (HSSFPatriarch)hssf.CreateSheet("Sheet1").CreateDrawingPatriarch();
        drawing.CreateSimpleShape(new HSSFClientAnchor(0, 0, 0, 0, 1, 1, 3, 4)).ShapeType = HSSFSimpleShape.OBJECT_TYPE_OVAL;
        using var file = new MemoryStream();
        hssf.Write(file);

        var adapter = new LegacyXlsFileAdapter();
        var sheet = adapter.Load(new MemoryStream(file.ToArray())).Sheets[0];

        sheet.DrawingShapes.Should().ContainSingle().Which.ShapeText.Should().BeNull();
        adapter.SaveWithWarnings(adapter.Load(new MemoryStream(file.ToArray())), new MemoryStream())
            .Warnings.Should().BeEmpty("the workbook was read in full, not as values only");
    }

    [Fact]
    public void AnObjectThatCannotBeRead_IsNamed_AndTheOthersAreRead()
    {
        using var hssf = new HSSFWorkbook();
        var drawing = (HSSFPatriarch)hssf.CreateSheet("Sheet1").CreateDrawingPatriarch();
        var first = drawing.CreateSimpleShape(new HSSFClientAnchor(0, 0, 0, 0, 1, 1, 3, 4));
        var second = drawing.CreateSimpleShape(new HSSFClientAnchor(0, 0, 0, 0, 4, 1, 6, 4));
        var read = new List<HSSFSimpleShape>();
        var unread = new List<string>();

        LegacyXlsFileAdapter.ReadEachDrawingObject([first, second], shape =>
        {
            if (shape == first)
                throw new NullReferenceException("as NPOI throws for a shape it cannot take apart");
            read.Add(shape);
        }, unread);

        read.Should().Equal(second);
        unread.Should().Equal("a shape");
    }

    // The sheet's drawing, note and chart records, in order, as the file has them.
    private static List<string> DrawingRecords(byte[] file)
    {
        var stream = new POIFSFileSystem(new MemoryStream(file)).CreateDocumentInputStream("Workbook");
        using var copy = new MemoryStream();
        stream.CopyTo(copy);
        var bytes = copy.ToArray();
        var records = new List<string>();
        var bofs = 0;
        for (var offset = 0; offset + 4 <= bytes.Length;)
        {
            var type = BitConverter.ToUInt16(bytes, offset);
            var length = BitConverter.ToUInt16(bytes, offset + 2);
            if (type == 0x0809)
                bofs++;
            if (bofs >= 2 && type is 0x00EC or 0x005D or 0x01B6 or 0x003C or 0x001C or 0x0809 or 0x000A)
                records.Add(type.ToString("X4", System.Globalization.CultureInfo.InvariantCulture) + ":" + Convert.ToHexString(bytes, offset + 4, length));
            offset += 4 + length;
        }
        return records;
    }

    // One sheet with, in Excel's order, a note on B2, a chart, a rectangle with text, a text box
    // and a line with an arrowhead at its end. NPOI cannot write a chart, so a drop-down stands in
    // for its drawing object, its OBJ record is replaced by a chart's, and the chart's own
    // substream is put after it.
    private static byte[] SheetWithAChart()
    {
        using var hssf = new HSSFWorkbook();
        var sheet = (HSSFSheet)hssf.CreateSheet("Sheet1");
        var helper = hssf.GetCreationHelper();
        var drawing = (HSSFPatriarch)sheet.CreateDrawingPatriarch();
        var comment = drawing.CreateCellComment(new HSSFClientAnchor(0, 0, 0, 0, 2, 0, 4, 4));
        comment.String = helper.CreateRichTextString("A note");
        comment.Author = "Tester";
        var cell = sheet.CreateRow(1).CreateCell(1);
        cell.SetCellValue(20);
        cell.CellComment = comment;
        drawing.CreateComboBox(new HSSFClientAnchor(0, 0, 0, 0, 0, 8, 5, 18));
        var rectangle = drawing.CreateSimpleShape(new HSSFClientAnchor(0, 0, 0, 0, 6, 1, 8, 4));
        rectangle.ShapeType = HSSFSimpleShape.OBJECT_TYPE_RECTANGLE;
        rectangle.String = helper.CreateRichTextString("Rect text");
        var textBox = (HSSFTextbox)drawing.CreateTextbox(new HSSFClientAnchor(0, 0, 0, 0, 6, 6, 8, 8));
        textBox.String = helper.CreateRichTextString("A text box");
        var line = drawing.CreateSimpleShape(new HSSFClientAnchor(0, 0, 0, 0, 6, 10, 8, 12));
        line.ShapeType = HSSFSimpleShape.OBJECT_TYPE_LINE;
        var options = (EscherOptRecord)typeof(HSSFShape)
            .GetMethod("GetOptRecord", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public)!
            .Invoke(line, null)!;
        options.SetEscherProperty(new EscherSimpleProperty(0x01D1, 1));

        using var written = new MemoryStream();
        hssf.Write(written);
        var file = new POIFSFileSystem(new MemoryStream(written.ToArray()));
        byte[] stream;
        using (var input = file.CreateDocumentInputStream("Workbook"))
        using (var copy = new MemoryStream())
        {
            input.CopyTo(copy);
            stream = copy.ToArray();
        }

        stream = WithAChart(stream);
        file.Root.GetEntry("Workbook").Delete();
        file.CreateDocument(new MemoryStream(stream), "Workbook");
        using var output = new MemoryStream();
        file.WriteFileSystem(output);
        return output.ToArray();
    }

    // The sheet is the last substream, so nothing after the change has an offset to move.
    private static byte[] WithAChart(byte[] stream)
    {
        var records = new List<(int Offset, ushort Type)>();
        for (var offset = 0; offset + 4 <= stream.Length;)
        {
            var type = BitConverter.ToUInt16(stream, offset);
            records.Add((offset, type));
            offset += 4 + BitConverter.ToUInt16(stream, offset + 2);
        }

        var sheetStart = records.FindIndex(1, record => record.Type == 0x0809);
        var objects = records.Skip(sheetStart).Where(record => record.Type == 0x005D).ToList();
        // The chart's substream goes right before the drawing record of the object after it.
        var next = records.FindIndex(record => record.Offset == objects[2].Offset);
        while (records[next].Type != 0x00EC)
            next--;
        var at = records[next].Offset;

        // The second object stands in for the chart: its OBJ record becomes a chart's, the common
        // object data with type 5 and its own id, then the end.
        var standIn = objects[1].Offset;
        var standInEnd = standIn + 4 + BitConverter.ToUInt16(stream, standIn + 2);
        var id = BitConverter.ToUInt16(stream, standIn + 4 + 6);
        var chartObject = new List<byte>();
        chartObject.AddRange([0x5D, 0x00, 0x1A, 0x00, 0x15, 0x00, 0x12, 0x00, 0x05, 0x00]);
        chartObject.AddRange(BitConverter.GetBytes(id));
        chartObject.AddRange([0x11, 0x60]);
        chartObject.AddRange(new byte[12]);
        chartObject.AddRange(new byte[4]);

        var chart = new List<byte>();
        chart.AddRange([0x09, 0x08, 0x10, 0x00, 0x00, 0x06, 0x20, 0x00]);
        chart.AddRange(new byte[12]);
        chart.AddRange([0x01, 0x10, 0x02, 0x00, 0x00, 0x00]);
        chart.AddRange([0x0A, 0x00, 0x00, 0x00]);
        return [.. stream.AsSpan(0, standIn), .. chartObject, .. stream.AsSpan(standInEnd, at - standInEnd), .. chart, .. stream.AsSpan(at)];
    }
}
