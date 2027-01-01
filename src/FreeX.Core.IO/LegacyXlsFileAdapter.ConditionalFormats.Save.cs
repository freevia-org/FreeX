using System.Buffers.Binary;
using System.Globalization;
using FreeX.Core.Model;
using NPOI.HSSF.Record;
using NPOI.HSSF.Record.CF;
using NPOI.HSSF.UserModel;
using NPOI.SS.Formula.PTG;
using NPOI.SS.UserModel;
using NPOI.SS.Util;
using ExtendedColor = NPOI.HSSF.Record.Common.ExtendedColor;
using ModelBorderStyle = FreeX.Core.Model.BorderStyle;
using ModelCellStyle = FreeX.Core.Model.CellStyle;

namespace FreeX.Core.IO;

/// <summary>
/// Saving conditional formats to the Excel 97-2003 format, as Excel writes them: the rules for the
/// same cells share a CF block, up to the three a block holds, in the rules' order. A cell value or formula rule, and each kind Excel 2007 added
/// (top 10, above average, unique and duplicate values, text, blanks, errors, dates), is a CF
/// record whose relative references are offsets, with a CFEx record giving its place in the order,
/// Stop If True, its kind and its full colors; for an Excel 2007 kind the CF record holds the
/// formula Excel writes for Excel 97-2003, which gives the same result there. Color scales, data
/// bars and icon sets are CF12 records.
/// </summary>
public sealed partial class LegacyXlsFileAdapter
{
    private const string ConditionalFormatKind = "conditional formats";

    private static readonly System.Reflection.FieldInfo? Cf12HeaderFutureField =
        typeof(CFHeader12Record).GetField("futureHeader", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);

    private sealed partial class BiffWorkbookWriter
    {
        private int _conditionalFormatsNotSaved;
        private IReadOnlyDictionary<SheetId, string>? _currentCfFingerprint;

        // A sheet whose rules are as the file has them keeps its records, so what the model does
        // not hold stays; any other sheet has its rules written from the model.
        private void WriteConditionalFormats(Sheet sheet, HSSFSheet target, int sheetIndex)
        {
            if (_source is not null && ConditionalFormatsAsLoaded(sheet.Id))
                return;
            if (SheetRecordsField?.GetValue(target.Sheet) is not System.Collections.IList records || CfHeadersField is null)
            {
                _conditionalFormatsNotSaved += sheet.ConditionalFormats.Count;
                return;
            }

            if (CfHeadersField.GetValue(target.Sheet.ConditionalFormattingTable) is System.Collections.IList headers)
                headers.Clear();
            for (var index = records.Count - 1; index >= 0; index--)
            {
                // CFEx records, and the CF12 records Excel writes after them for a block's fourth
                // rule and later ones; the rules are all written again below.
                if (records[index] is UnknownRecord { Sid: CfExSid } or CFRule12Record)
                    records.RemoveAt(index);
            }
            if (sheet.ConditionalFormats.Count == 0)
                return;

            var formats = (HSSFSheetConditionalFormatting)target.SheetConditionalFormatting;
            var extensions = new List<UnknownRecord>();
            var blocks = new Dictionary<string, (int Index, int Rules)>(StringComparer.Ordinal);
            var priority = 0;
            foreach (var format in sheet.ConditionalFormats.OrderBy(format => format.Priority))
            {
                try
                {
                    if (WriteConditionalFormat(target, formats, format, sheetIndex, priority + 1, blocks) is not { } written)
                    {
                        _conditionalFormatsNotSaved++;
                        continue;
                    }
                    priority++;
                    if (!ReferenceEquals(written, NoExtension))
                        extensions.Add(written);
                }
                catch (Exception)
                {
                    // A rule the format cannot hold is left out, with the warning; it never fails the
                    // save. NPOI throws many kinds here (a reference to another workbook gives its
                    // own RuntimeException), so every exception counts.
                    _conditionalFormatsNotSaved++;
                }
            }

            var at = records.IndexOf(target.Sheet.ConditionalFormattingTable) + 1;
            if (at <= 0)
                return;
            foreach (var record in extensions)
                records.Insert(at++, record);
        }

