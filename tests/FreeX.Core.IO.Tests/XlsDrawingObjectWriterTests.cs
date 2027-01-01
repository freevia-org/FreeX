using FluentAssertions;
using FreeX.Core.Model;
using NPOI.HSSF.UserModel;

namespace FreeX.Core.IO.Tests;

/// <summary>
/// Pictures, shapes and text boxes saved to an .xls: written new for a workbook from another
/// format, and for an opened .xls changed only where FreeX changed them.
/// </summary>
public sealed class XlsDrawingObjectWriterTests
{
    private static readonly byte[] Png = Convert.FromHexString(
        "89504E470D0A1A0A0000000D49484452000000010000000108060000001F15C4890000000D4944415478DA63FCFFFF3F0300050001FE0D0A2DB40000000049454E44AE426082");

    [Fact]
    public void ANewWorkbooksObjects_AreWrittenToTheXls()
    {
        var workbook = new Workbook("Book1");
        var sheet = workbook.AddSheet("Sheet1");
        sheet.Pictures.Add(new PictureModel
        {
            Kind = PictureKind.Image, ImageBytes = Png, ContentType = "image/png",
            Anchor = new CellAddress(sheet.Id, 2, 2), AnchorOffsetX = 10, AnchorOffsetY = 5, Width = 100, Height = 60
        });
        sheet.TextBoxes.Add(new TextBoxModel
        {
            Anchor = new CellAddress(sheet.Id, 6, 2), Text = "A text box", Width = 150, Height = 40,
            FillColor = new CellColor(255, 255, 204)
        });
        sheet.DrawingShapes.Add(new DrawingShapeModel
        {
            Kind = DrawingShapeKind.RoundedRectangle, Anchor = new CellAddress(sheet.Id, 2, 6), Width = 120, Height = 60,
            ShapeText = "Rect text", FillColor = new CellColor(51, 102, 204), OutlineColor = new CellColor(0, 0, 0)
        });
        sheet.DrawingShapes.Add(new DrawingShapeModel
        {
            Kind = DrawingShapeKind.Line, Anchor = new CellAddress(sheet.Id, 10, 6), Width = 150, Height = 40, HasFill = false,
            TailArrowhead = new DrawingArrowhead(DrawingArrowheadType.Triangle)
        });

        var (saved, warnings) = SaveAndLoad(new LegacyXlsFileAdapter(), workbook);

        warnings.Should().BeEmpty();
        var back = saved.Sheets[0];
        back.Pictures.Should().ContainSingle().Which.ImageBytes.Should().Equal(Png);
        back.Pictures[0].Anchor.Should().Be(new CellAddress(back.Id, 2, 2));
        back.Pictures[0].Width.Should().BeApproximately(100, 1.5);
        back.TextBoxes.Should().ContainSingle().Which.Text.Should().Be("A text box");
        back.TextBoxes[0].FillColor.Should().Be(new CellColor(255, 255, 204));
        var rectangle = back.DrawingShapes.Single(shape => shape.Kind == DrawingShapeKind.RoundedRectangle);
        (rectangle.ShapeText, rectangle.FillColor).Should().Be(("Rect text", new CellColor(51, 102, 204)));
        var line = back.DrawingShapes.Single(shape => shape.Kind == DrawingShapeKind.Line);
        line.TailArrowhead.Should().Be(new DrawingArrowhead(DrawingArrowheadType.Triangle));
        line.Anchor.Should().Be(new CellAddress(back.Id, 10, 6));
        line.Height.Should().BeApproximately(40, 1.5);
    }

    [Fact]
    public void MovedObjects_AreMovedInTheXls_AndKeepWhatFreeXDoesNotModel()
    {
        var adapter = new LegacyXlsFileAdapter();
        var workbook = adapter.Load(new MemoryStream(XlsWithObjects()));
        var sheet = workbook.Sheets[0];
        foreach (var shape in sheet.DrawingShapes)
            shape.Anchor = new CellAddress(sheet.Id, shape.Anchor.Row + 3, shape.Anchor.Col);
        foreach (var picture in sheet.Pictures)
            picture.Anchor = new CellAddress(sheet.Id, picture.Anchor.Row + 3, picture.Anchor.Col);
        foreach (var textBox in sheet.TextBoxes)
            textBox.Anchor = new CellAddress(sheet.Id, textBox.Anchor.Row + 3, textBox.Anchor.Col);

        var bytes = Save(adapter, workbook, out var warnings);

        warnings.Should().BeEmpty();
        using var hssf = new HSSFWorkbook(new MemoryStream(bytes));
        var shapes = ((HSSFPatriarch)hssf.GetSheetAt(0).DrawingPatriarch).Children;
        shapes.Should().HaveCount(3);
        shapes.Select(shape => ((HSSFClientAnchor)shape.Anchor).Row1).Should().BeEquivalentTo([4, 5, 9]);
        // The rectangle's line width and the text box's rich text are not in FreeX's model.
        shapes.OfType<HSSFSimpleShape>().Single(shape => shape is not HSSFTextbox and not HSSFPicture)
            .LineWidth.Should().Be(3 * 12700);
        ((HSSFTextbox)shapes.Single(shape => shape is HSSFTextbox)).String.NumFormattingRuns.Should().Be(2);
    }

    [Fact]
    public void ADeletedObject_IsRemovedFromTheXls_AndTheOthersStay()
    {
        var adapter = new LegacyXlsFileAdapter();
        var workbook = adapter.Load(new MemoryStream(XlsWithObjects()));
        workbook.Sheets[0].DrawingShapes.Clear();

        var saved = adapter.Load(new MemoryStream(Save(adapter, workbook, out var warnings))).Sheets[0];

        warnings.Should().BeEmpty();
        saved.DrawingShapes.Should().BeEmpty();
        saved.Pictures.Should().ContainSingle();
        saved.TextBoxes.Should().ContainSingle().Which.Text.Should().Be("Bold and plain");
    }

