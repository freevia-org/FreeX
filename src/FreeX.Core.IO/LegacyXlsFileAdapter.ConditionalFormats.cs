using System.Buffers.Binary;
using System.Globalization;
using System.Reflection;
using FreeX.Core.Model;
using NPOI.HSSF.Model;
using NPOI.HSSF.Record;
using NPOI.HSSF.Record.Aggregates;
using NPOI.HSSF.Record.CF;
using NPOI.HSSF.Record.Common;
using NPOI.HSSF.UserModel;
using NPOI.SS.Formula.PTG;
using NPOI.SS.UserModel;
using NPOI.SS.Util;
using ModelCellStyle = FreeX.Core.Model.CellStyle;
using RecordFontFormatting = NPOI.HSSF.Record.CF.FontFormatting;
using ExtendedColor = NPOI.HSSF.Record.Common.ExtendedColor;

namespace FreeX.Core.IO;

/// <summary>
/// Conditional formats in the Excel 97-2003 format, read from the records as Excel writes them.
/// <para>
/// A rule of Excel 97-2003 is a CF record: a cell value comparison or a formula, with relative
/// references held as offsets from the cell being formatted (Excel's =B2&gt;A2 on B2 is stored as
/// A1&gt;IV1). Excel 2007 and later add a CFEx record for each such rule, with the rule's place in
/// the order, its "Stop If True", the colors as Excel shows them, and the kind of rule it was made
/// as (top 10, above average, duplicate values, text that contains, blanks, dates): the CF record
/// then holds a formula that gives the same result in Excel 97-2003. Color scales, data bars and
/// icon sets are CF12 records, which Excel 97-2003 does not read.
/// </para>
/// <para>
/// NPOI's reader showed the offsets as if they were addresses (=A1&gt;IV1), gave every rule the
/// first place, read a bold or italic rule as underlined, and left out the CF12 records and the
/// CFEx records: an .xls lost its color scales, data bars and icon sets on opening, and its top 10,
/// average, duplicate, text and blank rules came in as plain formulas in the palette's colors.
/// </para>
/// </summary>
public sealed partial class LegacyXlsFileAdapter
{
    private const short CfExSid = 0x087B;
    private const int MaxRowsBiff8 = 65536;
    private const int MaxColumnsBiff8 = 256;

    private static readonly FieldInfo? SheetRecordsField =
        typeof(InternalSheet).GetField("records", BindingFlags.NonPublic | BindingFlags.Instance);
    private static readonly FieldInfo? CfHeadersField =
        typeof(ConditionalFormattingTable).GetField("_cfHeaders", BindingFlags.NonPublic | BindingFlags.Instance);
    private static readonly FieldInfo? Cf12OptionsField =
        typeof(CFRule12Record).GetField("ext_opts", BindingFlags.NonPublic | BindingFlags.Instance);
    private static readonly FieldInfo? Cf12TemplateField =
        typeof(CFRule12Record).GetField("template_type", BindingFlags.NonPublic | BindingFlags.Instance);
    private static readonly FieldInfo? Cf12TemplateParamsField =
        typeof(CFRule12Record).GetField("template_params", BindingFlags.NonPublic | BindingFlags.Instance);
    private static readonly FieldInfo? Cf12FilterField =
        typeof(CFRule12Record).GetField("filter_data", BindingFlags.NonPublic | BindingFlags.Instance);
    private static readonly FieldInfo? Cf12FormattingField =
        typeof(CFRule12Record).GetField("ext_formatting_data", BindingFlags.NonPublic | BindingFlags.Instance);

    // What a CFEx record adds to the CF record it names (by the header's ID and the rule's place).
    private sealed record CfExtension(
        int Template,
        int Priority,
        bool StopIfTrue,
        byte[] TemplateParams,
        IReadOnlyDictionary<int, CellColor> Colors);

    private static void LoadConditionalFormats(HSSFWorkbook sourceWorkbook, Workbook workbook)
    {
        for (var sheetIndex = 0; sheetIndex < sourceWorkbook.NumberOfSheets && sheetIndex < workbook.Sheets.Count; sheetIndex++)
        {
            if (sourceWorkbook.GetSheetAt(sheetIndex) is not HSSFSheet sourceSheet)
                continue;
            var sheet = workbook.GetSheetAt(sheetIndex);
            try
            {
                LoadConditionalFormats(sourceWorkbook, sourceSheet, sheet);
            }
            catch (Exception exception) when (exception is InvalidOperationException or ArgumentException
                                                  or IndexOutOfRangeException or InvalidCastException
                                                  or NotImplementedException or NullReferenceException)
            {
                // A sheet whose records cannot be read keeps none of its rules in the model; an
                // unedited sheet keeps its records in the file.
            }
        }
    }