        // Adds the rule to the open block for the same cells, or to a block of its own; returns its
        // CFEx record, NoExtension for a CF12 rule, or null when the rule cannot be written. Blocks
        // are numbered in order from 1, as Excel numbers them; a CF rule's CFEx names its block and
        // its place there.
        private UnknownRecord? WriteConditionalFormat(
            HSSFSheet target, HSSFSheetConditionalFormatting formats, ConditionalFormat format, int sheetIndex, int priority,
            Dictionary<string, (int Index, int Rules)> blocks)
        {
            var regions = Regions(format);
            if (regions.Length == 0)
                return null;
            var anchor = (Row: regions[0].FirstRow, Col: regions[0].FirstColumn);

            var rule12 = format.RuleType switch
            {
                CfRuleType.ColorScale => ColorScaleRule(formats, format, sheetIndex),
                CfRuleType.DataBar => DataBarRule(formats, format, sheetIndex),
                CfRuleType.IconSet => IconSetRule(formats, format, sheetIndex),
                // Excel 97-2003 has no formula for a top or bottom rule over two ranges, so Excel
                // writes that rule only in its newer record; so does FreeX.
                CfRuleType.Top10 when regions.Length > 1 => TopBottomRule(formats, target, format, priority),
                _ => null,
            };
            if (rule12 is not null)
            {
                var record12 = (CFRule12Record)rule12.CfRuleRecord;
                record12.Priority = priority;
                Cf12OptionsField?.SetValue(record12, (byte)(0x01 | (format.StopIfTrue ? 0x02 : 0)));
                var index12 = formats.AddConditionalFormatting(regions, rule12);
                var header12 = target.Sheet.ConditionalFormattingTable.Get(index12).Header;
                header12.ID = index12 + 1;
                // Excel refuses the file unless the CF12 header says its range is the block's (fRef).
                if (Cf12HeaderFutureField?.GetValue(header12) is NPOI.HSSF.Record.Common.FtrHeader future)
                    future.GrbitFrt = 1;
                return NoExtension;
            }

            var (rule, template, parameters) = ClassicRule(formats, format, regions, anchor, sheetIndex);
            if (rule is null)
                return null;
            var colors = ApplyDxf(rule, format.FormatIfTrue);
            var cells = string.Join(",", regions.Select(region => region.FormatAsString()));
            int index, place;
            if (blocks.TryGetValue(cells, out var open) && open.Rules < MaxRulesPerBlock)
            {
                index = open.Index;
                place = open.Rules;
                formats.GetConditionalFormattingAt(index).AddRule(rule);
            }
            else
            {
                index = formats.AddConditionalFormatting(regions, rule);
                place = 0;
            }
            blocks[cells] = (index, place + 1);
            var header = target.Sheet.ConditionalFormattingTable.Get(index).Header;
            header.ID = index + 1;
            return CfExRecord(header, (CFRuleRecord)rule.CfRuleRecord, place, priority, format.StopIfTrue, template, parameters, colors);
        }

        // A CF block (CFHeader) holds at most three CF records.
        private const int MaxRulesPerBlock = 3;

        // Stands for "written, with no CFEx record"; never added to the sheet.
        private static readonly UnknownRecord NoExtension = new(0, []);

        private bool ConditionalFormatsAsLoaded(SheetId sheetId)
        {
            _currentCfFingerprint ??= ComputeUnmodeledFeatureFingerprint(_workbook);
            return _source!.UnmodeledFeatureFingerprint.TryGetValue(sheetId, out var loaded) &&
                   _currentCfFingerprint.TryGetValue(sheetId, out var current) &&
                   KindHashes(loaded).GetValueOrDefault(ConditionalFormatKind) == KindHashes(current).GetValueOrDefault(ConditionalFormatKind);
        }

        private void AddConditionalFormatWarnings()
        {
            if (_conditionalFormatsNotSaved > 0)
            {
                Warnings.Add(string.Create(
                    CultureInfo.InvariantCulture,
                    $"[xls-limits]: {_conditionalFormatsNotSaved:N0} conditional format{(_conditionalFormatsNotSaved == 1 ? " is" : "s are")} beyond row 65,536 or column IV, or {(_conditionalFormatsNotSaved == 1 ? "has" : "have")} a formula the Excel 97-2003 format cannot hold (a reference to another sheet or workbook, an array constant, a union or an intersection); {(_conditionalFormatsNotSaved == 1 ? "it was" : "they were")} not saved."));
            }
        }

