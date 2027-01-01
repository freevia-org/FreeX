using System.Globalization;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using FreeX.Core.Model;
using NPOI.DDF;
using NPOI.HSSF.UserModel;
using NPOI.SS.UserModel;
using ModelCellAddress = FreeX.Core.Model.CellAddress;

namespace FreeX.Core.IO;

// Pictures, shapes and text boxes in an .xls. Each one FreeX read from the file (or wrote to it)
// is remembered with the id of its shape in the file and its state then, so a save changes only
// the shapes whose objects changed, and only in what changed: everything about a shape that
// FreeX does not model (a picture's cropping, a gradient, rich text) stays as the file has it.
// An object FreeX added is written new, and a shape whose object was deleted is removed.
public sealed partial class LegacyXlsFileAdapter
{
    private sealed record RememberedDrawingObject(int ShapeId, XlsDrawingState State);

    // What FreeX reads of a picture, shape or text box from an .xls: its place and size in
    // pixels, and the rest as named fields.
    internal sealed record XlsDrawingState(
        string Kind,
        uint Row,
        uint Col,
        double X,
        double Y,
        double Width,
        double Height,
        IReadOnlyDictionary<string, string?> Fields)
    {
        public bool SameAs(XlsDrawingState other) =>
            Kind == other.Kind && Row == other.Row && Col == other.Col &&
            X == other.X && Y == other.Y && Width == other.Width && Height == other.Height &&
            SameGeometry(other, 0) && Fields.Count == other.Fields.Count &&
            Fields.All(field => other.Fields.TryGetValue(field.Key, out var value) && value == field.Value);

        public bool SameGeometry(XlsDrawingState other, double tolerance) =>
            Row == other.Row && Col == other.Col &&
            Math.Abs(X - other.X) <= tolerance && Math.Abs(Y - other.Y) <= tolerance &&
            Math.Abs(Width - other.Width) <= tolerance && Math.Abs(Height - other.Height) <= tolerance;

        // The file holds what the model asks for: the place to within the file's own units (a
        // 1024th of a column, a 256th of a row), and every field the model sets. A colour the
        // model leaves to the theme is whatever the file has.
        public bool WrittenAs(XlsDrawingState written) =>
            Kind == written.Kind && SameGeometry(written, 1.5) &&
            Fields.All(field => field.Value is null && field.Key is "fill" or "outline" ||
                                written.Fields.TryGetValue(field.Key, out var value) && value == field.Value);
    }

    private static readonly ConditionalWeakTable<object, RememberedDrawingObject> RememberedDrawingObjects = new();

    private static void RememberDrawingObject(object model, int shapeId)
    {
        if (XlsDrawingStateOf(model) is { } state)
            RememberedDrawingObjects.AddOrUpdate(model, new RememberedDrawingObject(shapeId, state));
    }

    private static string Invariant(double value) => value.ToString("R", CultureInfo.InvariantCulture);

    private static string? ColorText(CellColor? color) =>
        color is { } value ? $"{value.R:X2}{value.G:X2}{value.B:X2}" : null;

    private static string? ArrowheadText(DrawingArrowhead? arrowhead) =>
        arrowhead is { IsPresent: true } value ? $"{value.Type}/{value.Width}/{value.Length}" : null;

