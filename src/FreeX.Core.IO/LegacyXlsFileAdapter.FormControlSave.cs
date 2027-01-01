using System.Globalization;
using System.Text;
using FreeX.Core.Model;
using NPOI.DDF;
using NPOI.HSSF.Model;
using NPOI.HSSF.Record;
using NPOI.HSSF.UserModel;
using NPOI.SS.Formula;
using NPOI.SS.Formula.PTG;
using NPOI.SS.UserModel;

namespace FreeX.Core.IO;

/// <summary>
/// Writes the form controls of a workbook that did not come from an .xls (say, one opened from
/// .xlsx) as Excel 97-2003 controls: a host-control shape (type 201) in the sheet's drawing, with
/// an OBJ record whose sub-records carry the control's kind and state (MS-XLS 2.4.181), and a
/// TXO with its caption. The records follow what Excel 2016 writes for each kind.
/// </summary>
public sealed partial class LegacyXlsFileAdapter
{
    private static readonly System.Reflection.MethodInfo? HssfGetEscherContainerMethod =
        typeof(HSSFShape).GetMethod(
            "GetEscherContainer",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic);

    private sealed partial class BiffWorkbookWriter
    {
        public int FormControlsWritten { get; private set; }

        private void WriteFormControls(Sheet modelSheet, HSSFSheet target)
        {
            var controls = modelSheet.FormControls.Where(control => XlsObjectType(control.Kind) is not null).ToList();
            if (controls.Count == 0)
                return;

            var patriarch = target.DrawingPatriarch as HSSFPatriarch ?? (HSSFPatriarch)target.CreateDrawingPatriarch();
            var written = new List<(FormControlModel Model, HSSFSimpleShape Shape)>();
            foreach (var control in controls)
            {
                if (ControlAnchor(modelSheet, control) is not { } anchor)
                    continue;
                try
                {
                    HSSFSimpleShape shape = HasCaption(control.Kind)
                        ? patriarch.CreateSimpleShape(anchor)
                        : (HSSFSimpleShape)patriarch.CreateComboBox(anchor);
                    written.Add((control, shape));
                }
                catch (Exception exception) when (exception is not OutOfMemoryException)
                {
                    // The control is not written; the warning counts it.
                }
            }

            var sheetIndex = _hssf.GetSheetIndex(target);
            var radioGroups = RadioGroups(written.Where(pair => pair.Model.Kind == FormControlKind.OptionButton).ToList(),
                written.Where(pair => pair.Model.Kind == FormControlKind.GroupBox).Select(pair => pair.Model).ToList());
            foreach (var (model, shape) in written)
            {
                try
                {
                    var objectId = ObjectId(shape);
                    radioGroups.TryGetValue(objectId, out var radio);
                    SetControlRecords(shape, model, sheetIndex, objectId, radio);
                    FormControlsWritten++;
                }
                catch (Exception exception) when (exception is not OutOfMemoryException)
                {
                    patriarch.RemoveShape(shape);
                }
            }
        }