    private static void LoadConditionalFormats(HSSFWorkbook book, HSSFSheet source, Sheet sheet)
    {
        if (SheetRecordsField?.GetValue(source.Sheet) is not System.Collections.IList records || CfHeadersField is null)
            return;

        var extensions = new Dictionary<(int Id, int Rule), CfExtension>();
        var blocks = new List<CFRecordsAggregate>();
        // A block holds at most three rules; Excel writes the rest for the same cells as CF12
        // records of their own, each after a CFEx record that names the block (fIsCF12).
        var extraRules = new List<(int? Id, CFRule12Record Rule)>();
        int? cf12Block = null;
        foreach (var record in records)
        {
            if (record is ConditionalFormattingTable table && CfHeadersField.GetValue(table) is System.Collections.IList headers)
                blocks.AddRange(headers.OfType<CFRecordsAggregate>());
            else if (record is UnknownRecord { Sid: CfExSid } unknown)
            {
                cf12Block = Cf12BlockId(unknown);
                if (ReadCfExtension(unknown) is { } extension)
                    extensions.TryAdd((extension.Id, extension.Rule), extension.Value);
                continue;
            }
            else if (record is CFRule12Record extra)
                extraRules.Add((cf12Block, extra));
            cf12Block = null;
        }

        var loaded = new List<(int? Priority, int Order, ConditionalFormat Format)>();
        foreach (var block in blocks)
        {
            var ranges = block.Header.CellRanges;
            if (ranges is null || ranges.Length == 0)
                continue;
            var appliesTo = ToGridRange(ranges[0], sheet.Id);
            IReadOnlyList<GridRange>? additional = ranges.Length > 1
                ? ranges.Skip(1).Select(range => ToGridRange(range, sheet.Id)).ToList()
                : null;
            var anchor = (Row: ranges[0].FirstRow, Col: ranges[0].FirstColumn);
            for (var index = 0; index < block.NumberOfRules; index++)
            {
                try
                {
                    var rule = block.GetRule(index);
                    var format = rule is CFRule12Record rule12
                        ? FromCf12(book, rule12, anchor)
                        : FromCf(book, rule, anchor, extensions.GetValueOrDefault((block.Header.ID, index)));
                    if (format is null)
                        continue;
                    format.AppliesTo = appliesTo;
                    format.AdditionalRanges = additional;
                    var priority = rule is CFRule12Record withPriority
                        ? withPriority.Priority
                        : extensions.GetValueOrDefault((block.Header.ID, index))?.Priority;
                    loaded.Add((priority is > 0 ? priority : null, loaded.Count, format));
                }
                catch (Exception exception) when (exception is InvalidOperationException or ArgumentException
                                                      or IndexOutOfRangeException or InvalidCastException
                                                      or NotImplementedException or NPOI.SS.Formula.FormulaParseException)
                {
                    // A rule NPOI cannot show is left out of the model; an unedited sheet keeps
                    // its record in the file.
                }
            }
        }

        foreach (var (id, rule) in extraRules)
        {
            // Excel always names the block; a rule that names none is left as the other unread ones.
            var ranges = blocks.FirstOrDefault(candidate => candidate.Header.ID == id)?.Header.CellRanges;
            if (ranges is null || ranges.Length == 0)
                continue;
            try
            {
                if (FromCf12(book, rule, (ranges[0].FirstRow, ranges[0].FirstColumn)) is not { } format)
                    continue;
                format.AppliesTo = ToGridRange(ranges[0], sheet.Id);
                format.AdditionalRanges = ranges.Length > 1
                    ? ranges.Skip(1).Select(range => ToGridRange(range, sheet.Id)).ToList()
                    : null;
                loaded.Add((rule.Priority is > 0 ? rule.Priority : null, loaded.Count, format));
            }
            catch (Exception exception) when (exception is InvalidOperationException or ArgumentException
                                                  or IndexOutOfRangeException or InvalidCastException
                                                  or NotImplementedException or NPOI.SS.Formula.FormulaParseException)
            {
                // As for a rule in a block: left out of the model, kept in the file of an unedited sheet.
            }
        }

        // Excel 2007 and later keep the order in the records; an Excel 97-2003 file has the
        // rules in the order they apply.
        var order = 1;
        foreach (var (_, _, format) in loaded.OrderBy(item => item.Priority ?? int.MaxValue).ThenBy(item => item.Order))
        {
            format.Priority = order++;
            sheet.ConditionalFormats.Add(format);
        }
    }