        private static CellRangeAddress[] Regions(ConditionalFormat format) =>
            format.AllRanges
                .Where(range => range.Start.Row <= MaxRowsBiff8 && range.Start.Col <= MaxColumnsBiff8)
                .Select(range => new CellRangeAddress(
                    (int)range.Start.Row - 1,
                    (int)Math.Min(range.End.Row, MaxRowsBiff8) - 1,
                    (int)range.Start.Col - 1,
                    (int)Math.Min(range.End.Col, MaxColumnsBiff8) - 1))
                .ToArray();

        private static string AbsoluteRange(CellRangeAddress region)
        {
            var first = new CellReference(region.FirstRow, region.FirstColumn, true, true).FormatAsString();
            return region.FirstRow == region.LastRow && region.FirstColumn == region.LastColumn
                ? first
                : first + ":" + new CellReference(region.LastRow, region.LastColumn, true, true).FormatAsString();
        }

        // A cell value or formula rule, or a kind Excel 2007 added, as the formula Excel writes
        // for it (checked against Excel's own .xls), with the kind for the CFEx record.
        private (HSSFConditionalFormattingRule? Rule, int Template, byte[] Parameters) ClassicRule(
            HSSFSheetConditionalFormatting formats, ConditionalFormat format, CellRangeAddress[] regions,
            (int Row, int Col) anchor, int sheetIndex)
        {
            var cell = new CellReference(anchor.Row, anchor.Col).FormatAsString();
            var absolute = regions.Select(AbsoluteRange).ToList();
            var list = string.Join(",", absolute);
            var grouped = "(" + list + ")";
            var first = absolute[0];
            var parameters = new byte[16];
            string? formula;
            int template;
            switch (format.RuleType)
            {
                case CfRuleType.CellValue:
                {
                    var two = format.Operator is CfOperator.Between or CfOperator.NotBetween;
                    var value1 = CfPtgs(format.Value1, anchor, sheetIndex);
                    if (value1 is null)
                        return (null, 0, parameters);
                    var rule = two
                        ? (HSSFConditionalFormattingRule)formats.CreateConditionalFormattingRule(ToComparison(format.Operator), "0", "0")
                        : (HSSFConditionalFormattingRule)formats.CreateConditionalFormattingRule(ToComparison(format.Operator), "0");
                    var record = rule.CfRuleRecord;
                    record.ParsedExpression1 = value1;
                    record.ParsedExpression2 = two ? CfPtgs(format.Value2, anchor, sheetIndex) ?? value1 : [];
                    return (rule, 0x00, parameters);
                }
                case CfRuleType.Formula:
                    formula = format.FormulaText;
                    template = 0x01;
                    break;
                case CfRuleType.Top10:
                {
                    var rank = Math.Clamp(format.TopBottomRank, 1, 1000);
                    var top = format.AboveAverage;
                    var pick = top ? "LARGE" : "SMALL";
                    var compare = top ? "<=" : ">=";
                    formula = format.TopBottomPercent
                        ? $"IF(INT(COUNT({list})*{rank}%)>0,{pick}({grouped},INT(COUNT({list})*{rank}%)),{(top ? "MAX" : "MIN")}({list})){compare}{cell}"
                        : $"{pick}({grouped},MIN({rank},COUNT({list}))){compare}{cell}";
                    template = 0x05;
                    parameters[0] = (byte)((top ? 0x01 : 0) | (format.TopBottomPercent ? 0x02 : 0));
                    BinaryPrimitives.WriteUInt16LittleEndian(parameters.AsSpan(1), (ushort)rank);
                    break;
                }
                case CfRuleType.AboveAverage when format.StdDevCount is > 0:
                {
                    var deviations = format.StdDevCount.Value;
                    formula = format.AboveAverage
                        ? $"({cell}-AVERAGE({list}))>=STDEVP({list})*({deviations})"
                        : $"({cell}-AVERAGE({list}))<=STDEVP({list})*(-{deviations})";
                    template = format.AboveAverage ? 0x19 : 0x1A;
                    BinaryPrimitives.WriteUInt16LittleEndian(parameters, (ushort)deviations);
                    break;
                }
                case CfRuleType.AboveAverage:
                {
                    var compare = (format.AboveAverage ? ">" : "<") + (format.EqualAverage ? "=" : "");
                    var average = absolute.Count == 1
                        ? $"AVERAGE(IF(ISERROR({first}),\"\",IF(ISBLANK({first}),\"\",{first})))"
                        : $"AVERAGE({list})";
                    formula = $"{cell}{compare}{average}";
                    template = (format.AboveAverage, format.EqualAverage) switch
                    {
                        (true, false) => 0x19,
                        (false, false) => 0x1A,
                        (true, true) => 0x1D,
                        _ => 0x1E,
                    };
                    break;
                }
                case CfRuleType.UniqueValues or CfRuleType.DuplicateValues:
                    formula = $"AND(COUNTIF({first},{cell}){(format.RuleType == CfRuleType.UniqueValues ? "=1" : ">1")},NOT(ISBLANK({cell})))";
                    template = format.RuleType == CfRuleType.UniqueValues ? 0x07 : 0x1B;
                    break;
                case CfRuleType.ContainsText or CfRuleType.NotContainsText or CfRuleType.BeginsWith or CfRuleType.EndsWith:
                    formula = format.TextRuleText is not null
                        ? XlsxAdvancedConditionalFormatWriter.BuildSynthesizedTextRuleFormula(format.RuleType, format.TextRuleText, cell)
                        : format.FormulaText;
                    template = 0x08;
                    parameters[0] = format.RuleType switch
                    {
                        CfRuleType.NotContainsText => 1,
                        CfRuleType.BeginsWith => 2,
                        CfRuleType.EndsWith => 3,
                        _ => 0,
                    };
                    break;
                case CfRuleType.Blanks or CfRuleType.NoBlanks or CfRuleType.Errors or CfRuleType.NoErrors:
                    formula = format.FormulaText ?? XlsxAdvancedConditionalFormatWriter.BuildSynthesizedBlankOrErrorRuleFormula(format.RuleType, cell);
                    template = format.RuleType switch
                    {
                        CfRuleType.Blanks => 0x09,
                        CfRuleType.NoBlanks => 0x0A,
                        CfRuleType.Errors => 0x0B,
                        _ => 0x0C,
                    };
                    break;
                case CfRuleType.DateOccurring:
                {
                    var period = XlsxAdvancedConditionalFormatMetadata.NormalizeDateOccurringPeriod(format.DateOccurringPeriod);
                    formula = format.FormulaText ?? XlsxAdvancedConditionalFormatWriter.BuildSynthesizedDateOccurringRuleFormula(period, cell);
                    // The template, and the period's number as the template's parameter.
                    (template, parameters[0]) = period switch
                    {
                        "today" => (0x0F, (byte)0),
                        "tomorrow" => (0x10, (byte)6),
                        "yesterday" => (0x11, (byte)1),
                        "last7Days" => (0x12, (byte)2),
                        "lastMonth" => (0x13, (byte)5),
                        "nextMonth" => (0x14, (byte)8),
                        "thisWeek" => (0x15, (byte)3),
                        "nextWeek" => (0x16, (byte)7),
                        "lastWeek" => (0x17, (byte)4),
                        _ => (0x18, (byte)9),
                    };
                    break;
                }
                default:
                    return (null, 0, parameters);
            }

            var ptgs = CfPtgs(formula, anchor, sheetIndex);
            if (ptgs is null)
                return (null, 0, parameters);
            var created = (HSSFConditionalFormattingRule)formats.CreateConditionalFormattingRule("TRUE");
            created.CfRuleRecord.ParsedExpression1 = ptgs;
            return (created, template, parameters);
        }