        private void SetControlRecords(HSSFSimpleShape shape, FormControlModel model, int sheetIndex, int objectId, RadioLink? radio)
        {
            var objectType = XlsObjectType(model.Kind)!.Value;
            var linkedCell = radio is { } link ? link.LinkedCell : model.LinkedCell;

            // The OBJ record: parsed from the bytes Excel writes, so NPOI serializes it as read.
            var body = new List<byte>();
            AddSubRecord(body, 0x0015, Cmo(objectType, objectId, CmoOptions(model.Kind)));
            // ftMacro goes after ftCbls, ftRbo and ftSbs and before the formulas (MS-XLS 2.4.181):
            // Excel will not open a file with it elsewhere.
            var macro = MacroTokens(model.Macro);
            void AddMacro()
            {
                if (macro is not null)
                    AddSubRecord(body, 0x0004, ObjectFormula(macro));
            }
            switch (model.Kind)
            {
                case FormControlKind.CheckBox:
                    AddSubRecord(body, 0x000A, new byte[12]);
                    AddMacro();
                    AddFormulaSubRecord(body, 0x0014, linkedCell, sheetIndex);
                    AddSubRecord(body, 0x0012, CheckData(model));
                    break;
                case FormControlKind.OptionButton:
                    var (next, first) = radio is { } r ? (r.Next, r.First) : (objectId, true);
                    AddSubRecord(body, 0x000A, new byte[12]);
                    AddSubRecord(body, 0x000B, [0, 0, 0, 0, first ? (byte)1 : (byte)0, 0]);
                    AddMacro();
                    if (first)
                        AddFormulaSubRecord(body, 0x0014, linkedCell, sheetIndex);
                    AddSubRecord(body, 0x0012, CheckData(model));
                    AddSubRecord(body, 0x0011, [.. Le16(next), first ? (byte)1 : (byte)0, 0]);
                    break;
                case FormControlKind.Spinner or FormControlKind.ScrollBar:
                    AddSubRecord(body, 0x000C, ScrollData(model));
                    AddMacro();
                    AddFormulaSubRecord(body, 0x000E, linkedCell, sheetIndex);
                    break;
                case FormControlKind.DropDown or FormControlKind.ListBox:
                    AddSubRecord(body, 0x000C, ScrollData(model));
                    AddMacro();
                    AddFormulaSubRecord(body, 0x000E, linkedCell, sheetIndex);
                    body.AddRange(ListData(model, sheetIndex));
                    break;
                case FormControlKind.GroupBox:
                    AddMacro();
                    AddSubRecord(body, 0x000F, [0, 0, 0, 0, 1, 0]);
                    break;
                default:
                    AddMacro();
                    break;
            }
            // A list's data runs to the end of the record (MS-XLS 2.4.181): Excel writes no ftEnd after it.
            if (model.Kind is not (FormControlKind.DropDown or FormControlKind.ListBox))
                AddSubRecord(body, 0x0000, []);

            var parsed = ParseObjRecord(body.ToArray());
            var obj = TryGetObjRecord(shape) ?? throw new InvalidOperationException("The shape has no OBJ record.");
            var common = obj.SubRecords.OfType<CommonObjectDataSubRecord>().First();
            common.ObjectType = (CommonObjectType)objectType;
            common.Option = (short)CmoOptions(model.Kind);
            obj.SubRecords.Clear();
            obj.SubRecords.Add(common);
            foreach (var subRecord in parsed.SubRecords.Skip(1))
                obj.SubRecords.Add(subRecord);

            SetControlShapeProperties(shape, model);
            if (HasCaption(model.Kind))
            {
                shape.String = new HSSFRichTextString(model.Caption ?? "");
                if (HssfGetTextObjectRecordMethod?.Invoke(shape, null) is TextObjectRecord text)
                {
                    text.HorizontalTextAlignment = model.Kind == FormControlKind.Button ? HorizontalTextAlignment.Center : HorizontalTextAlignment.Left;
                    text.VerticalTextAlignment = model.Kind is FormControlKind.GroupBox or FormControlKind.Label ? VerticalTextAlignment.Top : VerticalTextAlignment.Center;
                    text.IsTextLocked = true;
                }
            }
        }

        // The shape's properties as Excel writes them for the kind (MS-ODRAW 2.3): a host control,
        // its text and fill settings, and its name.
        private static void SetControlShapeProperties(HSSFSimpleShape shape, FormControlModel model)
        {
            if (HssfGetEscherContainerMethod?.Invoke(shape, null) is not EscherContainerRecord container)
                return;
            if (container.GetChildById(EscherSpRecord.RECORD_ID) is EscherSpRecord sp)
                sp.ShapeType = 201;
            if (container.GetChildById(EscherOptRecord.RECORD_ID) is not EscherOptRecord options)
                return;

            var textId = options.EscherProperties.FirstOrDefault(property => property.PropertyNumber == 0x0080);
            options.EscherProperties.Clear();
            foreach (var (id, value) in ExcelControlProperties(model.Kind))
            {
                if (id == 0x0080)
                {
                    if (textId is not null)
                        options.AddEscherProperty(textId);
                    continue;
                }
                options.AddEscherProperty(id switch
                {
                    0x007F or 0x00BF or 0x017F or 0x01BF or 0x01FF => new EscherBoolProperty((short)id, value),
                    0x0181 or 0x0183 or 0x01C0 => new EscherRGBProperty((short)id, value),
                    _ => new EscherSimpleProperty((short)id, value),
                });
            }
            if (!string.IsNullOrEmpty(model.Name))
            {
                options.AddEscherProperty(new EscherComplexProperty(
                    EscherProperties.GROUPSHAPE__SHAPENAME, true, Encoding.Unicode.GetBytes(model.Name + "\0")));
            }
            options.SortProperties();
        }