    private static ConditionalFormat? FromCf(HSSFWorkbook book, CFRuleBase rule, (int Row, int Col) anchor, CfExtension? extension)
    {
        var formula1 = CfFormulaText(book, rule.ParsedExpression1, anchor);
        var formula2 = CfFormulaText(book, rule.ParsedExpression2, anchor);
        var format = new ConditionalFormat
        {
            // A rule of Excel 97-2003 stops at the first condition that is true.
            StopIfTrue = extension?.StopIfTrue ?? true,
            FormatIfTrue = CfStyle(book, rule, extension?.Colors),
        };
        if (rule.ConditionType == 1)
        {
            format.RuleType = CfRuleType.CellValue;
            format.Operator = MapConditionalFormatOperator((ComparisonOperator)rule.ComparisonOperation);
            format.Value1 = formula1;
            format.Value2 = formula2;
            return format;
        }
        if (rule.ConditionType != 2)
            return null;

        format.RuleType = CfRuleType.Formula;
        format.FormulaText = formula1;
        if (extension is not null)
            ApplyTemplate(format, extension.Template, extension.TemplateParams, rule.ParsedExpression1);
        return format;
    }

    private static ConditionalFormat? FromCf12(HSSFWorkbook book, CFRule12Record rule, (int Row, int Col) anchor)
    {
        var options = Cf12OptionsField?.GetValue(rule) is byte value ? value : (byte)0;
        var format = new ConditionalFormat { StopIfTrue = (options & 0x02) != 0 };
        switch (rule.ConditionType)
        {
            case 3 when rule.ContainsColorGradientBlock():
                MapColorScale(book, rule.ColorGradientFormatting, format);
                return format;
            case 4 when rule.ContainsDataBarBlock():
                MapDataBar(book, rule.DataBarFormatting, format);
                return format;
            case 6 when rule.ContainsMultiStateBlock():
                MapIconSet(book, rule.MultiStateFormatting, format);
                return format;
            case 1 or 2 or 5:
                var colors = Cf12FormattingField?.GetValue(rule) is byte[] dxf ? ReadDxfColors(dxf, 0) : null;
                format.FormatIfTrue = CfStyle(book, rule, colors);
                var formula1 = CfFormulaText(book, rule.ParsedExpression1, anchor);
                if (rule.ConditionType == 1)
                {
                    format.RuleType = CfRuleType.CellValue;
                    format.Operator = MapConditionalFormatOperator((ComparisonOperator)rule.ComparisonOperation);
                    format.Value1 = formula1;
                    format.Value2 = CfFormulaText(book, rule.ParsedExpression2, anchor);
                    return format;
                }
                format.RuleType = CfRuleType.Formula;
                format.FormulaText = formula1;
                var template = Cf12TemplateField?.GetValue(rule) is int type ? type : 1;
                // A top/bottom rule keeps its flags and number in the CF12 record's filter block
                // (cbFilter, a reserved byte, then the flags and the number), not in its template
                // parameters, which Excel leaves zero.
                var parameters = rule.ConditionType == 5 && Cf12FilterField?.GetValue(rule) is byte[] { Length: >= 6 } filter
                    ? filter[3..]
                    : Cf12TemplateParamsField?.GetValue(rule) as byte[] ?? [];
                ApplyTemplate(format, template, parameters, rule.ParsedExpression1);
                return format;
            default:
                return null;
        }
    }

