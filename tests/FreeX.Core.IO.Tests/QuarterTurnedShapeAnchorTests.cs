using System.IO.Compression;
using System.Xml.Linq;
using FluentAssertions;
using FreeX.Core.IO;
using FreeX.Core.Model;

namespace FreeX.Core.IO.Tests;

/// <summary>
/// Excel anchors a shape rotated by 45 to 135 degrees (or 225 to 315) by its rectangle turned a
/// quarter about its centre. Checked in Excel over COM: a 150 x 45 pt rectangle rotated 90 degrees,
/// shown at Left 100, Top 390, is anchored from (152.5, 337.5) over 45 x 150, as a two-cell or a
/// one-cell anchor. FreeX read that box as the shape's own position (so it was drawn 52.5 pt to the
/// right and up), wrote a new or resized shape's own rectangle as its anchor (so Excel showed it
/// squashed and moved), and kept a stale size.
/// </summary>
public sealed class QuarterTurnedShapeAnchorTests
{
    private const double Left = 5, Top = 4, Width = 200, Height = 60;

    [Theory]
    [InlineData(90)]
    [InlineData(270)]
    [InlineData(60)]
    [InlineData(120)]
    [InlineData(300)]
    public void QuarterTurnedShape_IsAnchoredByItsTurnedBox_AndLoadsBackWhereItWas(double rotation)
    {
        var (workbook, sheet) = WorkbookWithShape(rotation);
        var saved = Save(workbook);

        var (from, ext) = ReadOnlyAnchor(saved);
        var shapeLeft = SheetLeft(sheet, 3) + Left;
        var shapeTop = SheetTop(sheet, 5) + Top;
        (SheetLeft(sheet, from.Col) + from.ColOffset).Should().BeApproximately(shapeLeft + (Width - Height) / 2, 0.5);
        (SheetTop(sheet, from.Row) + from.RowOffset).Should().BeApproximately(shapeTop + (Height - Width) / 2, 0.5);
        ext.Width.Should().BeApproximately(Height, 0.5);
        ext.Height.Should().BeApproximately(Width, 0.5);

        var reloaded = Load(saved);
        var shape = reloaded.GetSheetAt(0).DrawingShapes.Single();
        (SheetLeft(reloaded.GetSheetAt(0), shape.Anchor.Col) + shape.AnchorOffsetX).Should().BeApproximately(shapeLeft, 0.5);
        (SheetTop(reloaded.GetSheetAt(0), shape.Anchor.Row) + shape.AnchorOffsetY).Should().BeApproximately(shapeTop, 0.5);
        shape.Width.Should().BeApproximately(Width, 0.5);
        shape.Height.Should().BeApproximately(Height, 0.5);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(30)]
    [InlineData(200)]
    public void ShapeTurnedLessThan45_IsAnchoredByItsOwnRectangle(double rotation)
    {
        var (workbook, sheet) = WorkbookWithShape(rotation);

        var (from, ext) = ReadOnlyAnchor(Save(workbook));

        from.Col.Should().Be(3u);
        from.ColOffset.Should().BeApproximately(Left, 0.5);
        ext.Width.Should().BeApproximately(Width, 0.5);
        ext.Height.Should().BeApproximately(Height, 0.5);
    }

    [Fact]
    public void TwoCellAnchoredQuarterTurnedShape_TakesItsSizeFromTheMarkers_TurnedBack()
    {
        // As Excel writes it: a two-cell anchor whose markers span the turned box.
        var (workbook, _) = WorkbookWithShape(90);
        var package = ToTwoCellAnchor(Save(workbook));

        var loaded = Load(package);

        var sheet = loaded.GetSheetAt(0);
        var shape = sheet.DrawingShapes.Single();
        shape.Width.Should().BeApproximately(Width, 0.5);
        shape.Height.Should().BeApproximately(Height, 0.5);
        (SheetLeft(sheet, shape.Anchor.Col) + shape.AnchorOffsetX).Should().BeApproximately(SheetLeft(sheet, 3) + Left, 0.5);
        (SheetTop(sheet, shape.Anchor.Row) + shape.AnchorOffsetY).Should().BeApproximately(SheetTop(sheet, 5) + Top, 0.5);
    }

    [Fact]
    public void LoadedQuarterTurnedShape_Resized_KeepsItsLeftAndItsNewSize()
    {
        var (workbook, _) = WorkbookWithShape(90);
        var loaded = Load(Save(workbook));
        var sheet = loaded.GetSheetAt(0);
        var shape = sheet.DrawingShapes.Single();
        var left = SheetLeft(sheet, shape.Anchor.Col) + shape.AnchorOffsetX;
        shape.Width += 40;

        var reloaded = Load(Save(loaded));

        var resized = reloaded.GetSheetAt(0).DrawingShapes.Single();
        resized.Width.Should().BeApproximately(Width + 40, 0.5);
        resized.Height.Should().BeApproximately(Height, 0.5);
        (SheetLeft(reloaded.GetSheetAt(0), resized.Anchor.Col) + resized.AnchorOffsetX).Should().BeApproximately(left, 0.5);
    }

