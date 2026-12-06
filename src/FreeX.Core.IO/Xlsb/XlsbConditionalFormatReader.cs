using System.Xml.Linq;
using static FreeX.Core.IO.Xlsb.XlsbConditionalFormatWriter;
using static FreeX.Core.IO.Xlsb.XlsbXml;

namespace FreeX.Core.IO.Xlsb;

/// <summary>
/// Reads a BIFF12 conditional formatting collection (BrtBeginConditionalFormatting ...
/// BrtEndConditionalFormatting) back into a SpreadsheetML &lt;conditionalFormatting&gt; element.
/// The inverse of <see cref="XlsbConditionalFormatWriter"/>.
/// </summary>
internal static class XlsbConditionalFormatReader
{
    /// <summary>
    /// Reads the collection that starts at <paramref name="index"/> and returns the element (null when
    /// no rule could be read) with <paramref name="index"/> moved to its end record.
    /// </summary>
    public static XElement? Read(
        IReadOnlyList<XlsbRecord> records,
        ref int index,
        IXlsbFormulaWorkbook formulas,
        string sheetName,
        XlsbWarnings warnings)
    {
        var header = new XlsbPayloadReader(records[index].Data);
        header.Skip(4); // rule count
        var pivot = header.I32() != 0;
        var ranges = header.RangeList();
        var block = new XElement(M("conditionalFormatting"),
            new XAttribute("sqref", string.Join(' ', ranges.Select(r => r.ToString()))));
        if (pivot)
            block.SetAttributeValue("pivot", "1");
        var baseRow = ranges.Count > 0 ? ranges[0].FirstRow : 0;
        var baseColumn = ranges.Count > 0 ? ranges[0].FirstColumn : 0;

        XElement? rule = null;
        XElement? visual = null;
        var visualColors = new List<XElement>();
        var failed = false;
        for (index++; index < records.Count; index++)
        {
            var record = records[index];
            var r = new XlsbPayloadReader(record.Data);
            try
            {
                switch (record.Type)
                {
                    case XlsbRecordType.EndConditionalFormatting:
                        return block.HasElements ? block : null;
                    case XlsbRecordType.BeginCFRule:
                        rule = ReadRule(r, formulas, baseRow, baseColumn);
                        failed = rule is null;
                        visual = null;
                        visualColors.Clear();
                        break;
                    case XlsbRecordType.BeginColorScale:
                        visual = new XElement(M("colorScale"));
                        break;
                    case XlsbRecordType.BeginDatabar:
                        visual = new XElement(M("dataBar"));
                        var minLength = r.U8();
                        var maxLength = r.U8();
                        if (minLength != 10) visual.SetAttributeValue("minLength", minLength);
                        if (maxLength != 90) visual.SetAttributeValue("maxLength", maxLength);
                        if (r.Remaining > 0 && r.U8() == 0) visual.SetAttributeValue("showValue", "0");
                        break;
                    case XlsbRecordType.BeginIconSet:
                    {
                        var set = r.I32();
                        var flags = r.Remaining >= 2 ? r.U16() : 0;
                        visual = new XElement(M("iconSet"));
                        if (set >= 0 && set < IconSets.Length && IconSets[set] != "3TrafficLights1")
                            visual.SetAttributeValue("iconSet", IconSets[set]);
                        if ((flags & 0x02) != 0) visual.SetAttributeValue("showValue", "0");
                        if ((flags & 0x04) != 0) visual.SetAttributeValue("reverse", "1");
                        break;
                    }
                    case XlsbRecordType.CFVO:
                        visual?.Add(ReadCfvo(r, visual.Name.LocalName == "iconSet", formulas, baseRow, baseColumn));
                        break;
                    case XlsbRecordType.Color:
                        if (visual is not null)
                            visualColors.Add(ReadColor(r, "color") ?? new XElement(M("color"), new XAttribute("auto", "1")));
                        break;
                    case XlsbRecordType.EndColorScale or XlsbRecordType.EndDatabar or XlsbRecordType.EndIconSet:
                        if (visual is not null)
                        {
                            // SpreadsheetML lists the colors after the values.
                            foreach (var color in visualColors)
                                visual.Add(color);
                            rule?.Add(visual);
                        }
                        visual = null;
                        visualColors.Clear();
                        break;
                    case XlsbRecordType.EndCFRule:
                        if (rule is not null && !failed)
                            block.Add(rule);
                        rule = null;
                        break;
                }
            }
            catch (Exception ex) when (ex is XlsbFormulaException or InvalidDataException or ArgumentException
                                           or IndexOutOfRangeException or XlsbFormulaDecompiler.SharedFormulaReference)
            {
                failed = true;
                warnings.Add($"[xlsb]: A conditional formatting rule on {sheetName} could not be read from the .xlsb file and was left out ({ex.Message}).");
            }
        }
        return block.HasElements ? block : null;
    }