    // The kind of rule the formula was made for, as Excel's Conditional Formatting menu names it.
    private static void ApplyTemplate(ConditionalFormat format, int template, byte[] parameters, Ptg[]? formula)
    {
        var flags = parameters.Length > 0 ? parameters[0] : (byte)0;
        var number = parameters.Length >= 3 ? BinaryPrimitives.ReadUInt16LittleEndian(parameters.AsSpan(1)) : 0;
        var keepFormula = false;
        switch (template)
        {
            case 0x05:
                format.RuleType = CfRuleType.Top10;
                format.AboveAverage = (flags & 0x01) != 0;
                format.TopBottomPercent = (flags & 0x02) != 0;
                format.TopBottomRank = number > 0 ? number : 10;
                break;
            case 0x07:
                format.RuleType = CfRuleType.UniqueValues;
                break;
            case 0x1B:
                format.RuleType = CfRuleType.DuplicateValues;
                break;
            case 0x08:
                format.RuleType = (parameters.Length > 0 ? parameters[0] : 0) switch
                {
                    1 => CfRuleType.NotContainsText,
                    2 => CfRuleType.BeginsWith,
                    3 => CfRuleType.EndsWith,
                    _ => CfRuleType.ContainsText,
                };
                format.TextRuleText = formula?.OfType<StringPtg>().FirstOrDefault()?.Value;
                keepFormula = true;
                break;
            case 0x09:
                format.RuleType = CfRuleType.Blanks;
                keepFormula = true;
                break;
            case 0x0A:
                format.RuleType = CfRuleType.NoBlanks;
                keepFormula = true;
                break;
            case 0x0B:
                format.RuleType = CfRuleType.Errors;
                keepFormula = true;
                break;
            case 0x0C:
                format.RuleType = CfRuleType.NoErrors;
                keepFormula = true;
                break;
            case >= 0x0F and <= 0x18:
                format.RuleType = CfRuleType.DateOccurring;
                format.DateOccurringPeriod = template switch
                {
                    0x0F => "today",
                    0x10 => "tomorrow",
                    0x11 => "yesterday",
                    0x12 => "last7Days",
                    0x13 => "lastMonth",
                    0x14 => "nextMonth",
                    0x15 => "thisWeek",
                    0x16 => "nextWeek",
                    0x17 => "lastWeek",
                    _ => "thisMonth",
                };
                keepFormula = true;
                break;
            case 0x19 or 0x1A or 0x1D or 0x1E:
                format.RuleType = CfRuleType.AboveAverage;
                format.AboveAverage = template is 0x19 or 0x1D;
                format.EqualAverage = template is 0x1D or 0x1E;
                // The number of standard deviations follows the two bytes of the filter's flags.
                var deviations = parameters.Length >= 2 ? BinaryPrimitives.ReadUInt16LittleEndian(parameters) : 0;
                format.StdDevCount = deviations > 0 ? deviations : null;
                break;
            default:
                keepFormula = true;
                break;
        }
        if (!keepFormula)
            format.FormulaText = null;
    }

    private static void MapColorScale(HSSFWorkbook book, ColorGradientFormatting scale, ConditionalFormat format)
    {
        format.RuleType = CfRuleType.ColorScale;
        var thresholds = scale.Thresholds ?? [];
        var colors = scale.Colors ?? [];
        format.UseThreeColorScale = thresholds.Length >= 3 && colors.Length >= 3;
        if (thresholds.Length > 0)
            (format.MinThresholdType, format.MinThresholdValue) = ToThreshold(book, thresholds[0]);
        if (colors.Length > 0 && ToRgb(book, colors[0]) is { } min)
            format.MinColor = min;
        if (format.UseThreeColorScale)
        {
            (format.MidThresholdType, format.MidThresholdValue) = ToThreshold(book, thresholds[1]);
            if (ToRgb(book, colors[1]) is { } mid)
                format.MidColor = mid;
        }
        if (thresholds.Length > 1)
            (format.MaxThresholdType, format.MaxThresholdValue) = ToThreshold(book, thresholds[^1]);
        if (colors.Length > 1 && ToRgb(book, colors[^1]) is { } max)
            format.MaxColor = max;
    }

    private static void MapDataBar(HSSFWorkbook book, DataBarFormatting bar, ConditionalFormat format)
    {
        format.RuleType = CfRuleType.DataBar;
        format.DataBarShowValue = !bar.IsIconOnly;
        format.DataBarMinLength = bar.PercentMin;
        format.DataBarMaxLength = bar.PercentMax;
        if (bar.ThresholdMin is { } min)
            (format.DataBarMinThresholdType, format.DataBarMinThresholdValue) = ToThreshold(book, min);
        if (bar.ThresholdMax is { } max)
            (format.DataBarMaxThresholdType, format.DataBarMaxThresholdValue) = ToThreshold(book, max);
        if (bar.Color is { } color && ToRgb(book, color) is { } rgb)
            format.DataBarColor = rgb;
    }

