using System.Globalization;
using NPOI.HSSF.Record;
using NPOI.HSSF.UserModel;
using FreeX.Core.Model;

namespace FreeX.Core.IO;

// What an .xls holds that FreeX keeps in the file but does not show: a sheet's drawing objects
// (OBJ records) are counted by kind and set against what the reader loaded. The objects stay in
// the file when it is saved as .xls, and are left out of any other format.
public sealed partial class LegacyXlsFileAdapter
{
    private sealed class SheetObjectCounts
    {
        public int Charts;
        public int Pictures;
        public int Shapes;
        public int TextBoxes;
        public int Controls;
    }

    // Read before the drawing patriarch is built, while the sheet still lists its OBJ records.
    private static SheetObjectCounts CountSheetObjects(HSSFSheet sheet)
    {
        var counts = new SheetObjectCounts();
        foreach (var record in sheet.Sheet.Records)
        {
            if (record is not ObjRecord obj ||
                obj.SubRecords.OfType<CommonObjectDataSubRecord>().FirstOrDefault() is not { } common)
            {
                continue;
            }

            switch (common.ObjectType)
            {
                case CommonObjectType.Chart:
                    counts.Charts++;
                    break;
                case CommonObjectType.Picture:
                    counts.Pictures++;
                    break;
                case CommonObjectType.Line or CommonObjectType.Rectangle or CommonObjectType.Oval or
                    CommonObjectType.Arc or CommonObjectType.Polygon or CommonObjectType.MicrosoftOfficeDrawing:
                    counts.Shapes++;
                    break;
                case CommonObjectType.Text:
                    counts.TextBoxes++;
                    break;
                case CommonObjectType.Button or CommonObjectType.Checkbox or CommonObjectType.OptionButton or
                    CommonObjectType.Spinner or CommonObjectType.ScrollBar or CommonObjectType.ListBox or
                    CommonObjectType.GroupBox or CommonObjectType.Label or CommonObjectType.EditBox:
                    counts.Controls++;
                    break;
                // A drop-down is also the arrow of an AutoFilter, a validation list or a
                // PivotTable field (fUIObj); only a drop-down control placed on the sheet counts.
                case CommonObjectType.ComboBox when IsSheetDropDownControl(obj) && (common.Option & 0x0100) == 0:
                    counts.Controls++;
                    break;
            }
        }
        return counts;
    }

    // The list's lct field: 1 is a drop-down control, 3 an AutoFilter arrow, 6 a validation list,
    // 2, 5 and 7 a PivotTable field or AutoComplete list. Excel 365 writes 0 for a drop-down
    // control placed on a sheet.
    private static bool IsSheetDropDownControl(ObjRecord obj) => ListKind(obj) is 0 or 1;

    private static int? ListKind(ObjRecord obj)
    {
        var list = obj.SubRecords.OfType<LbsDataSubRecord>().FirstOrDefault();
        if (list?.GetType().GetField("_flags", BindingFlags) is not { } field ||
            field.GetValue(list) is not { } flags)
        {
            return null;
        }
        return (Convert.ToInt32(flags, CultureInfo.InvariantCulture) >> 8) & 0xFF;
    }

    private const System.Reflection.BindingFlags BindingFlags =
        System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;

    private static void AddUnshownObjectsWarning(IEnumerable<(SheetObjectCounts File, Sheet Sheet)> sheets, List<string> warnings)
    {
        int charts = 0, pictures = 0, shapes = 0, textBoxes = 0, controls = 0;
        foreach (var (file, sheet) in sheets)
        {
            charts += Math.Max(0, file.Charts - sheet.Charts.Count);
            pictures += Math.Max(0, file.Pictures - sheet.Pictures.Count);
            shapes += Math.Max(0, file.Shapes - sheet.DrawingShapes.Count);
            textBoxes += Math.Max(0, file.TextBoxes - sheet.TextBoxes.Count);
            controls += Math.Max(0, file.Controls - sheet.FormControls.Count);
        }

        var parts = new (int Count, string One, string Many)[]
            {
                (charts, "chart", "charts"),
                (pictures, "picture", "pictures"),
                (shapes, "shape", "shapes"),
                (textBoxes, "text box", "text boxes"),
                (controls, "form control", "form controls"),
            }
            .Where(kind => kind.Count > 0)
            .Select(kind => kind.Count.ToString(CultureInfo.InvariantCulture) + " " + (kind.Count == 1 ? kind.One : kind.Many))
            .ToList();
        if (parts.Count == 0)
            return;

        var total = charts + pictures + shapes + textBoxes + controls;
        warnings.Add(
            $"[drawings]: This workbook has {JoinKinds(parts)} that FreeX cannot show yet. " +
            (total == 1 ? "It is" : "They are") + " kept when the workbook is saved as .xls, " +
            "and left out when it is saved in another format.");
    }
}
