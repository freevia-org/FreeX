using System.Globalization;
using System.Xml.Linq;
using static FreeX.Core.IO.Xlsb.XlsbXml;

namespace FreeX.Core.IO.Xlsb;

/// <summary>
/// Writes a worksheet's &lt;conditionalFormatting&gt; blocks as BIFF12 records ([MS-XLSB] 2.4.34
/// BrtBeginConditionalFormatting, 2.4.23 BrtBeginCFRule, and the color scale / data bar / icon set
/// collections with their BrtCFVO and BrtColor records). Rule formulas are stored relative to the
/// top-left cell of the block's first range, as SpreadsheetML stores them.
/// <para>
/// Excel 2010 additions kept in the worksheet's extension list (data bar fill and axis options,
/// newer icon sets, custom icons) have no place in these records; the base rule is written and a
/// warning names what was left out.
/// </para>
/// </summary>
internal static class XlsbConditionalFormatWriter
{
    // CFType ([MS-XLSB] 2.5.18)
    internal const int TypeCellIs = 1;
    internal const int TypeExpression = 2;
    internal const int TypeGradient = 3;
    internal const int TypeDataBar = 4;
    internal const int TypeFilter = 5;
    internal const int TypeMultistate = 6;

    // CFTemp ([MS-XLSB] 2.5.17)
    internal const int TemplateCellIs = 0;
    internal const int TemplateFormula = 1;
    internal const int TemplateGradient = 2;
    internal const int TemplateDataBar = 3;
    internal const int TemplateMultistate = 4;
    internal const int TemplateFilter = 5;
    internal const int TemplateUniqueValues = 7;
    internal const int TemplateContainsText = 8;
    internal const int TemplateContainsBlanks = 9;
    internal const int TemplateContainsNoBlanks = 10;
    internal const int TemplateContainsErrors = 11;
    internal const int TemplateContainsNoErrors = 12;
    internal const int TemplateAboveAverage = 25;
    internal const int TemplateBelowAverage = 26;
    internal const int TemplateDuplicateValues = 27;
    internal const int TemplateEqualAboveAverage = 29;
    internal const int TemplateEqualBelowAverage = 30;

    internal const int FlagStopIfTrue = 0x02;
    internal const int FlagAbove = 0x04;
    internal const int FlagBottom = 0x08;
    internal const int FlagPercent = 0x10;

    /// <summary>CFOper values 1..8, in order.</summary>
    internal static readonly string[] CellOperators =
        ["between", "notBetween", "equal", "notEqual", "greaterThan", "lessThan", "greaterThanOrEqual", "lessThanOrEqual"];

    /// <summary>CFTextOper values 0..3: the rule type and its operator attribute.</summary>
    internal static readonly (string Type, string Operator)[] TextOperators =
        [("containsText", "containsText"), ("notContainsText", "notContains"), ("beginsWith", "beginsWith"), ("endsWith", "endsWith")];

    /// <summary>Time periods with their CFTemp (template) and CFDateOper (parameter) values.</summary>
    internal static readonly (string Period, int Template, int Operator)[] TimePeriods =
    [
        ("today", 15, 0), ("tomorrow", 16, 6), ("yesterday", 17, 1), ("last7Days", 18, 2), ("lastMonth", 19, 5),
        ("nextMonth", 20, 8), ("thisWeek", 21, 3), ("nextWeek", 22, 7), ("lastWeek", 23, 4), ("thisMonth", 24, 9),
    ];

    /// <summary>KPISets values 0..16, the icon sets Excel 2007 records can name.</summary>
    internal static readonly string[] IconSets =
    [
        "3Arrows", "3ArrowsGray", "3Flags", "3TrafficLights1", "3TrafficLights2", "3Signs", "3Symbols", "3Symbols2",
        "4Arrows", "4ArrowsGray", "4RedToBlack", "4Rating", "4TrafficLights",
        "5Arrows", "5ArrowsGray", "5Rating", "5Quarters",
    ];