    private static void MapIconSet(HSSFWorkbook book, IconMultiStateFormatting icons, ConditionalFormat format)
    {
        format.RuleType = CfRuleType.IconSet;
        // An .xlsx leaves the default set unnamed, and so does the model.
        var name = icons.IconSet?.name;
        format.IconSetStyle = name is null or "3TrafficLights1" ? null : name;
        format.IconSetShowValue = !icons.IsIconOnly;
        format.IconSetReverse = icons.IsReversed;
        foreach (var threshold in icons.Thresholds ?? [])
        {
            var (type, value) = ToThreshold(book, threshold);
            bool? greaterThanOrEqual = threshold is IconMultiStateThreshold { } state && state.GetEquals() == 0 ? false : null;
            format.IconSetThresholds.Add(new CfThresholdModel(type, value, greaterThanOrEqual));
        }
    }

    private static (CfThresholdType Type, string? Value) ToThreshold(HSSFWorkbook book, Threshold threshold) =>
        threshold.Type switch
        {
            2 => (CfThresholdType.Min, null),
            3 => (CfThresholdType.Max, null),
            4 => (CfThresholdType.Percent, Number(threshold.Value)),
            5 => (CfThresholdType.Percentile, Number(threshold.Value)),
            7 => (CfThresholdType.Formula, threshold.ParsedExpression is { Length: > 0 } ptgs
                ? NormalizeFormula(NPOI.HSSF.Model.HSSFFormulaParser.ToFormulaString(book, ptgs))
                : Number(threshold.Value)),
            _ => (CfThresholdType.Number, Number(threshold.Value)),
        };

    private static string? Number(double? value) =>
        value?.ToString("R", CultureInfo.InvariantCulture);

    private static RgbColor? ToRgb(HSSFWorkbook book, ExtendedColor color)
    {
        if (color.Type == 2 && color.RGBA is { Length: >= 3 } rgba)
            return new RgbColor(rgba[0], rgba[1], rgba[2]);
        if (color.Type == 1)
        {
            var indexed = GetIndexedColor(book, (short)color.ColorIndex);
            return new RgbColor(indexed.R, indexed.G, indexed.B);
        }
        return null;
    }

    // Relative references are offsets from the cell being formatted: shown from the range's top-left.
    private static string? CfFormulaText(HSSFWorkbook book, Ptg[]? ptgs, (int Row, int Col) anchor)
    {
        if (ptgs is null || ptgs.Length == 0)
            return null;
        var text = NormalizeFormula(NPOI.HSSF.Model.HSSFFormulaParser.ToFormulaString(book, RelocateOffsets(ptgs, anchor.Row, anchor.Col)));
        return string.IsNullOrEmpty(text) ? null : text;
    }

    // Works on copies, so the file's records are untouched.
    private static Ptg[] RelocateOffsets(Ptg[] ptgs, int rows, int cols)
    {
        var moved = new Ptg[ptgs.Length];
        for (var index = 0; index < ptgs.Length; index++)
        {
            var ptg = ptgs[index];
            moved[index] = ptg is RefNPtg or AreaNPtg ? RelocateRelativeParts(ptg, rows, cols) : ptg;
        }
        return moved;
    }

    // Moves the relative parts of a reference by the given rows and columns, wrapping as the
    // format does; the absolute parts stay. Works on a copy.
    private static Ptg RelocateRelativeParts(Ptg ptg, int rows, int cols)
    {
        ptg = (Ptg)ptg.Clone();
        if (ptg is RefPtgBase reference)
        {
            if (reference.IsRowRelative)
                reference.Row = WrapBiff8(reference.Row + rows, MaxRowsBiff8);
            if (reference.IsColRelative)
                reference.Column = WrapBiff8(reference.Column + cols, MaxColumnsBiff8);
        }
        else if (ptg is AreaPtgBase area)
        {
            if (area.IsFirstRowRelative)
                area.FirstRow = WrapBiff8(area.FirstRow + rows, MaxRowsBiff8);
            if (area.IsLastRowRelative)
                area.LastRow = WrapBiff8(area.LastRow + rows, MaxRowsBiff8);
            if (area.IsFirstColRelative)
                area.FirstColumn = WrapBiff8(area.FirstColumn + cols, MaxColumnsBiff8);
            if (area.IsLastColRelative)
                area.LastColumn = WrapBiff8(area.LastColumn + cols, MaxColumnsBiff8);
        }
        return ptg;
    }