    internal static XlsDrawingState? XlsDrawingStateOf(object model) =>
        model switch
        {
            PictureModel { Kind: PictureKind.Image, ImageBytes: { Length: > 0 } bytes } picture when
                XlsPictureType(bytes) is not null =>
                new XlsDrawingState("picture", picture.Anchor.Row, picture.Anchor.Col,
                    picture.AnchorOffsetX, picture.AnchorOffsetY, picture.Width, picture.Height,
                    new Dictionary<string, string?>
                    {
                        ["image"] = Convert.ToHexString(SHA256.HashData(bytes)),
                        ["flipH"] = picture.FlipHorizontal ? "1" : "0",
                        ["flipV"] = picture.FlipVertical ? "1" : "0",
                    }),
            TextBoxModel textBox =>
                new XlsDrawingState("text box", textBox.Anchor.Row, textBox.Anchor.Col,
                    textBox.AnchorOffsetX, textBox.AnchorOffsetY, textBox.Width, textBox.Height,
                    new Dictionary<string, string?>
                    {
                        ["text"] = textBox.Text ?? "",
                        ["rotation"] = Invariant(textBox.RotationDegrees),
                        ["flipH"] = textBox.FlipHorizontal ? "1" : "0",
                        ["flipV"] = textBox.FlipVertical ? "1" : "0",
                        ["noFill"] = textBox.HasFill ? "0" : "1",
                        ["fill"] = textBox.HasFill ? ColorText(textBox.FillColor) : null,
                        ["outline"] = ColorText(textBox.OutlineColor),
                    }),
            DrawingShapeModel shape when EscherShapeType(shape.Kind) is not null =>
                new XlsDrawingState("shape", shape.Anchor.Row, shape.Anchor.Col,
                    shape.AnchorOffsetX, shape.AnchorOffsetY, shape.Width, shape.Height,
                    new Dictionary<string, string?>
                    {
                        ["kind"] = shape.Kind.ToString(),
                        ["text"] = shape.Kind is DrawingShapeKind.Line ? "" : shape.ShapeText ?? "",
                        ["rotation"] = Invariant(shape.RotationDegrees),
                        ["flipH"] = shape.FlipHorizontal ? "1" : "0",
                        ["flipV"] = shape.FlipVertical ? "1" : "0",
                        ["noFill"] = shape.Kind is DrawingShapeKind.Line || !shape.HasFill ? "1" : "0",
                        ["fill"] = shape.Kind is not DrawingShapeKind.Line && shape.HasFill ? ColorText(shape.FillColor) : null,
                        ["outline"] = ColorText(shape.OutlineColor),
                        ["head"] = shape.Kind is DrawingShapeKind.Line ? ArrowheadText(shape.HeadArrowhead) : null,
                        ["tail"] = shape.Kind is DrawingShapeKind.Line ? ArrowheadText(shape.TailArrowhead) : null,
                    }),
            _ => null
        };

    // The preset shapes Excel 97-2003 has, as MS-ODRAW numbers them (MSOSPT).
    private static readonly (DrawingShapeKind Kind, int ShapeType)[] EscherShapeTypes =
    [
        (DrawingShapeKind.Rectangle, 1),
        (DrawingShapeKind.RoundedRectangle, 2),
        (DrawingShapeKind.Ellipse, 3),
        (DrawingShapeKind.Diamond, 4),
        (DrawingShapeKind.Triangle, 5),
        (DrawingShapeKind.RightTriangle, 6),
        (DrawingShapeKind.Parallelogram, 7),
        (DrawingShapeKind.Trapezoid, 8),
        (DrawingShapeKind.Hexagon, 9),
        (DrawingShapeKind.Octagon, 10),
        (DrawingShapeKind.Cross, 11),
        (DrawingShapeKind.Star5, 12),
        (DrawingShapeKind.RightArrow, 13),
        (DrawingShapeKind.HomePlate, 15),
        (DrawingShapeKind.Line, 20),
        (DrawingShapeKind.Cylinder, 22),
        (DrawingShapeKind.Ribbon, 53),
        (DrawingShapeKind.Chevron, 55),
        (DrawingShapeKind.Pentagon, 56),
        (DrawingShapeKind.Star8, 58),
        (DrawingShapeKind.RectangularCallout, 61),
        (DrawingShapeKind.RoundedRectangularCallout, 62),
        (DrawingShapeKind.OvalCallout, 63),
        (DrawingShapeKind.Wave, 64),
        (DrawingShapeKind.LeftArrow, 66),
        (DrawingShapeKind.DownArrow, 67),
        (DrawingShapeKind.UpArrow, 68),
        (DrawingShapeKind.LeftRightArrow, 69),
        (DrawingShapeKind.UpDownArrow, 70),
        (DrawingShapeKind.Explosion, 71),
        (DrawingShapeKind.Heart, 74),
        (DrawingShapeKind.QuadArrow, 76),
        (DrawingShapeKind.FlowchartProcess, 109),
        (DrawingShapeKind.FlowchartDecision, 110),
        (DrawingShapeKind.FlowchartData, 111),
        (DrawingShapeKind.FlowchartPredefinedProcess, 112),
        (DrawingShapeKind.FlowchartDocument, 114),
        (DrawingShapeKind.FlowchartTerminator, 116),
    ];