        private static IEnumerable<(int Id, int Value)> ExcelControlProperties(FormControlKind kind) => kind switch
        {
            FormControlKind.Button =>
                [(0x007F, 0x01000100), (0x0080, 0), (0x0085, 1), (0x008B, 2), (0x00BF, 0x001A0008),
                 (0x0181, 0x08000043), (0x0183, 0x08000043), (0x01BF, 0x00110011)],
            FormControlKind.CheckBox or FormControlKind.OptionButton =>
                [(0x007F, 0x01000100), (0x0080, 0), (0x0085, 1), (0x008B, 2), (0x00BF, 0x001A0008), (0x017F, 0x00290029),
                 (0x0181, 0x08000040), (0x0183, 0x08000041), (0x01BF, 0x00100000), (0x01C0, 0x08000041),
                 (0x01CB, 1), (0x01FF, 0x00080000), (0x023F, 0x00020000)],
            FormControlKind.GroupBox or FormControlKind.Label =>
                [(0x007F, 0x01000100), (0x0080, 0), (0x0085, 1), (0x008B, 2), (0x00BF, 0x001A0008),
                 (0x0181, kind == FormControlKind.GroupBox ? 0x08000041 : 0x08000040), (0x0183, 0x08000041),
                 (0x01BF, kind == FormControlKind.GroupBox ? 0x00100010 : 0x00100000), (0x01C0, 0x08000040),
                 (0x01FF, 0x00080008), (0x023F, 0x00020000)],
            FormControlKind.DropDown or FormControlKind.ListBox =>
                [(0x007F, 0x01040104), (0x00BF, 0x00080008),
                 (0x0181, kind == FormControlKind.ListBox ? 0x08000041 : 0x08000040), (0x0183, 0x08000041),
                 (0x01BF, kind == FormControlKind.ListBox ? 0x00100010 : 0x00100000), (0x01C0, 0x08000040),
                 (0x01FF, 0x00080008), (0x023F, 0x00020000)],
            _ => [(0x007F, 0x01040104), (0x00BF, 0x00080008)],
        };

        private static bool HasCaption(FormControlKind kind) =>
            kind is FormControlKind.Button or FormControlKind.CheckBox or FormControlKind.OptionButton or
                FormControlKind.GroupBox or FormControlKind.Label;

        private static int? XlsObjectType(FormControlKind kind) => kind switch
        {
            FormControlKind.Button => 0x07,
            FormControlKind.CheckBox => 0x0B,
            FormControlKind.OptionButton => 0x0C,
            FormControlKind.Label => 0x0E,
            FormControlKind.Spinner => 0x10,
            FormControlKind.ScrollBar => 0x11,
            FormControlKind.ListBox => 0x12,
            FormControlKind.GroupBox => 0x13,
            FormControlKind.DropDown => 0x14,
            _ => null,
        };

        // ftCmo's options: locked (0x1), printable (0x10), auto-fill (0x2000), auto-line (0x4000),
        // as Excel sets them for each kind.
        private static int CmoOptions(FormControlKind kind) => kind switch
        {
            FormControlKind.Button => 0x4001,
            FormControlKind.CheckBox or FormControlKind.OptionButton => 0x0011,
            FormControlKind.DropDown or FormControlKind.Label => 0x4011,
            _ => 0x6011,
        };