    // Pictures follow the same rule. Checked in Excel over COM: a 150 x 45 pt picture rotated 90
    // degrees at Left 100 is anchored from 152.5 pt over 45 pt, as the rectangle is.
    [Theory]
    [InlineData(90)]
    [InlineData(270)]
    [InlineData(120)]
    public void QuarterTurnedPicture_IsAnchoredByItsTurnedBox_AndLoadsBackWhereItWas(double rotation)
    {
        var (workbook, sheet) = WorkbookWithPicture(rotation);
        var saved = Save(workbook);

        var (from, ext) = ReadOnlyAnchor(saved);
        var pictureLeft = SheetLeft(sheet, 3) + Left;
        var pictureTop = SheetTop(sheet, 5) + Top;
        (SheetLeft(sheet, from.Col) + from.ColOffset).Should().BeApproximately(pictureLeft + (Width - Height) / 2, 0.5);
        (SheetTop(sheet, from.Row) + from.RowOffset).Should().BeApproximately(pictureTop + (Height - Width) / 2, 0.5);
        ext.Width.Should().BeApproximately(Height, 0.5);
        ext.Height.Should().BeApproximately(Width, 0.5);

        var reloaded = Load(saved);
        var reloadedSheet = reloaded.GetSheetAt(0);
        var picture = reloadedSheet.Pictures.Single();
        (SheetLeft(reloadedSheet, picture.Anchor.Col) + picture.AnchorOffsetX).Should().BeApproximately(pictureLeft, 0.5);
        (SheetTop(reloadedSheet, picture.Anchor.Row) + picture.AnchorOffsetY).Should().BeApproximately(pictureTop, 0.5);
        picture.Width.Should().BeApproximately(Width, 0.5);
        picture.Height.Should().BeApproximately(Height, 0.5);
    }

    [Fact]
    public void PictureTurnedLessThan45_IsAnchoredByItsOwnRectangle()
    {
        var (workbook, _) = WorkbookWithPicture(30);

        var (from, ext) = ReadOnlyAnchor(Save(workbook));

        from.Col.Should().Be(3u);
        from.ColOffset.Should().BeApproximately(Left, 0.5);
        ext.Width.Should().BeApproximately(Width, 0.5);
    }

    [Fact]
    public void TwoCellAnchoredQuarterTurnedPicture_LoadsWhereExcelShowsIt_AndAResizeKeepsItsLeft()
    {
        var (workbook, _) = WorkbookWithPicture(90);
        var loaded = Load(ToTwoCellAnchor(Save(workbook)));
        var sheet = loaded.GetSheetAt(0);
        var picture = sheet.Pictures.Single();
        picture.Width.Should().BeApproximately(Width, 0.5);
        picture.Height.Should().BeApproximately(Height, 0.5);
        var left = SheetLeft(sheet, picture.Anchor.Col) + picture.AnchorOffsetX;
        left.Should().BeApproximately(SheetLeft(sheet, 3) + Left, 0.5);
        picture.Width += 40;

        var reloaded = Load(Save(loaded)).GetSheetAt(0);

        var resized = reloaded.Pictures.Single();
        resized.Width.Should().BeApproximately(Width + 40, 0.5);
        resized.Height.Should().BeApproximately(Height, 0.5);
        (SheetLeft(reloaded, resized.Anchor.Col) + resized.AnchorOffsetX).Should().BeApproximately(left, 0.5);
    }

    private static (Workbook, Sheet) WorkbookWithPicture(double rotation)
    {
        var workbook = new Workbook("turned");
        var sheet = workbook.AddSheet("S");
        sheet.Pictures.Add(new PictureModel
        {
            Name = "Turned",
            Anchor = new CellAddress(sheet.Id, 5, 3),
            AnchorOffsetX = Left,
            AnchorOffsetY = Top,
            Width = Width,
            Height = Height,
            RotationDegrees = rotation,
            ImageBytes = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNk+M9QDwADhgGAWjR9awAAAABJRU5ErkJggg=="),
            ContentType = "image/png",
        });
        return (workbook, sheet);
    }

    private static (Workbook, Sheet) WorkbookWithShape(double rotation)
    {
        var workbook = new Workbook("turned");
        var sheet = workbook.AddSheet("S");
        sheet.DrawingShapes.Add(new DrawingShapeModel
        {
            Name = "Turned",
            Kind = DrawingShapeKind.Rectangle,
            Anchor = new CellAddress(sheet.Id, 5, 3),
            AnchorOffsetX = Left,
            AnchorOffsetY = Top,
            Width = Width,
            Height = Height,
            RotationDegrees = rotation,
        });
        return (workbook, sheet);
    }