    [Fact]
    public void AnAddedObject_IsWrittenOnce_SaveAfterSave()
    {
        var adapter = new LegacyXlsFileAdapter();
        var workbook = adapter.Load(new MemoryStream(XlsWithObjects()));
        var sheet = workbook.Sheets[0];
        sheet.TextBoxes.Add(new TextBoxModel { Anchor = new CellAddress(sheet.Id, 20, 2), Text = "Added", Width = 100, Height = 30 });

        Save(adapter, workbook, out var first);
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new NumberValue(1));
        var saved = adapter.Load(new MemoryStream(Save(adapter, workbook, out var second))).Sheets[0];

        (first, second).Should().Be(((IReadOnlyList<string>)[], (IReadOnlyList<string>)[]), "nothing was left out");
        saved.TextBoxes.Select(textBox => textBox.Text).Should().BeEquivalentTo(["Bold and plain", "Added"]);
    }

    [Fact]
    public void APictureTheFormatCannotHold_IsNamed()
    {
        var workbook = new Workbook("Book1");
        var sheet = workbook.AddSheet("Sheet1");
        sheet.Pictures.Add(new PictureModel
        {
            Name = "Animation", Kind = PictureKind.Image, ImageBytes = "GIF89a"u8.ToArray(), ContentType = "image/gif",
            Anchor = new CellAddress(sheet.Id, 2, 2)
        });

        Save(new LegacyXlsFileAdapter(), workbook, out var warnings);

        warnings.Should().ContainSingle().Which.Should().Contain("picture 'Animation' (its image is not PNG, JPEG, EMF or WMF)");
    }

    // A picture at B2, a rectangle with a 3 pt line at C3 and a text box with bold and plain text
    // at B7, made with NPOI.
    // Excel's "Note" text box runs from G7, 230/256 into the row, to J10, 168/256 into it. Each
    // offset goes with its own row: read as the smaller of the two, the box started 168/256 into
    // G7 and a move made it taller.
    [Fact]
    public void AnObjectsOffsets_GoWithTheirOwnCells_AndAMoveKeepsItsSize()
    {
        using var hssf = new HSSFWorkbook();
        var drawing = (HSSFPatriarch)hssf.CreateSheet("Sheet1").CreateDrawingPatriarch();
        var box = drawing.CreateTextbox(new HSSFClientAnchor(256, 230, 384, 168, 6, 6, 9, 9));
        box.String = new HSSFRichTextString("A text box");
        using var file = new MemoryStream();
        hssf.Write(file);
        var adapter = new LegacyXlsFileAdapter();
        var workbook = adapter.Load(new MemoryStream(file.ToArray()));
        var sheet = workbook.Sheets[0];
        var textBox = sheet.TextBoxes.Should().ContainSingle().Subject;
        var rowHeight = textBox.Height / (3 + (168 - 230) / 256.0);

        textBox.AnchorOffsetY.Should().BeApproximately(230 / 256.0 * rowHeight, 0.01);
        textBox.Anchor = new CellAddress(sheet.Id, textBox.Anchor.Row + 3, textBox.Anchor.Col);
        var saved = Save(adapter, workbook, out var warnings);

        warnings.Should().BeEmpty();
        using var written = new HSSFWorkbook(new MemoryStream(saved));
        var anchor = (HSSFClientAnchor)((HSSFPatriarch)written.GetSheetAt(0).DrawingPatriarch).Children.Single().Anchor;
        (anchor.Row1, anchor.Dy1, anchor.Row2, anchor.Dy2).Should().Be((9, 230, 12, 168));
    }

    private static byte[] XlsWithObjects()
    {
        using var hssf = new HSSFWorkbook();
        var sheet = (HSSFSheet)hssf.CreateSheet("Sheet1");
        var drawing = (HSSFPatriarch)sheet.CreateDrawingPatriarch();
        drawing.CreatePicture(new HSSFClientAnchor(0, 0, 0, 0, 1, 1, 3, 4), hssf.AddPicture(Png, NPOI.SS.UserModel.PictureType.PNG));
        var rectangle = drawing.CreateSimpleShape(new HSSFClientAnchor(0, 0, 0, 0, 2, 2, 4, 5));
        rectangle.ShapeType = HSSFSimpleShape.OBJECT_TYPE_RECTANGLE;
        rectangle.LineWidth = 3 * 12700;
        var textBox = (HSSFTextbox)drawing.CreateTextbox(new HSSFClientAnchor(0, 0, 0, 0, 1, 6, 4, 8));
        var text = new HSSFRichTextString("Bold and plain");
        var bold = hssf.CreateFont();
        bold.IsBold = true;
        text.ApplyFont(0, 4, bold);
        textBox.String = text;
        using var output = new MemoryStream();
        hssf.Write(output);
        return output.ToArray();
    }

    private static byte[] Save(LegacyXlsFileAdapter adapter, Workbook workbook, out IReadOnlyList<string> warnings)
    {
        using var output = new MemoryStream();
        warnings = adapter.SaveWithWarnings(workbook, output).Warnings;
        return output.ToArray();
    }

    private static (Workbook Workbook, IReadOnlyList<string> Warnings) SaveAndLoad(LegacyXlsFileAdapter adapter, Workbook workbook)
    {
        var bytes = Save(adapter, workbook, out var warnings);
        return (new LegacyXlsFileAdapter().Load(new MemoryStream(bytes)), warnings);
    }
}