    /// <summary>CFVOtype values: min 2, max 3, num 1, percent 4, percentile 5, formula 7.</summary>
    internal static int CfvoType(string? type) => type switch
    {
        "num" => 1,
        "min" or "autoMin" => 2,
        "max" or "autoMax" => 3,
        "percent" => 4,
        "percentile" => 5,
        "formula" => 7,
        _ => 2,
    };

    internal static string CfvoTypeName(int type) => type switch
    {
        1 => "num",
        3 => "max",
        4 => "percent",
        5 => "percentile",
        7 => "formula",
        _ => "min",
    };

    /// <summary>
    /// Writes every conditional formatting block of a worksheet. Priorities must be unique within a
    /// sheet in .xlsb, so duplicates are renumbered in their original order.
    /// </summary>
    public static void WriteAll(
        XlsbRecordWriter writer,
        IReadOnlyList<XElement> blocks,
        XlsbFormulaWorkbook formulas,
        int sheetIndex,
        string sheetName,
        XlsbWarnings warnings)
    {
        var priorities = AssignPriorities(blocks);
        var b = new XlsbRecordBuilder();
        foreach (var block in blocks)
        {
            var ranges = XlsbCellRange.ParseList(block.Attr("sqref"));
            if (ranges.Count == 0)
                continue;
            var baseRow = ranges[0].FirstRow;
            var baseColumn = ranges[0].FirstColumn;

            var rules = new List<List<(int Type, byte[] Payload)>>();
            foreach (var rule in block.Elements(M("cfRule")))
            {
                try
                {
                    var records = BuildRule(rule, priorities[rule], formulas, sheetIndex, baseRow, baseColumn, warnings);
                    if (records is not null)
                        rules.Add(records);
                }
                catch (XlsbFormulaException ex)
                {
                    warnings.Add($"[xlsb]: A conditional formatting rule on {sheetName} could not be stored in .xlsb and was left out ({ex.Message}).");
                }
            }
            if (rules.Count == 0)
                continue;

            writer.Write(XlsbRecordType.BeginConditionalFormatting, b.Clear()
                .I32(rules.Count)
                .I32(block.BoolAttr("pivot") ? 1 : 0)
                .RangeList(ranges));
            foreach (var records in rules)
            {
                foreach (var (type, payload) in records)
                    writer.Write(type, payload);
            }
            writer.Write(XlsbRecordType.EndConditionalFormatting);
        }
    }

    private static Dictionary<XElement, int> AssignPriorities(IReadOnlyList<XElement> blocks)
    {
        var rules = blocks.SelectMany(b => b.Elements(M("cfRule"))).ToList();
        var result = new Dictionary<XElement, int>();
        var used = new HashSet<int>();
        var ordered = rules
            .Select((rule, index) => (rule, index, priority: rule.IntAttr("priority", int.MaxValue)))
            .OrderBy(r => r.priority)
            .ThenBy(r => r.index)
            .ToList();
        var unique = ordered.All(r => r.priority is > 0 and < int.MaxValue && used.Add(r.priority));
        for (var i = 0; i < ordered.Count; i++)
            result[ordered[i].rule] = unique ? ordered[i].priority : i + 1;
        return result;
    }