        // A formula as the model holds it (seen from the range's top-left cell), with each relative
        // reference stored as Excel stores it: an offset, in a RefN or AreaN token.
        private Ptg[]? CfPtgs(string? text, (int Row, int Col) anchor, int sheetIndex)
        {
            if (string.IsNullOrWhiteSpace(text))
                return null;
            // As for a cell: a function newer than the format is called through a hidden name, as
            // Excel does (_xlfn.IFERROR); NPOI's add-in call showed in Excel but never applied.
            var formula = ToBiffFormula(text.Trim());
            var parsed = CheckedCfTokens(NPOI.HSSF.Model.HSSFFormulaParser.Parse(formula, _hssf, NPOI.SS.Formula.FormulaType.Cell, sheetIndex));
            // A range passed to such a function is a reference, as Excel writes it; as a value
            // (NPOI's choice) AGGREGATE(9,6,A1:A5) never applied.
            ExcelNamedCallArguments.UseReferenceClass(parsed);
            return parsed.Select(ptg => ToOffsetToken(ptg, anchor)).ToArray();
        }

        // Excel refuses the whole file ("Office has detected a problem with this file") for an
        // array constant or a union in a conditional format, as its own dialog refuses them and
        // intersections; and the format has no reference to another sheet. Such a rule is left out.
        private static Ptg[] CheckedCfTokens(Ptg[] parsed)
        {
            if (parsed.Any(ptg => ptg is Ref3DPtg or Area3DPtg or DeletedRef3DPtg or DeletedArea3DPtg))
                throw new NotSupportedException("The Excel 97-2003 format has no conditional format that refers to another sheet.");
            if (LegacyXlsDataValidations.HasTokensExcelRefuses(parsed))
                throw new NotSupportedException("Excel has no conditional format with an array constant, a union or an intersection.");
            return parsed;
        }