    private static double SheetLeft(Sheet sheet, uint column) => WorksheetMetricSpanCalculator.SumColumnPixels(sheet, 1, column - 1);

    private static double SheetTop(Sheet sheet, uint row) => WorksheetMetricSpanCalculator.SumRowPixels(sheet, 1, row - 1);

    private static ((uint Col, double ColOffset, uint Row, double RowOffset) From, (double Width, double Height) Ext) ReadOnlyAnchor(byte[] package)
    {
        XNamespace xdr = "http://schemas.openxmlformats.org/drawingml/2006/spreadsheetDrawing";
        using var archive = new ZipArchive(new MemoryStream(package), ZipArchiveMode.Read);
        var drawing = XDocument.Load(archive.Entries.Single(entry => entry.FullName.StartsWith("xl/drawings/drawing", StringComparison.Ordinal) && entry.FullName.EndsWith(".xml", StringComparison.Ordinal)).Open());
        var anchor = drawing.Root!.Elements().Single();
        var from = anchor.Element(xdr + "from")!;
        var ext = anchor.Element(xdr + "ext")!;
        static double Px(string value) => long.Parse(value) / 9525.0;
        return (
            (uint.Parse(from.Element(xdr + "col")!.Value) + 1, Px(from.Element(xdr + "colOff")!.Value),
             uint.Parse(from.Element(xdr + "row")!.Value) + 1, Px(from.Element(xdr + "rowOff")!.Value)),
            (Px(ext.Attribute("cx")!.Value), Px(ext.Attribute("cy")!.Value)));
    }

    // Replaces the one-cell anchor's ext with a to-marker at the same place.
    private static byte[] ToTwoCellAnchor(byte[] package)
    {
        XNamespace xdr = "http://schemas.openxmlformats.org/drawingml/2006/spreadsheetDrawing";
        var probe = new Workbook("probe").AddSheet("S");
        using var output = new MemoryStream();
        using (var source = new ZipArchive(new MemoryStream(package), ZipArchiveMode.Read))
        using (var target = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var entry in source.Entries)
            {
                using var stream = entry.Open();
                var copy = target.CreateEntry(entry.FullName);
                if (!entry.FullName.StartsWith("xl/drawings/drawing", StringComparison.Ordinal) || !entry.FullName.EndsWith(".xml", StringComparison.Ordinal))
                {
                    using var copyStream = copy.Open();
                    stream.CopyTo(copyStream);
                    continue;
                }

                var drawing = XDocument.Load(stream);
                var anchor = drawing.Root!.Elements().Single();
                var from = anchor.Element(xdr + "from")!;
                var ext = anchor.Element(xdr + "ext")!;
                var right = SheetLeft(probe, uint.Parse(from.Element(xdr + "col")!.Value) + 1) + long.Parse(from.Element(xdr + "colOff")!.Value) / 9525.0 + long.Parse(ext.Attribute("cx")!.Value) / 9525.0;
                var bottom = SheetTop(probe, uint.Parse(from.Element(xdr + "row")!.Value) + 1) + long.Parse(from.Element(xdr + "rowOff")!.Value) / 9525.0 + long.Parse(ext.Attribute("cy")!.Value) / 9525.0;
                var (toCol, toColOffset) = Locate(right, column => WorksheetMetricSpanCalculator.SumColumnPixels(probe, column, 1));
                var (toRow, toRowOffset) = Locate(bottom, row => WorksheetMetricSpanCalculator.SumRowPixels(probe, row, 1));
                ext.ReplaceWith(new XElement(xdr + "to",
                    new XElement(xdr + "col", toCol - 1), new XElement(xdr + "colOff", (long)Math.Round(toColOffset * 9525)),
                    new XElement(xdr + "row", toRow - 1), new XElement(xdr + "rowOff", (long)Math.Round(toRowOffset * 9525))));
                anchor.Name = xdr + "twoCellAnchor";
                using var drawingStream = copy.Open();
                drawing.Save(drawingStream);
            }
        }

        return output.ToArray();

        static (uint Index, double Offset) Locate(double pixels, Func<uint, double> size)
        {
            uint index = 1;
            double start = 0;
            while (start + size(index) <= pixels)
                start += size(index++);
            return (index, pixels - start);
        }
    }

    private static byte[] Save(Workbook workbook)
    {
        using var stream = new MemoryStream();
        new XlsxFileAdapter().Save(workbook, stream);
        return stream.ToArray();
    }

    private static Workbook Load(byte[] package) => new XlsxFileAdapter().Load(new MemoryStream(package));
}