    // Excel 365 reads these three back as freeforms, not as its trapezoid, heart and 4-way arrow
    // (it writes its own as freeforms with their outline), so they are read but not written.
    private static readonly HashSet<DrawingShapeKind> ReadOnlyEscherShapeKinds =
        [DrawingShapeKind.Trapezoid, DrawingShapeKind.Heart, DrawingShapeKind.QuadArrow];

    private static int? EscherShapeType(DrawingShapeKind kind) =>
        !ReadOnlyEscherShapeKinds.Contains(kind) &&
        EscherShapeTypes.FirstOrDefault(entry => entry.Kind == kind) is { ShapeType: > 0 } entry
            ? entry.ShapeType
            : null;

    private static DrawingShapeKind? MapHssfShapeKind(int shapeType) =>
        EscherShapeTypes.FirstOrDefault(entry => entry.ShapeType == shapeType) is { ShapeType: > 0 } entry ? entry.Kind : null;

    // The image formats an .xls holds, from the bytes themselves (the shared ImageHeader reader).
    private static PictureType? XlsPictureType(byte[] bytes) =>
        ImageHeader.Detect(bytes) switch
        {
            ImageHeaderFormat.Png => PictureType.PNG,
            ImageHeaderFormat.Jpeg => PictureType.JPEG,
            ImageHeaderFormat.Emf => PictureType.EMF,
            ImageHeaderFormat.Wmf => PictureType.WMF,
            _ => null
        };

    private static string UnwritableReason(object model) =>
        model switch
        {
            PictureModel { Kind: not PictureKind.Image } => "a linked picture of cells",
            PictureModel { ImageBytes: not { Length: > 0 } } => "it has no image",
            PictureModel => "its image is not PNG, JPEG, EMF or WMF",
            DrawingShapeModel shape => $"the format has no {shape.Kind} shape",
            _ => "the format cannot hold it"
        };

    private static string DrawingObjectLabel(object model) =>
        model switch
        {
            PictureModel picture => Label("picture", picture.Name),
            TextBoxModel textBox => Label("text box", textBox.Name),
            DrawingShapeModel shape => Label("shape", shape.Name),
            _ => "object"
        };

    private static string Label(string kind, string? name) =>
        string.IsNullOrWhiteSpace(name) ? kind : $"{kind} '{name}'";

    // The shapes of a sheet that FreeX reads as pictures, shapes and text boxes: the ones not in
    // a group (a grouped shape's place is in its group, and FreeX does not read it).
    private static List<HSSFShape> XlsDrawingShapes(HSSFPatriarch patriarch, Sheet sheet) =>
        patriarch.Children
            .Where(shape => shape.Anchor is HSSFClientAnchor && XlsDrawingStateOfShape(shape, sheet) is not null)
            .ToList();