        private static Ptg ToOffsetToken(Ptg ptg, (int Row, int Col) anchor)
        {
            var relative = ptg switch
            {
                RefPtg reference => reference.IsRowRelative || reference.IsColRelative,
                AreaPtg area => area.IsFirstRowRelative || area.IsLastRowRelative || area.IsFirstColRelative || area.IsLastColRelative,
                _ => false,
            };
            if (!relative)
                return ptg;
            var moved = RelocateRelativeParts(ptg, -anchor.Row, -anchor.Col);
            var bytes = new byte[moved.Size];
            Ptg.SerializePtgs([moved], bytes, 0);
            // tRef 0x24/0x44/0x64 and tArea 0x25/0x45/0x65 become tRefN 0x2C/... and tAreaN 0x2D/...
            bytes[0] += 0x08;
            return Ptg.ReadTokens(bytes.Length, new NPOI.Util.LittleEndianByteArrayInputStream(bytes))[0];
        }

        private static ComparisonOperator ToComparison(CfOperator op) => op switch
        {
            CfOperator.NotBetween => ComparisonOperator.NotBetween,
            CfOperator.Equal => ComparisonOperator.Equal,
            CfOperator.NotEqual => ComparisonOperator.NotEqual,
            CfOperator.GreaterThan => ComparisonOperator.GreaterThan,
            CfOperator.LessThan => ComparisonOperator.LessThan,
            CfOperator.GreaterThanOrEqual => ComparisonOperator.GreaterThanOrEqual,
            CfOperator.LessThanOrEqual => ComparisonOperator.LessThanOrEqual,
            _ => ComparisonOperator.Between,
        };