        private static byte[] Cmo(int objectType, int objectId, int options) =>
            [.. Le16(objectType), .. Le16(objectId), .. Le16(options), .. new byte[12]];

        // ftCblsData: the check state (0 unchecked, 1 checked, 2 mixed), no accelerator, flat.
        private static byte[] CheckData(FormControlModel model)
        {
            var state = model.Value is >= 0 and <= 2 ? model.Value.Value : model.IsChecked ? 1 : 0;
            return [.. Le16(state), 0, 0, 0, 0, 3, 0];
        }

        // ftSbs: value, minimum, maximum, step, page, direction, arrow width and flags.
        private static byte[] ScrollData(FormControlModel model)
        {
            var (min, max, step, page, width, flags) = model.Kind switch
            {
                FormControlKind.Spinner => (model.Min ?? 0, model.Max ?? 30000, model.Increment ?? 1, model.PageChange ?? 10, 0x1F, 1),
                FormControlKind.ScrollBar => (model.Min ?? 0, model.Max ?? 100, model.Increment ?? 1, model.PageChange ?? 10, 0x1F, 1),
                FormControlKind.ListBox => (0, 0, 1, 5, 0x10, 1),
                _ => (0, 0, 1, 10, 0x10, 0),
            };
            var value = model.Kind is FormControlKind.Spinner or FormControlKind.ScrollBar ? model.Value ?? min : 0;
            var horizontal = model.Kind == FormControlKind.ScrollBar && IsHorizontal(model) ? 1 : 0;
            return [0, 0, 0, 0, .. Le16(value), .. Le16(min), .. Le16(max), .. Le16(step), .. Le16(page),
                .. Le16(horizontal), .. Le16(width), .. Le16(flags)];
        }

        // A scroll bar runs along its longer side, as Excel draws it.
        private static bool IsHorizontal(FormControlModel model) =>
            model.AnchorOffsets is { } offsets &&
            offsets.To.Column - offsets.From.Column > offsets.To.Row - offsets.From.Row;

        // ftLbsData (MS-XLS 2.5.(FtLbsData)): the list's cell range, its length, the selection and,
        // for a drop-down, the lines it shows.
        private byte[] ListData(FormControlModel model, int sheetIndex)
        {
            var formula = ObjectFormulaTokens(model.ListFillRange, sheetIndex, area: true);
            var fmla = new List<byte>();
            if (formula is { } tokens)
            {
                var parsed = new List<byte>();
                parsed.AddRange(Le16(tokens.Length));
                parsed.AddRange(new byte[4]);
                parsed.AddRange(tokens);
                if (parsed.Count % 2 == 1)
                    parsed.Add(0);
                fmla.AddRange(Le16(parsed.Count));
                fmla.AddRange(parsed);
            }
            else
            {
                fmla.AddRange(Le16(0));
            }

            var lines = ListLength(model.ListFillRange, sheetIndex);
            var data = new List<byte>();
            data.AddRange(Le16(0x0013));
            data.AddRange(Le16(0x1FEE));
            data.AddRange(fmla);
            data.AddRange(Le16(lines));
            data.AddRange(Le16(Math.Clamp(model.SelectedIndex ?? 0, 0, Math.Max(lines, 0))));
            data.AddRange(Le16(0x0008));
            data.AddRange(Le16(0));
            if (model.Kind == FormControlKind.DropDown)
                data.AddRange([0, 0, .. Le16(8), 0, 0, 0, 0, 0, 0]);
            return data.ToArray();
        }

        private int ListLength(string? range, int sheetIndex)
        {
            if (string.IsNullOrWhiteSpace(range))
                return 0;
            try
            {
                var tokens = HSSFFormulaParser.Parse(range, _hssf, FormulaType.NamedRange, sheetIndex);
                return tokens.Length == 1 ? tokens[0] switch
                {
                    AreaPtgBase area => area.LastRow - area.FirstRow + 1,
                    RefPtgBase => 1,
                    _ => 0,
                } : 0;
            }
            catch (Exception exception) when (exception is not OutOfMemoryException)
            {
                return 0;
            }
        }