    // The state FreeX reads from a shape, as the loader reads it.
    // An object the reader cannot take in (see ReadEachDrawingObject) has no state: the writer
    // leaves it in the file as it is.
    private static XlsDrawingState? XlsDrawingStateOfShape(HSSFShape shape, Sheet sheet)
    {
        try
        {
            return shape switch
            {
                HSSFPicture picture => TryCreatePicture(picture, sheet, out var model) ? XlsDrawingStateOf(model) : null,
                HSSFComment => null,
                HSSFTextbox textBox => TryCreateTextBox(textBox, sheet, out var model) ? XlsDrawingStateOf(model) : null,
                HSSFSimpleShape simple when simple is not HSSFCombobox && simple.ShapeType != HSSFSimpleShape.OBJECT_TYPE_COMBO_BOX =>
                    TryCreateDrawingShape(simple, sheet, out var model) ? XlsDrawingStateOf(model) : null,
                _ => null
            };
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            return null;
        }
    }

    private static IEnumerable<object> DrawingObjectsOf(Sheet sheet) =>
        sheet.Pictures.Cast<object>().Concat(sheet.TextBoxes).Concat(sheet.DrawingShapes.Where(shape => !IsFormControlStandIn(sheet, shape)));

    // An .xlsx from Excel 2010 or later draws each form control a second time, as a hidden shape
    // in the drawing part (a14:compatExt) with the control's shape id. In an .xls the control is
    // its own shape (see WriteFormControls), so that copy would be a second, plain rectangle.
    private static bool IsFormControlStandIn(Sheet sheet, DrawingShapeModel shape) =>
        shape.SourceDrawingObjectId is > 0 and var id &&
        sheet.FormControls.Any(control => control.ShapeId == (uint)id);

    // A two-cell anchor for an object at a cell, an offset into it and a size, all in pixels.
    private static HSSFClientAnchor ToHssfAnchor(Sheet sheet, ModelCellAddress anchor, double x, double y, double width, double height)
    {
        double ColumnSize(uint column) => sheet.IsColEffectivelyHidden(column) ? 0 : GetColumnPixelWidth(sheet, column);
        double RowSize(uint row) => sheet.IsRowEffectivelyHidden(row) ? 0 : GetRowPixelHeight(sheet, row);

        var (col1, dx1) = Locate(Math.Max(anchor.Col, 1), Math.Max(x, 0), ColumnSize, BiffMaxColumns, 1024);
        var (row1, dy1) = Locate(Math.Max(anchor.Row, 1), Math.Max(y, 0), RowSize, BiffMaxRows, 256);
        var (col2, dx2) = Locate(Math.Max(anchor.Col, 1), Math.Max(x, 0) + Math.Max(width, 0), ColumnSize, BiffMaxColumns, 1024);
        var (row2, dy2) = Locate(Math.Max(anchor.Row, 1), Math.Max(y, 0) + Math.Max(height, 0), RowSize, BiffMaxRows, 256);
        return new HSSFClientAnchor(dx1, dy1, dx2, dy2, (short)col1, row1, (short)col2, row2);
    }

    // The zero-based cell an offset from a cell falls in, and how far into it, in the file's units.
    private static (int Index, int Offset) Locate(uint start, double offset, Func<uint, double> size, int count, int units)
    {
        var index = Math.Min(start, (uint)count);
        while (index < count)
        {
            var span = size(index);
            if (offset < span || span <= 0 && offset <= 0)
                break;
            offset -= span;
            index++;
        }

        var last = size(index);
        var units01 = last > 0 ? (int)Math.Round(Math.Min(offset, last) / last * units) : 0;
        return ((int)index - 1, Math.Clamp(units01, 0, units - 1));
    }

    private static void SetArrowhead(HSSFSimpleShape shape, int kindProperty, DrawingArrowhead? arrowhead)
    {
        if (HssfGetOptRecordMethod?.Invoke(shape, null) is not EscherOptRecord options)
            return;
        var sizes = kindProperty == 0x01D0 ? (Width: 0x01D2, Length: 0x01D3) : (Width: 0x01D4, Length: 0x01D5);
        foreach (var id in new[] { kindProperty, sizes.Width, sizes.Length })
            options.RemoveEscherProperty(id);
        if (arrowhead is not { IsPresent: true } value)
            return;

        var type = value.Type switch
        {
            DrawingArrowheadType.Triangle => 1,
            DrawingArrowheadType.Stealth => 2,
            DrawingArrowheadType.Diamond => 3,
            DrawingArrowheadType.Oval => 4,
            _ => 5,
        };
        options.AddEscherProperty(new EscherSimpleProperty((short)kindProperty, type));
        options.AddEscherProperty(new EscherSimpleProperty((short)sizes.Width, (int)value.Width));
        options.AddEscherProperty(new EscherSimpleProperty((short)sizes.Length, (int)value.Length));
        options.SortProperties();
    }