        // The rule's format in the CF record, in the palette's colors; returns the full colors for
        // the CFEx record, by the part they color (0x04 pattern, 0x05 fill, 0x07-0x0A borders, 0x0D text).
        private Dictionary<int, CellColor> ApplyDxf(HSSFConditionalFormattingRule rule, ModelCellStyle? style)
        {
            var colors = new Dictionary<int, CellColor>();
            if (style is null)
                return colors;

            var bold = style.DxfBold ?? (style.Bold ? true : null);
            var italic = style.DxfItalic ?? (style.Italic ? true : null);
            var underline = style.DxfUnderline ?? (style.Underline ? true : null);
            var strike = style.DxfStrikethrough ?? (style.Strikethrough ? true : null);
            var fontColor = style.DxfFontColor ?? (style.FontColor != CellColor.Black ? style.FontColor : null);
            if (bold is not null || italic is not null || underline is not null || strike is not null || fontColor is not null)
            {
                var font = (HSSFFontFormatting)rule.CreateFontFormatting();
                if (bold is not null || italic is not null)
                    font.SetFontStyle(italic == true, bold == true);
                if (underline is not null)
                    // Excel offers none, single and double in a rule's font.
                    font.UnderlineType = underline != true ? FontUnderlineType.None
                        : style.DoubleUnderline ? FontUnderlineType.Double : FontUnderlineType.Single;
                if (strike is not null)
                    font.IsStrikeout = strike == true;
                if (fontColor is { } text)
                {
                    font.FontColorIndex = PaletteIndex(text);
                    colors[0x0D] = text;
                }
            }

            var patterned = style.FillPatternStyle is not (CellFillPatternStyle.None or CellFillPatternStyle.Solid);
            if (style.FillColor is not null || (patterned && style.FillPatternColor is not null))
            {
                var pattern = (HSSFPatternFormatting)rule.CreatePatternFormatting();
                if (style.FillColor is { } background)
                {
                    pattern.FillBackgroundColor = PaletteIndex(background);
                    colors[0x05] = background;
                }
                if (patterned)
                {
                    pattern.FillPattern = ToNpoiFillPattern(style.FillPatternStyle, style.FillColor.HasValue);
                    if (style.FillPatternColor is { } foreground)
                    {
                        pattern.FillForegroundColor = PaletteIndex(foreground);
                        colors[0x04] = foreground;
                    }
                }
            }

            var borders = new (CellBorder Border, int Part)[]
            {
                (style.BorderTop, 0x07), (style.BorderBottom, 0x08), (style.BorderLeft, 0x09), (style.BorderRight, 0x0A),
            };
            if (borders.Any(item => item.Border.Style != ModelBorderStyle.None))
            {
                var border = (HSSFBorderFormatting)rule.CreateBorderFormatting();
                foreach (var (item, part) in borders)
                {
                    if (item.Style == ModelBorderStyle.None)
                        continue;
                    var index = PaletteIndex(item.Color);
                    var line = ToNpoiBorderStyle(item.Style);
                    switch (part)
                    {
                        case 0x07: border.BorderTop = line; border.TopBorderColor = index; break;
                        case 0x08: border.BorderBottom = line; border.BottomBorderColor = index; break;
                        case 0x09: border.BorderLeft = line; border.LeftBorderColor = index; break;
                        default: border.BorderRight = line; border.RightBorderColor = index; break;
                    }
                    colors[part] = item.Color;
                }
            }
            return colors;
        }

        private HSSFConditionalFormattingRule TopBottomRule(
            HSSFSheetConditionalFormatting formats, HSSFSheet target, ConditionalFormat format, int priority)
        {
            // The format, taken from a CF rule made for it, with its full colors after it.
            var styled = (HSSFConditionalFormattingRule)formats.CreateConditionalFormattingRule("TRUE");
            var colors = ApplyDxf(styled, format.FormatIfTrue);
            var dxf = DxfWithColors((CFRuleRecord)styled.CfRuleRecord, colors);

            var body = new List<byte>();
            void U16(int value) => body.AddRange(BitConverter.GetBytes((ushort)value));
            U16(CFRule12Record.sid);
            body.AddRange(new byte[10]);
            body.Add(5);
            body.Add(0);
            U16(0);
            U16(0);
            body.AddRange(BitConverter.GetBytes(dxf.Length));
            body.AddRange(dxf);
            // DXFN12List: with no format (cbdxf 0) 2 reserved bytes stand in its place.
            if (dxf.Length == 0)
                U16(0);
            U16(0);
            body.Add((byte)(0x01 | (format.StopIfTrue ? 0x02 : 0)));
            U16(priority);
            U16(0x05);
            body.Add(16);
            body.AddRange(new byte[16]);
            U16(4);
            body.Add(0);
            body.Add((byte)((format.AboveAverage ? 0x01 : 0) | (format.TopBottomPercent ? 0x02 : 0)));
            U16(Math.Clamp(format.TopBottomRank, 1, 1000));

            var bytes = new byte[body.Count + 4];
            BinaryPrimitives.WriteUInt16LittleEndian(bytes, (ushort)CFRule12Record.sid);
            BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(2), (ushort)body.Count);
            body.CopyTo(bytes, 4);
            var input = new RecordInputStream(new MemoryStream(bytes));
            input.NextRecord();
            return new HSSFConditionalFormattingRule(target, new CFRule12Record(input));
        }