        private void AddFormulaSubRecord(List<byte> body, int sid, string? formula, int sheetIndex)
        {
            if (ObjectFormulaTokens(formula, sheetIndex, area: false) is not { } tokens)
                return;
            AddSubRecord(body, sid, ObjectFormula(tokens));
        }

        // An ObjFmla: the tokens' size, four reserved bytes, the tokens, padded to an even length.
        private static byte[] ObjectFormula(byte[] tokens)
        {
            var data = new List<byte>();
            data.AddRange(Le16(tokens.Length));
            data.AddRange(new byte[4]);
            data.AddRange(tokens);
            if (data.Count % 2 == 1)
                data.Add(0);
            return data.ToArray();
        }

        public List<string> MacrosNotWritten { get; } = [];

        // The assigned macro as Excel writes it: a name with no formula, which a PtgName refers to.
        // A macro in this workbook may be written "[0]!Macro1" in an .xlsx; an .xls names it plain.
        private byte[]? MacroTokens(string? macro)
        {
            if (string.IsNullOrWhiteSpace(macro))
                return null;
            var name = macro.StartsWith("[0]!", StringComparison.Ordinal) ? macro[4..] : macro;
            try
            {
                var index = -1;
                for (var i = 0; i < _hssf.NumberOfNames; i++)
                {
                    if (_hssf.GetNameAt(i) is { } existing && existing.SheetIndex < 0 &&
                        string.Equals(existing.NameName, name, StringComparison.OrdinalIgnoreCase))
                    {
                        index = i;
                        break;
                    }
                }
                if (index < 0)
                {
                    var created = _hssf.CreateName();
                    created.NameName = name;
                    index = _hssf.NumberOfNames - 1;
                }
                return [0x23, .. Le16(index + 1), 0, 0];
            }
            catch (Exception exception) when (exception is not OutOfMemoryException)
            {
                MacrosNotWritten.Add(macro);
                return null;
            }
        }

        // The tokens of a cell or range reference, in the reference class Excel writes in an OBJ.
        private byte[]? ObjectFormulaTokens(string? formula, int sheetIndex, bool area)
        {
            if (string.IsNullOrWhiteSpace(formula))
                return null;
            try
            {
                var tokens = HSSFFormulaParser.Parse(formula.TrimStart('='), _hssf, FormulaType.NamedRange, sheetIndex);
                if (tokens.Length != 1 || tokens[0] is not (RefPtgBase or AreaPtgBase or Ref3DPtg or Area3DPtg))
                    return null;
                if (!area && tokens[0] is AreaPtgBase or Area3DPtg)
                    return null;
                tokens[0].PtgClass = Ptg.CLASS_REF;
                var bytes = new byte[Ptg.GetEncodedSize(tokens)];
                Ptg.SerializePtgs(tokens, bytes, 0);
                return bytes;
            }
            catch (Exception exception) when (exception is not OutOfMemoryException)
            {
                return null;
            }
        }

        private static void AddSubRecord(List<byte> body, int sid, byte[] data)
        {
            body.AddRange(Le16(sid));
            body.AddRange(Le16(data.Length));
            body.AddRange(data);
        }

        private static ObjRecord ParseObjRecord(byte[] body)
        {
            var record = new byte[4 + body.Length];
            BitConverter.GetBytes((ushort)ObjRecord.sid).CopyTo(record, 0);
            BitConverter.GetBytes((ushort)body.Length).CopyTo(record, 2);
            body.CopyTo(record, 4);
            var input = new RecordInputStream(new MemoryStream(record));
            input.NextRecord();
            return new ObjRecord(input);
        }

        private static byte[] Le16(int value) => [(byte)(value & 0xFF), (byte)((value >> 8) & 0xFF)];