    private sealed partial class BiffWorkbookWriter
    {
        // The objects this save wrote, remembered once the file is written.
        internal List<(object Model, HSSFShape Shape)> WrittenDrawingObjects { get; } = [];

        private void WriteDrawingObjects(Sheet modelSheet, HSSFSheet target, bool drawingKept)
        {
            // A sheet with a chart keeps its drawing, which is not read (see HasEmbeddedChartStream):
            // a change is told from the objects as they were when the file was opened.
            if (drawingKept)
            {
                if (DrawingObjectsChangedSinceOpened(modelSheet))
                {
                    Warnings.Add($"[xls-save]: The pictures, shapes or text boxes on sheet '{modelSheet.Name}' were changed in FreeX. " +
                                 "The sheet has a chart, and saving to the Excel 97-2003 format does not yet change the " +
                                 "objects of such a sheet, so the file keeps the ones it was opened with. " +
                                 "Save as .xlsx or .xlsm to keep the changes.");
                }
                return;
            }

            var models = DrawingObjectsOf(modelSheet).ToList();
            if (models.Count == 0 && target.DrawingPatriarch is null)
                return;

            var patriarch = target.DrawingPatriarch as HSSFPatriarch;
            var sources = patriarch is null ? [] : XlsDrawingShapes(patriarch, modelSheet);
            var byId = sources.GroupBy(shape => shape.ShapeId).ToDictionary(group => group.Key, group => group.First());

            // An object keeps the shape it was read as; one FreeX copied (undo, a sheet copied
            // back) takes a shape with the same state that no other object has.
            var matched = new Dictionary<object, (HSSFShape Shape, XlsDrawingState Before)>(ReferenceEqualityComparer.Instance);
            var taken = new HashSet<HSSFShape>(ReferenceEqualityComparer.Instance);
            foreach (var model in models)
            {
                if (RememberedDrawingObjects.TryGetValue(model, out var remembered) &&
                    byId.TryGetValue(remembered.ShapeId, out var shape) &&
                    XlsDrawingStateOfShape(shape, modelSheet)?.Kind == remembered.State.Kind &&
                    taken.Add(shape))
                {
                    matched[model] = (shape, remembered.State);
                }
            }

            var free = sources.Where(shape => !taken.Contains(shape))
                .Select(shape => (Shape: shape, State: XlsDrawingStateOfShape(shape, modelSheet)!))
                .ToList();
            foreach (var model in models.Where(model => !matched.ContainsKey(model)))
            {
                if (XlsDrawingStateOf(model) is not { } state)
                    continue;
                var index = free.FindIndex(candidate => candidate.State.SameAs(state));
                if (index < 0)
                    continue;
                matched[model] = (free[index].Shape, free[index].State);
                taken.Add(free[index].Shape);
                free.RemoveAt(index);
            }

            var changed = models.Where(model => matched.TryGetValue(model, out var match)
                    ? XlsDrawingStateOf(model) is not { } now || !now.SameAs(match.Before)
                    : true)
                .ToList();
            if (changed.Count == 0 && free.Count == 0)
                return;

            patriarch ??= (HSSFPatriarch)target.CreateDrawingPatriarch();
            foreach (var (shape, _) in free)
                patriarch.RemoveShape(shape);

            var notWritten = new List<string>();
            foreach (var model in changed)
            {
                if (XlsDrawingStateOf(model) is not { } now)
                {
                    notWritten.Add($"{DrawingObjectLabel(model)} ({UnwritableReason(model)})");
                    continue;
                }

                HSSFShape? written;
                if (matched.TryGetValue(model, out var match) &&
                    !(now.Kind == "picture" && now.Fields["image"] != match.Before.Fields["image"]))
                {
                    written = match.Shape;
                    UpdateDrawingObject(modelSheet, model, match.Shape, match.Before, now);
                }
                else
                {
                    if (matched.TryGetValue(model, out var replaced))
                        patriarch.RemoveShape(replaced.Shape);
                    written = CreateDrawingObject(modelSheet, patriarch, model);
                }

                if (written is null || XlsDrawingStateOfShape(written, modelSheet) is not { } read || !now.WrittenAs(read))
                {
                    notWritten.Add($"{DrawingObjectLabel(model)} (not all of it could be written)");
                    continue;
                }
                WrittenDrawingObjects.Add((model, written));
            }

            if (notWritten.Count > 0)
            {
                var shown = notWritten.Count <= 10 ? notWritten : [.. notWritten.Take(10), $"{notWritten.Count - 10} more"];
                Warnings.Add($"[xls-save]: On sheet '{modelSheet.Name}', the Excel 97-2003 format could not take: " +
                             string.Join("; ", shown) + ". Save as .xlsx or .xlsm to keep them.");
            }
        }