    private static List<(int Type, byte[] Payload)>? BuildRule(
        XElement rule,
        int priority,
        XlsbFormulaWorkbook formulas,
        int sheetIndex,
        int baseRow,
        int baseColumn,
        XlsbWarnings warnings)
    {
        var kind = rule.Attr("type") ?? string.Empty;
        var formulaTexts = rule.Elements(M("formula")).Select(f => f.Value).ToList();
        int type, template, parameter = 0, flags = 0;
        var formulaCount = 0; // how many of the rule's <formula> elements the record carries
        string? text = null;
        var dxfId = rule.Attribute("dxfId") is null ? -1 : rule.IntAttr("dxfId");

        switch (kind)
        {
            case "cellIs":
            {
                type = TypeCellIs;
                template = TemplateCellIs;
                parameter = Array.IndexOf(CellOperators, rule.Attr("operator") ?? "equal") + 1;
                if (parameter <= 0)
                    throw new XlsbFormulaException($"unknown operator \"{rule.Attr("operator")}\"");
                formulaCount = parameter <= 2 ? 2 : 1;
                break;
            }
            case "expression":
                (type, template, formulaCount) = (TypeExpression, TemplateFormula, 1);
                break;
            case "uniqueValues":
                (type, template) = (TypeExpression, TemplateUniqueValues);
                break;
            case "duplicateValues":
                (type, template) = (TypeExpression, TemplateDuplicateValues);
                break;
            case "containsText" or "notContainsText" or "beginsWith" or "endsWith":
                type = TypeExpression;
                template = TemplateContainsText;
                parameter = Array.FindIndex(TextOperators, t => t.Type == kind);
                text = rule.Attr("text") ?? string.Empty;
                if (text.Length is 0 or > 255)
                    throw new XlsbFormulaException("the text to look for must be 1 to 255 characters long");
                formulaCount = 1;
                if (formulaTexts.Count == 0)
                    formulaTexts.Add(TextRuleFormula(kind, text, baseRow, baseColumn));
                break;
            case "containsBlanks":
                (type, template, formulaCount) = (TypeExpression, TemplateContainsBlanks, 1);
                break;
            case "notContainsBlanks":
                (type, template, formulaCount) = (TypeExpression, TemplateContainsNoBlanks, 1);
                break;
            case "containsErrors":
                (type, template, formulaCount) = (TypeExpression, TemplateContainsErrors, 1);
                break;
            case "notContainsErrors":
                (type, template, formulaCount) = (TypeExpression, TemplateContainsNoErrors, 1);
                break;
            case "timePeriod":
            {
                var period = Array.FindIndex(TimePeriods, p => p.Period == rule.Attr("timePeriod"));
                if (period < 0)
                    throw new XlsbFormulaException($"unknown time period \"{rule.Attr("timePeriod")}\"");
                (type, template, parameter, formulaCount) = (TypeExpression, TimePeriods[period].Template, TimePeriods[period].Operator, 1);
                break;
            }
            case "aboveAverage":
            {
                var above = rule.BoolAttr("aboveAverage", true);
                var equal = rule.BoolAttr("equalAverage");
                type = TypeExpression;
                template = (above, equal) switch
                {
                    (true, false) => TemplateAboveAverage,
                    (false, false) => TemplateBelowAverage,
                    (true, true) => TemplateEqualAboveAverage,
                    (false, true) => TemplateEqualBelowAverage,
                };
                parameter = equal ? 0 : Math.Clamp(rule.IntAttr("stdDev"), 0, 3);
                if (above)
                    flags |= FlagAbove;
                break;
            }
            case "top10":
            {
                type = TypeFilter;
                template = TemplateFilter;
                var percent = rule.BoolAttr("percent");
                parameter = percent ? Math.Clamp(rule.IntAttr("rank", 10), 0, 100) : Math.Clamp(rule.IntAttr("rank", 10), 1, 1000);
                if (rule.BoolAttr("bottom"))
                    flags |= FlagBottom;
                if (percent)
                    flags |= FlagPercent;
                break;
            }
            case "colorScale":
                (type, template, dxfId) = (TypeGradient, TemplateGradient, -1);
                break;
            case "dataBar":
                (type, template, dxfId) = (TypeDataBar, TemplateDataBar, -1);
                break;
            case "iconSet":
                (type, template, dxfId) = (TypeMultistate, TemplateMultistate, -1);
                break;
            default:
                warnings.Add($"[xlsb]: A \"{kind}\" conditional formatting rule cannot be stored in .xlsb and was left out.");
                return null;
        }

        if (rule.BoolAttr("stopIfTrue") && type is not (TypeGradient or TypeDataBar or TypeMultistate))
            flags |= FlagStopIfTrue;

        if (formulaTexts.Count < formulaCount)
            throw new XlsbFormulaException($"the \"{kind}\" rule has no formula");
        var compiled = new List<byte[]>();
        for (var i = 0; i < formulaCount; i++)
            compiled.Add(CompileFormula(formulaTexts[i], formulas, sheetIndex, baseRow, baseColumn, out _));

        var b = new XlsbRecordBuilder()
            .I32(type)
            .I32(template)
            .I32(dxfId)
            .I32(priority)
            .I32(parameter)
            .I32(0)
            .I32(0)
            .U16(flags);
        for (var i = 0; i < 3; i++)
            b.I32(i < compiled.Count ? compiled[i].Length - 8 : 0);
        b.NullableWideString(text);
        foreach (var formula in compiled)
            b.Bytes(formula);

        var records = new List<(int Type, byte[] Payload)> { (XlsbRecordType.BeginCFRule, b.ToArray()) };
        switch (type)
        {
            case TypeGradient:
                AddColorScale(records, rule.Element(M("colorScale")), formulas, sheetIndex, baseRow, baseColumn);
                break;
            case TypeDataBar:
                AddDataBar(records, rule.Element(M("dataBar")), formulas, sheetIndex, baseRow, baseColumn);
                break;
            case TypeMultistate:
                AddIconSet(records, rule.Element(M("iconSet")), formulas, sheetIndex, baseRow, baseColumn);
                break;
        }
        records.Add((XlsbRecordType.EndCFRule, []));
        return records;
    }