        private HSSFConditionalFormattingRule ColorScaleRule(HSSFSheetConditionalFormatting formats, ConditionalFormat format, int sheetIndex)
        {
            var rule = (HSSFConditionalFormattingRule)formats.CreateConditionalFormattingColorScaleRule();
            var record = (CFRule12Record)rule.CfRuleRecord;
            Cf12TemplateField?.SetValue(record, 0x02);
            var points = format.UseThreeColorScale
                ? new[]
                {
                    (format.MinThresholdType, format.MinThresholdValue, format.MinColor, 0.0),
                    (format.MidThresholdType, format.MidThresholdValue, format.MidColor, 0.5),
                    (format.MaxThresholdType, format.MaxThresholdValue, format.MaxColor, 1.0),
                }
                : new[]
                {
                    (format.MinThresholdType, format.MinThresholdValue, format.MinColor, 0.0),
                    (format.MaxThresholdType, format.MaxThresholdValue, format.MaxColor, 1.0),
                };
            var thresholds = new ColorGradientThreshold[points.Length];
            var colors = new ExtendedColor[points.Length];
            for (var index = 0; index < points.Length; index++)
            {
                var (type, value, color, position) = points[index];
                thresholds[index] = new ColorGradientThreshold { Position = position };
                SetThreshold(thresholds[index], type, value, sheetIndex);
                colors[index] = Rgb(color);
            }
            var scale = record.ColorGradientFormatting;
            scale.NumControlPoints = points.Length;
            scale.Thresholds = thresholds;
            scale.Colors = colors;
            return rule;
        }

        private HSSFConditionalFormattingRule DataBarRule(HSSFSheetConditionalFormatting formats, ConditionalFormat format, int sheetIndex)
        {
            var rule = (HSSFConditionalFormattingRule)formats.CreateConditionalFormattingRule(new HSSFExtendedColor(Rgb(format.DataBarColor)));
            var record = (CFRule12Record)rule.CfRuleRecord;
            Cf12TemplateField?.SetValue(record, 0x03);
            var bar = record.DataBarFormatting;
            bar.IsIconOnly = !format.DataBarShowValue;
            bar.PercentMin = (byte)Math.Clamp(format.DataBarMinLength ?? 0, 0, 100);
            bar.PercentMax = (byte)Math.Clamp(format.DataBarMaxLength ?? 100, 0, 100);
            var min = new DataBarThreshold();
            SetThreshold(min, format.DataBarMinThresholdType, format.DataBarMinThresholdValue, sheetIndex);
            var max = new DataBarThreshold();
            SetThreshold(max, format.DataBarMaxThresholdType, format.DataBarMaxThresholdValue, sheetIndex);
            bar.ThresholdMin = min;
            bar.ThresholdMax = max;
            return rule;
        }

        private HSSFConditionalFormattingRule IconSetRule(HSSFSheetConditionalFormatting formats, ConditionalFormat format, int sheetIndex)
        {
            var set = IconSet.ByName(format.IconSetStyle ?? "3TrafficLights1") ?? IconSet.GYR_3_TRAFFIC_LIGHTS;
            var rule = (HSSFConditionalFormattingRule)formats.CreateConditionalFormattingRule(set);
            var record = (CFRule12Record)rule.CfRuleRecord;
            Cf12TemplateField?.SetValue(record, 0x04);
            var icons = record.MultiStateFormatting;
            icons.IsIconOnly = !format.IconSetShowValue;
            icons.IsReversed = format.IconSetReverse;
            var thresholds = new Threshold[set.num];
            for (var index = 0; index < set.num; index++)
            {
                var source = format.IconSetThresholds.Count == set.num
                    ? format.IconSetThresholds[index]
                    : new CfThresholdModel(CfThresholdType.Percent, Number(Math.Round(100.0 * index / set.num)));
                var threshold = new IconMultiStateThreshold();
                SetThreshold(threshold, source.Type, source.Value, sheetIndex);
                threshold.SetEquals((byte)(source.GreaterThanOrEqual == false ? 0 : 1));
                thresholds[index] = threshold;
            }
            icons.Thresholds = thresholds;
            return rule;
        }