        private bool DrawingObjectsChangedSinceOpened(Sheet sheet)
        {
            if (_source?.UnmodeledFeatureFingerprint.TryGetValue(sheet.Id, out var loaded) != true)
                return DrawingObjectsOf(sheet).Any();
            var before = KindHashes(loaded!);
            _currentFeatureFingerprint ??= ComputeUnmodeledFeatureFingerprint(_workbook);
            var now = KindHashes(_currentFeatureFingerprint[sheet.Id]);
            return WrittenObjectKinds.Any(kind => before.GetValueOrDefault(kind) != now.GetValueOrDefault(kind));
        }

        private HSSFShape? CreateDrawingObject(Sheet sheet, HSSFPatriarch patriarch, object model)
        {
            switch (model)
            {
                case PictureModel picture when picture.ImageBytes is { } bytes && XlsPictureType(bytes) is { } type:
                {
                    var index = _hssf.AddPicture(bytes, type);
                    var shape = (HSSFPicture)patriarch.CreatePicture(
                        ToHssfAnchor(sheet, picture.Anchor, picture.AnchorOffsetX, picture.AnchorOffsetY, picture.Width, picture.Height), index);
                    SetFlips(shape, picture.FlipHorizontal, picture.FlipVertical);
                    return shape;
                }
                case TextBoxModel textBox:
                {
                    var shape = (HSSFTextbox)patriarch.CreateTextbox(
                        ToHssfAnchor(sheet, textBox.Anchor, textBox.AnchorOffsetX, textBox.AnchorOffsetY, textBox.Width, textBox.Height));
                    shape.String = new HSSFRichTextString(textBox.Text ?? "");
                    SetCommonProperties(shape, textBox.RotationDegrees, textBox.FlipHorizontal, textBox.FlipVertical,
                        textBox.HasFill, textBox.FillColor, textBox.OutlineColor);
                    return shape;
                }
                case DrawingShapeModel drawingShape when EscherShapeType(drawingShape.Kind) is { } shapeType:
                {
                    var shape = patriarch.CreateSimpleShape(
                        ToHssfAnchor(sheet, drawingShape.Anchor, drawingShape.AnchorOffsetX, drawingShape.AnchorOffsetY, drawingShape.Width, drawingShape.Height));
                    shape.ShapeType = shapeType;
                    var line = drawingShape.Kind is DrawingShapeKind.Line;
                    SetCommonProperties(shape, drawingShape.RotationDegrees, drawingShape.FlipHorizontal, drawingShape.FlipVertical,
                        !line && drawingShape.HasFill, drawingShape.FillColor, drawingShape.OutlineColor);
                    if (line)
                    {
                        SetArrowhead(shape, 0x01D0, drawingShape.HeadArrowhead);
                        SetArrowhead(shape, 0x01D1, drawingShape.TailArrowhead);
                    }
                    else if (!string.IsNullOrEmpty(drawingShape.ShapeText))
                    {
                        shape.String = new HSSFRichTextString(drawingShape.ShapeText);
                    }
                    return shape;
                }
                default:
                    return null;
            }
        }