    private static int WrapBiff8(int value, int size) => ((value % size) + size) % size;

    private static ModelCellStyle? CfStyle(HSSFWorkbook book, CFRuleBase rule, IReadOnlyDictionary<int, CellColor>? colors)
    {
        var hasStyle = false;
        var style = new ModelCellStyle();
        CellColor? Color(int type, short index) =>
            colors is not null && colors.TryGetValue(type, out var full) ? full : GetIndexedColor(book, index);

        if (rule.ContainsFontFormattingBlock && rule.FontFormatting is RecordFontFormatting font)
        {
            hasStyle = true;
            // Only what the rule changes counts: an unchanged underline reads as "single".
            // The Dxf mirrors tell an explicit "off" from "not set", as for an .xlsx rule.
            if (font.IsFontWeightModified)
                style.DxfBold = style.Bold = font.IsBold;
            if (font.IsFontStyleModified)
                style.DxfItalic = style.Italic = font.IsItalic;
            if (font.IsUnderlineTypeModified)
            {
                style.DxfUnderline = style.Underline = font.UnderlineType != FontUnderlineType.None;
                style.DoubleUnderline = font.UnderlineType is FontUnderlineType.Double or FontUnderlineType.DoubleAccounting;
            }
            if (font.IsFontCancellationModified)
                style.DxfStrikethrough = style.Strikethrough = font.IsStruckout;
            if (font.FontHeight > 0)
                style.FontSize = font.FontHeight / 20.0;
            if (colors is not null && colors.TryGetValue(0x0D, out var text))
                style.DxfFontColor = style.FontColor = text;
            else if (font.FontColorIndex is not (0 or 0x7FFF or -1))
                style.DxfFontColor = style.FontColor = GetIndexedColor(book, font.FontColorIndex);
        }

        if (rule.ContainsPatternFormattingBlock && rule.PatternFormatting is { } pattern)
        {
            hasStyle = true;
            style.FillPatternStyle = MapFillPattern(pattern.FillPattern);
            // Index 64 is the automatic color. As an OOXML dxf, the background color is the fill
            // (Excel writes a rule's solid fill as a background color with no pattern), and the
            // foreground color is the pattern's, or the fill for a solid pattern. Checked in Excel.
            if (pattern.FillBackgroundColor != 64 && rule.IsPatternBackgroundColorModified)
                style.FillColor = Color(0x05, pattern.FillBackgroundColor);
            if (pattern.FillForegroundColor != 64 && rule.IsPatternColorModified)
            {
                if (style.FillPatternStyle is CellFillPatternStyle.None or CellFillPatternStyle.Solid)
                    style.FillColor = Color(0x04, pattern.FillForegroundColor);
                else
                    style.FillPatternColor = Color(0x04, pattern.FillForegroundColor);
            }
        }

        if (rule.ContainsBorderFormattingBlock && rule.BorderFormatting is { } border)
        {
            hasStyle = true;
            if (rule.IsTopBorderModified)
                style.BorderTop = new CellBorder(MapBorderStyle(border.BorderTop), Color(0x07, border.TopBorderColor) ?? CellColor.Black);
            if (rule.IsBottomBorderModified)
                style.BorderBottom = new CellBorder(MapBorderStyle(border.BorderBottom), Color(0x08, border.BottomBorderColor) ?? CellColor.Black);
            if (rule.IsLeftBorderModified)
                style.BorderLeft = new CellBorder(MapBorderStyle(border.BorderLeft), Color(0x09, border.LeftBorderColor) ?? CellColor.Black);
            if (rule.IsRightBorderModified)
                style.BorderRight = new CellBorder(MapBorderStyle(border.BorderRight), Color(0x0A, border.RightBorderColor) ?? CellColor.Black);
        }

        return hasStyle ? style : null;
    }