    private static void AddColorScale(List<(int, byte[])> records, XElement? scale, XlsbFormulaWorkbook formulas, int sheetIndex, int baseRow, int baseColumn)
    {
        var cfvos = scale?.Elements(M("cfvo")).ToList() ?? [];
        var colors = scale?.Elements(M("color")).ToList() ?? [];
        if (cfvos.Count is < 2 or > 3 || colors.Count != cfvos.Count)
            throw new XlsbFormulaException("a color scale needs two or three values, each with a color");
        records.Add((XlsbRecordType.BeginColorScale, []));
        foreach (var cfvo in cfvos)
            records.Add((XlsbRecordType.CFVO, BuildCfvo(cfvo, iconSet: false, formulas, sheetIndex, baseRow, baseColumn)));
        foreach (var color in colors)
            records.Add((XlsbRecordType.Color, BuildColor(color)));
        records.Add((XlsbRecordType.EndColorScale, []));
    }

    private static void AddDataBar(List<(int, byte[])> records, XElement? bar, XlsbFormulaWorkbook formulas, int sheetIndex, int baseRow, int baseColumn)
    {
        var cfvos = bar?.Elements(M("cfvo")).ToList() ?? [];
        if (bar is null || cfvos.Count != 2)
            throw new XlsbFormulaException("a data bar needs a shortest and a longest bar value");
        var minLength = Math.Clamp(bar.IntAttr("minLength", 10), 0, 100);
        var maxLength = Math.Clamp(bar.IntAttr("maxLength", 90), minLength, 100);
        records.Add((XlsbRecordType.BeginDatabar, new XlsbRecordBuilder()
            .U8(minLength)
            .U8(maxLength)
            .U8(bar.BoolAttr("showValue", true) ? 1 : 0)
            .ToArray()));
        foreach (var cfvo in cfvos)
            records.Add((XlsbRecordType.CFVO, BuildCfvo(cfvo, iconSet: false, formulas, sheetIndex, baseRow, baseColumn)));
        records.Add((XlsbRecordType.Color, BuildColor(bar.Element(M("color")))));
        records.Add((XlsbRecordType.EndDatabar, []));
    }