        // Only what changed is written, so what FreeX does not model stays as the file has it.
        private static void UpdateDrawingObject(Sheet sheet, object model, HSSFShape shape, XlsDrawingState before, XlsDrawingState now)
        {
            bool Changed(string field) =>
                before.Fields.GetValueOrDefault(field) != now.Fields.GetValueOrDefault(field);

            if (!before.SameGeometry(now, 0))
                shape.Anchor = ToHssfAnchor(sheet, new ModelCellAddress(sheet.Id, now.Row, now.Col), now.X, now.Y, now.Width, now.Height);

            if (shape is not HSSFSimpleShape simple)
                return;
            if (Changed("flipH"))
                simple.FlipHorizontal = now.Fields["flipH"] == "1";
            if (Changed("flipV"))
                simple.FlipVertical = now.Fields["flipV"] == "1";

            var (rotation, hasFill, fill, outline, text) = model switch
            {
                TextBoxModel textBox => (textBox.RotationDegrees, textBox.HasFill, textBox.FillColor, textBox.OutlineColor, textBox.Text ?? ""),
                DrawingShapeModel drawingShape => (drawingShape.RotationDegrees, drawingShape.HasFill && drawingShape.Kind is not DrawingShapeKind.Line,
                    drawingShape.FillColor, drawingShape.OutlineColor, drawingShape.ShapeText ?? ""),
                _ => (0.0, true, (CellColor?)null, (CellColor?)null, "")
            };
            if (model is PictureModel)
                return;

            if (Changed("kind") && model is DrawingShapeModel { Kind: var kind } && EscherShapeType(kind) is { } shapeType)
                simple.ShapeType = shapeType;
            if (Changed("rotation"))
                simple.RotationDegree = (short)Math.Round(rotation);
            if (Changed("noFill"))
                simple.IsNoFill = !hasFill;
            if (Changed("fill") && fill is { } fillColor)
                simple.SetFillColor(fillColor.R, fillColor.G, fillColor.B);
            if (Changed("outline") && outline is { } outlineColor)
                simple.SetLineStyleColor(outlineColor.R, outlineColor.G, outlineColor.B);
            if (Changed("text"))
                simple.String = new HSSFRichTextString(text);
            if (model is DrawingShapeModel { Kind: DrawingShapeKind.Line } line)
            {
                if (Changed("head"))
                    SetArrowhead(simple, 0x01D0, line.HeadArrowhead);
                if (Changed("tail"))
                    SetArrowhead(simple, 0x01D1, line.TailArrowhead);
            }
        }

        private static void SetFlips(HSSFSimpleShape shape, bool horizontal, bool vertical)
        {
            if (horizontal)
                shape.FlipHorizontal = true;
            if (vertical)
                shape.FlipVertical = true;
        }

        private static void SetCommonProperties(
            HSSFSimpleShape shape, double rotation, bool flipHorizontal, bool flipVertical,
            bool hasFill, CellColor? fill, CellColor? outline)
        {
            SetFlips(shape, flipHorizontal, flipVertical);
            if (rotation != 0)
                shape.RotationDegree = (short)Math.Round(rotation);
            shape.IsNoFill = !hasFill;
            if (fill is { } fillColor)
                shape.SetFillColor(fillColor.R, fillColor.G, fillColor.B);
            if (outline is { } outlineColor)
                shape.SetLineStyleColor(outlineColor.R, outlineColor.G, outlineColor.B);
        }
    }
}