    // CFEx: FrtRefHeaderU (12 bytes), fIsCF12 (4), nID (2), then for a CF rule: icf (2), cp (1),
    // icfTemplate (1), ipriority (2), flags (1: fActive, fStopIfTrue), fHasDXF (1), DXFN12 when
    // fHasDXF, cbTemplateParm (1) and the template's parameters.
    // The block a CFEx record with fIsCF12 set names, for the CF12 record after it.
    private static int? Cf12BlockId(UnknownRecord record)
    {
        var span = record.Serialize().AsSpan(4);
        return span.Length >= 18 && BinaryPrimitives.ReadUInt32LittleEndian(span[12..]) != 0
            ? BinaryPrimitives.ReadUInt16LittleEndian(span[16..])
            : null;
    }

    private static (int Id, int Rule, CfExtension Value)? ReadCfExtension(UnknownRecord record)
    {
        var data = record.Serialize();
        var span = data.AsSpan(4);
        if (span.Length < 26 || BinaryPrimitives.ReadUInt32LittleEndian(span[12..]) != 0)
            return null;
        var id = BinaryPrimitives.ReadUInt16LittleEndian(span[16..]);
        var rule = BinaryPrimitives.ReadUInt16LittleEndian(span[18..]);
        var template = span[21];
        var priority = BinaryPrimitives.ReadUInt16LittleEndian(span[22..]);
        var stopIfTrue = (span[24] & 0x02) != 0;
        var offset = 26;
        IReadOnlyDictionary<int, CellColor> colors = new Dictionary<int, CellColor>();
        if (span[25] != 0)
        {
            if (span.Length < offset + 4)
                return null;
            var size = (int)BinaryPrimitives.ReadUInt32LittleEndian(span[offset..]);
            colors = ReadDxfColors(span.Slice(offset, Math.Min(span.Length - offset, 4 + size)).ToArray(), 4);
            offset += 4 + size;
        }
        var parameters = offset < span.Length
            ? span.Slice(offset + 1, Math.Min(span[offset], span.Length - offset - 1)).ToArray()
            : [];
        return (id, rule, new CfExtension(template, priority, stopIfTrue, parameters, colors));
    }

    // The full colors of a DXFN: the extension (XFExtNoFRT) after its blocks holds a color for
    // each part: 0x04 the pattern's, 0x05 the fill, 0x07-0x0A the borders, 0x0D the text.
    private static Dictionary<int, CellColor> ReadDxfColors(byte[] dxf, int start)
    {
        var colors = new Dictionary<int, CellColor>();
        var span = dxf.AsSpan();
        if (span.Length < start + 6)
            return colors;
        var flags = BinaryPrimitives.ReadUInt32LittleEndian(span[start..]);
        var options = BinaryPrimitives.ReadUInt16LittleEndian(span[(start + 4)..]);
        var offset = start + 6;
        if ((flags & (1u << 25)) != 0)
        {
            // A format the user wrote has its size first; a built-in one is two bytes.
            if ((options & 0x01) != 0)
            {
                if (span.Length < offset + 2)
                    return colors;
                offset += BinaryPrimitives.ReadUInt16LittleEndian(span[offset..]);
            }
            else
            {
                offset += 2;
            }
        }
        if ((flags & (1u << 26)) != 0)
            offset += 118;
        if ((flags & (1u << 27)) != 0)
            offset += 8;
        if ((flags & (1u << 28)) != 0)
            offset += 8;
        if ((flags & (1u << 29)) != 0)
            offset += 4;
        if ((flags & (1u << 30)) != 0)
            offset += 2;
        if (span.Length < offset + 8 || BinaryPrimitives.ReadUInt16LittleEndian(span[(offset + 2)..]) != 0xFFFF)
            return colors;
        var count = BinaryPrimitives.ReadUInt16LittleEndian(span[(offset + 6)..]);
        offset += 8;
        for (var index = 0; index < count && span.Length >= offset + 4; index++)
        {
            var type = BinaryPrimitives.ReadUInt16LittleEndian(span[offset..]);
            var size = BinaryPrimitives.ReadUInt16LittleEndian(span[(offset + 2)..]);
            if (size < 4 || span.Length < offset + size)
                break;
            // FullColorExt: xclrType (2: RGB), nTintShade, xclrValue as R, G, B, A.
            if (type is 0x04 or 0x05 or >= 0x07 and <= 0x0A or 0x0D && size >= 12 &&
                BinaryPrimitives.ReadUInt16LittleEndian(span[(offset + 4)..]) == 2)
            {
                colors[type] = new CellColor(span[offset + 8], span[offset + 9], span[offset + 10]);
            }
            offset += size;
        }
        return colors;
    }
}