    private static void AddIconSet(List<(int, byte[])> records, XElement? set, XlsbFormulaWorkbook formulas, int sheetIndex, int baseRow, int baseColumn)
    {
        if (set is null)
            throw new XlsbFormulaException("the icon set rule has no icon set");
        var name = set.Attr("iconSet") ?? "3TrafficLights1";
        var index = Array.IndexOf(IconSets, name);
        if (index < 0)
            throw new XlsbFormulaException($"the icon set \"{name}\" is newer than the .xlsb conditional formatting records");
        var cfvos = set.Elements(M("cfvo")).ToList();
        if (cfvos.Count != name[0] - '0')
            throw new XlsbFormulaException($"the icon set \"{name}\" needs {name[0]} values");
        var flags = (set.BoolAttr("showValue", true) ? 0 : 0x02) | (set.BoolAttr("reverse") ? 0x04 : 0);
        records.Add((XlsbRecordType.BeginIconSet, new XlsbRecordBuilder().I32(index).U16(flags).ToArray()));
        foreach (var cfvo in cfvos)
            records.Add((XlsbRecordType.CFVO, BuildCfvo(cfvo, iconSet: true, formulas, sheetIndex, baseRow, baseColumn)));
        records.Add((XlsbRecordType.EndIconSet, []));
    }

    private static byte[] BuildCfvo(XElement cfvo, bool iconSet, XlsbFormulaWorkbook formulas, int sheetIndex, int baseRow, int baseColumn)
    {
        var type = CfvoType(cfvo.Attr("type"));
        var value = cfvo.Attr("val");
        var number = 0.0;
        var formula = EmptyFormula;
        if (type is 1 or 4 or 5 or 7 && !string.IsNullOrWhiteSpace(value))
        {
            var text = value.StartsWith('=') ? value[1..] : value;
            if (type != 7 && double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed))
                number = parsed;
            else
                formula = CompileFormula(text, formulas, sheetIndex, baseRow, baseColumn, out _);
        }
        return new XlsbRecordBuilder()
            .I32(type)
            .F64(number)
            .I32(iconSet ? 1 : 0)
            .I32(iconSet && cfvo.BoolAttr("gte", true) ? 1 : 0)
            .I32(formula.Length - 8)
            .Bytes(formula)
            .ToArray();
    }

    private static byte[] BuildColor(XElement? color)
    {
        var b = new XlsbRecordBuilder();
        WriteColor(b, color);
        return b.ToArray();
    }

    private static readonly byte[] EmptyFormula = new byte[8];

    /// <summary>A CFParsedFormula / CFVOParsedFormula: cce, rgce, cb, rgcb.</summary>
    private static byte[] CompileFormula(string text, XlsbFormulaWorkbook formulas, int sheetIndex, int baseRow, int baseColumn, out int tokenLength)
    {
        var compiled = XlsbFormulaCompiler.Compile(text.StartsWith('=') ? text[1..] : text, formulas, XlsbFormulaKind.ConditionalFormat, sheetIndex, baseRow, baseColumn);
        tokenLength = compiled.Tokens.Length;
        return new XlsbRecordBuilder()
            .I32(compiled.Tokens.Length)
            .Bytes(compiled.Tokens)
            .I32(compiled.ExtraData.Length)
            .Bytes(compiled.ExtraData)
            .ToArray();
    }

    /// <summary>The formula Excel stores with a text rule, for a rule that arrived without one.</summary>
    internal static string TextRuleFormula(string kind, string text, int row, int column)
    {
        var cell = XlsbCellRange.CellName(row, column);
        var literal = "\"" + text.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"";
        return kind switch
        {
            "notContainsText" => $"ISERROR(SEARCH({literal},{cell}))",
            "beginsWith" => $"LEFT({cell},LEN({literal}))={literal}",
            "endsWith" => $"RIGHT({cell},LEN({literal}))={literal}",
            _ => $"NOT(ISERROR(SEARCH({literal},{cell})))",
        };
    }
}