        private static int ObjectId(HSSFSimpleShape shape) =>
            TryGetObjRecord(shape)?.SubRecords.OfType<CommonObjectDataSubRecord>().First().ObjectId ?? 0;

        // Option buttons in the same group box, or on the sheet outside any, are one group: each
        // names the next, the last the first, and the first carries the group's linked cell.
        private static Dictionary<int, RadioLink> RadioGroups(
            List<(FormControlModel Model, HSSFSimpleShape Shape)> buttons,
            List<FormControlModel> groupBoxes)
        {
            var links = new Dictionary<int, RadioLink>();
            foreach (var group in buttons.GroupBy(button => groupBoxes.FindIndex(box => Contains(box, button.Model))))
            {
                var members = group.ToList();
                var linkedCell = members.Select(member => member.Model.LinkedCell).FirstOrDefault(cell => !string.IsNullOrWhiteSpace(cell));
                for (var index = 0; index < members.Count; index++)
                {
                    var next = ObjectId(members[(index + 1) % members.Count].Shape);
                    links[ObjectId(members[index].Shape)] = new RadioLink(next, index == 0, linkedCell);
                }
            }
            return links;
        }

        private static bool Contains(FormControlModel box, FormControlModel button) =>
            box.AnchorOffsets is { } outer && button.AnchorOffsets is { } inner &&
            Compare(outer.From, inner.From) <= 0 && Compare(inner.To, outer.To) <= 0 &&
            CompareColumns(outer.From, inner.From) <= 0 && CompareColumns(inner.To, outer.To) <= 0;

        private static int Compare(DrawingAnchorPoint a, DrawingAnchorPoint b) =>
            a.Row != b.Row ? a.Row.CompareTo(b.Row) : a.RowOffsetEmu.CompareTo(b.RowOffsetEmu);

        private static int CompareColumns(DrawingAnchorPoint a, DrawingAnchorPoint b) =>
            a.Column != b.Column ? a.Column.CompareTo(b.Column) : a.ColumnOffsetEmu.CompareTo(b.ColumnOffsetEmu);

        private sealed record RadioLink(int Next, bool First, string? LinkedCell);

        // The control's place: its two corners' cells and offsets, in the file's units (a cell's
        // width is 1024, its height 256).
        private static HSSFClientAnchor? ControlAnchor(Sheet sheet, FormControlModel control)
        {
            var offsets = control.AnchorOffsets ?? (control.Anchor is { } range
                ? new DrawingAnchorRange(
                    new DrawingAnchorPoint(range.Start.Col - 1, 0, range.Start.Row - 1, 0),
                    new DrawingAnchorPoint(range.End.Col - 1, 0, range.End.Row - 1, 0))
                : null);
            if (offsets is null)
                return null;

            int Column(uint column, long emu) => Units(emu, GetColumnPixelWidth(sheet, column + 1), 1024);
            int Row(uint row, long emu) => Units(emu, GetRowPixelHeight(sheet, row + 1), 256);
            var from = offsets.From;
            var to = offsets.To;
            if (from.Column >= BiffMaxColumns || to.Column >= BiffMaxColumns || from.Row >= BiffMaxRows || to.Row >= BiffMaxRows)
                return null;
            var anchor = new HSSFClientAnchor(
                Column(from.Column, from.ColumnOffsetEmu), Row(from.Row, from.RowOffsetEmu),
                Column(to.Column, to.ColumnOffsetEmu), Row(to.Row, to.RowOffsetEmu),
                (short)from.Column, (int)from.Row, (short)to.Column, (int)to.Row)
            {
                AnchorType = (control.MovesWithCells, control.SizesWithCells) switch
                {
                    (true, true) => AnchorType.MoveAndResize,
                    (true, false) => AnchorType.MoveDontResize,
                    _ => AnchorType.DontMoveAndResize,
                },
            };
            return anchor;
        }

        private static int Units(long emu, double cellPixels, int units) =>
            cellPixels <= 0 ? 0 : Math.Clamp((int)Math.Round(emu / 9525.0 / cellPixels * units), 0, units - 1);
    }
}