    private static XElement? ReadRule(XlsbPayloadReader r, IXlsbFormulaWorkbook formulas, int baseRow, int baseColumn)
    {
        var type = r.I32();
        var template = r.I32();
        var dxfId = r.I32();
        var priority = r.I32();
        var parameter = r.I32();
        r.Skip(8);
        var flags = r.U16();
        var sizes = new[] { r.I32(), r.I32(), r.I32() };
        var text = r.NullableWideString();
        var formulaTexts = new List<string>();
        for (var i = 0; i < 3; i++)
        {
            if (sizes[i] == 0 || r.Remaining < 8)
                continue;
            var formula = XlsbFormulaDecompiler.Decompile(r, formulas, XlsbFormulaKind.ConditionalFormat, baseRow, baseColumn);
            if (i < 2)
                formulaTexts.Add(formula);
        }

        var rule = new XElement(M("cfRule"));
        void Set(string name, object value) => rule.SetAttributeValue(name, value);

        string kind;
        switch (type)
        {
            case TypeCellIs:
                kind = "cellIs";
                break;
            case TypeExpression:
                kind = template switch
                {
                    TemplateFormula => "expression",
                    TemplateUniqueValues => "uniqueValues",
                    TemplateDuplicateValues => "duplicateValues",
                    TemplateContainsText => parameter >= 0 && parameter < TextOperators.Length ? TextOperators[parameter].Type : "containsText",
                    TemplateContainsBlanks => "containsBlanks",
                    TemplateContainsNoBlanks => "notContainsBlanks",
                    TemplateContainsErrors => "containsErrors",
                    TemplateContainsNoErrors => "notContainsErrors",
                    TemplateAboveAverage or TemplateBelowAverage or TemplateEqualAboveAverage or TemplateEqualBelowAverage => "aboveAverage",
                    >= 15 and <= 24 => "timePeriod",
                    _ => "expression",
                };
                break;
            case TypeGradient:
                kind = "colorScale";
                break;
            case TypeDataBar:
                kind = "dataBar";
                break;
            case TypeFilter:
                kind = "top10";
                break;
            case TypeMultistate:
                kind = "iconSet";
                break;
            default:
                return null;
        }

        Set("type", kind);
        if (dxfId >= 0 && type is not (TypeGradient or TypeDataBar or TypeMultistate))
            Set("dxfId", dxfId);
        Set("priority", priority);
        if ((flags & FlagStopIfTrue) != 0)
            Set("stopIfTrue", "1");

        switch (kind)
        {
            case "cellIs":
                Set("operator", parameter >= 1 && parameter <= CellOperators.Length ? CellOperators[parameter - 1] : "equal");
                break;
            case "containsText" or "notContainsText" or "beginsWith" or "endsWith":
                Set("operator", TextOperators[Math.Clamp(parameter, 0, TextOperators.Length - 1)].Operator);
                Set("text", text ?? string.Empty);
                break;
            case "timePeriod":
                Set("timePeriod", TimePeriods.FirstOrDefault(p => p.Template == template).Period ?? "today");
                break;
            case "aboveAverage":
                if (template is TemplateBelowAverage or TemplateEqualBelowAverage)
                    Set("aboveAverage", "0");
                if (template is TemplateEqualAboveAverage or TemplateEqualBelowAverage)
                    Set("equalAverage", "1");
                else if (parameter > 0)
                    Set("stdDev", parameter);
                break;
            case "top10":
                if ((flags & FlagPercent) != 0)
                    Set("percent", "1");
                if ((flags & FlagBottom) != 0)
                    Set("bottom", "1");
                Set("rank", parameter);
                break;
        }

        foreach (var formula in formulaTexts)
            rule.Add(new XElement(M("formula"), formula));
        return rule;
    }

    private static XElement ReadCfvo(XlsbPayloadReader r, bool iconSet, IXlsbFormulaWorkbook formulas, int baseRow, int baseColumn)
    {
        var type = r.I32();
        var number = r.F64();
        r.Skip(4); // fSaveGTE
        var gte = r.I32() != 0;
        var size = r.I32();
        var cfvo = new XElement(M("cfvo"), new XAttribute("type", CfvoTypeName(type)));
        string? value = null;
        if (type is 1 or 4 or 5 or 7)
        {
            if (size > 0 && r.Remaining >= 8)
                value = XlsbFormulaDecompiler.Decompile(r, formulas, XlsbFormulaKind.ConditionalFormat, baseRow, baseColumn);
            else if (type != 7)
                value = Num(number);
        }
        if (value is not null)
            cfvo.SetAttributeValue("val", value);
        if (iconSet && !gte)
            cfvo.SetAttributeValue("gte", "0");
        return cfvo;
    }
}
