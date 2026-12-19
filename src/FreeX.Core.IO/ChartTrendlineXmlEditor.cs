using System.Xml.Linq;
using FreeX.Core.Model;

namespace FreeX.Core.IO;

/// <summary>Updates dialog-editable fields while retaining other imported trendline XML.</summary>
public static class ChartTrendlineXmlEditor
{
    private static readonly XNamespace C = "http://schemas.openxmlformats.org/drawingml/2006/chart";
    private static readonly XNamespace A = "http://schemas.openxmlformats.org/drawingml/2006/main";
    private static readonly string[] Order =
        ["name", "spPr", "trendlineType", "order", "period", "forward", "backward", "intercept", "dispRSqr", "dispEq", "trendlineLbl", "extLst"];

    public static string Update(string xml, ChartSeriesTrendline updated)
    {
        var original = ChartTrendlineXmlReader.Read(xml, updated.SeriesIndex)
            ?? throw new ArgumentException("Invalid trendline XML.", nameof(xml));
        var element = XElement.Parse(xml);
        var chart = new ChartModel { Type = ChartType.Line, ShowLinearTrendline = true };
        updated.ApplyTo(chart);
        var generated = XlsxChartXmlWriter.ToTrendlineXml(chart, updated.SeriesIndex, C, A)!;

        void Replace(string name)
        {
            var current = element.Element(C + name);
            var replacement = generated.Element(C + name);
            if (current is not null)
                current.ReplaceWith(replacement is null ? null : new XElement(replacement));
            else if (replacement is not null)
            {
                var rank = Array.IndexOf(Order, name);
                var next = element.Elements().FirstOrDefault(e => e.Name.Namespace == C &&
                    Array.IndexOf(Order, e.Name.LocalName) > rank);
                if (next is null) element.Add(new XElement(replacement));
                else next.AddBeforeSelf(new XElement(replacement));
            }
        }

        if (original.Name != updated.Name) Replace("name");
        if (original.Forward != updated.Forward) Replace("forward");
        if (original.Backward != updated.Backward) Replace("backward");
        if (original.Intercept != updated.Intercept) Replace("intercept");
        if (original.Type != updated.Type) Replace("trendlineType");
        if (original.Type != updated.Type || original.Order != updated.Order) Replace("order");
        if (original.Type != updated.Type || original.Period != updated.Period) Replace("period");
        if (original.ShowEquation != updated.ShowEquation) Replace("dispEq");
        if (original.ShowRSquared != updated.ShowRSquared) Replace("dispRSqr");
        if (original.LabelNumberFormatCode != updated.LabelNumberFormatCode ||
            original.LabelNumberFormatSourceLinked != updated.LabelNumberFormatSourceLinked)
        {
            var label = element.Element(C + "trendlineLbl");
            var newLabel = generated.Element(C + "trendlineLbl");
            if (label is null)
                Replace("trendlineLbl");
            else
            {
                var existing = label.Element(C + "numFmt");
                var replacement = newLabel?.Element(C + "numFmt");
                if (existing is not null)
                    existing.ReplaceWith(replacement is null ? null : new XElement(replacement));
                else if (replacement is not null)
                {
                    var next = label.Elements().FirstOrDefault(e => e.Name.Namespace == C &&
                        e.Name.LocalName is "spPr" or "txPr" or "extLst");
                    if (next is null) label.Add(new XElement(replacement));
                    else next.AddBeforeSelf(new XElement(replacement));
                }
            }
        }

        if (original.Color != updated.Color || original.ThemeColor != updated.ThemeColor ||
            original.Thickness != updated.Thickness || original.DashStyle != updated.DashStyle)
        {
            var shape = element.Element(C + "spPr");
            if (shape is null)
            {
                Replace("spPr");
            }
            else
            {
                var line = shape.Element(A + "ln");
                if (line is null)
                {
                    line = new XElement(A + "ln");
                    shape.Add(line);
                }
                var newLine = generated.Element(C + "spPr")?.Element(A + "ln");
                if (original.Thickness != updated.Thickness)
                    line.SetAttributeValue("w", newLine?.Attribute("w")?.Value);
                if (original.Color != updated.Color || original.ThemeColor != updated.ThemeColor)
                {
                    foreach (var oldFill in line.Elements().Where(e => e.Name.Namespace == A &&
                        e.Name.LocalName is "solidFill" or "noFill" or "gradFill" or "pattFill").ToList())
                        oldFill.Remove();
                    if (newLine?.Element(A + "solidFill") is { } fill) line.AddFirst(new XElement(fill));
                }
                if (original.DashStyle != updated.DashStyle)
                {
                    line.Elements(A + "prstDash").Remove();
                    line.Elements(A + "custDash").Remove();
                    if (newLine?.Element(A + "prstDash") is { } dash) line.Add(new XElement(dash));
                }
            }
        }
        return element.ToString(SaveOptions.DisableFormatting);
    }
}