        // A lowest or highest value has no number in the record: Excel writes none, and NPOI
        // reads none, so one written anyway made the rest of the file unreadable.
        private void SetThreshold(Threshold threshold, CfThresholdType type, string? value, int sheetIndex)
        {
            threshold.Type = type switch
            {
                CfThresholdType.Min or CfThresholdType.AutoMin => 2,
                CfThresholdType.Max or CfThresholdType.AutoMax => 3,
                CfThresholdType.Percent => 4,
                CfThresholdType.Percentile => 5,
                CfThresholdType.Formula => 7,
                _ => 1,
            };
            threshold.ParsedExpression = [];
            threshold.Value = null;
            if (threshold.Type is 2 or 3)
                return;
            if (double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var number))
            {
                threshold.Value = number;
                if (threshold.Type == 7)
                    threshold.Type = 1;
                return;
            }
            if (!string.IsNullOrWhiteSpace(value))
            {
                threshold.ParsedExpression = CheckedCfTokens(NPOI.HSSF.Model.HSSFFormulaParser.Parse(
                    ToBiffFormula(value.Trim()), _hssf, NPOI.SS.Formula.FormulaType.Cell, sheetIndex));
                threshold.Type = 7;
                return;
            }
            threshold.Value = 0;
        }

        private static ExtendedColor Rgb(RgbColor color) =>
            new() { Type = 2, RGBA = [color.R, color.G, color.B, 0xFF] };

        // A DXFN12: the CF rule's DXFN, then its full colors (an XFExtNoFRT) when it has any;
        // empty when the rule has no format.
        private static byte[] DxfWithColors(CFRuleRecord rule, Dictionary<int, CellColor> colors)
        {
            // CF: ct, cp, cce1, cce2, the DXFN, then the two formulas.
            var body = rule.Serialize().AsSpan(4);
            var formulas = BinaryPrimitives.ReadUInt16LittleEndian(body[2..]) + BinaryPrimitives.ReadUInt16LittleEndian(body[4..]);
            var dxf = new List<byte>(body.Slice(6, body.Length - 6 - formulas).ToArray());
            if (dxf.Count == 6 && colors.Count == 0)
                return [];
            if (colors.Count == 0)
                return dxf.ToArray();
            dxf.AddRange([0, 0, 0xFF, 0xFF, 0, 0]);
            dxf.AddRange(BitConverter.GetBytes((ushort)colors.Count));
            foreach (var (part, color) in colors.OrderBy(item => item.Key))
            {
                dxf.AddRange(BitConverter.GetBytes((ushort)part));
                dxf.AddRange(BitConverter.GetBytes((ushort)20));
                dxf.AddRange([2, 0, 0, 0, color.R, color.G, color.B, 0xFF]);
                dxf.AddRange(new byte[8]);
            }
            return dxf.ToArray();
        }

        // CFEx (MS-XLS 2.4.42) for a CF rule: its place in the order, Stop If True, its kind and,
        // when it has colors, the rule's DXFN again with the full colors after it, as Excel writes.
        private static UnknownRecord CfExRecord(
            CFHeaderBase header, CFRuleRecord rule, int place, int priority, bool stopIfTrue, int template,
            byte[] parameters, Dictionary<int, CellColor> colors)
        {
            var data = new List<byte>();
            void U16(int value) => data.AddRange(BitConverter.GetBytes((ushort)value));
            var bounds = header.EnclosingCellRange;
            U16(CfExSid);
            U16(1);
            U16(bounds.FirstRow);
            U16(bounds.LastRow);
            U16(bounds.FirstColumn);
            U16(bounds.LastColumn);
            data.AddRange(new byte[4]);
            U16(header.ID);
            U16(place);
            data.Add(rule.ComparisonOperation);
            data.Add((byte)template);
            U16(priority);
            data.Add((byte)(stopIfTrue ? 0x03 : 0x01));
            data.Add((byte)(colors.Count > 0 ? 1 : 0));
            if (colors.Count > 0)
            {
                var dxf = DxfWithColors(rule, colors);
                data.AddRange(BitConverter.GetBytes(dxf.Length));
                data.AddRange(dxf);
            }
            data.Add(16);
            var block = new byte[16];
            parameters.AsSpan(0, Math.Min(16, parameters.Length)).CopyTo(block);
            data.AddRange(block);
            return new UnknownRecord(CfExSid, data.ToArray());
        }
    }
}
