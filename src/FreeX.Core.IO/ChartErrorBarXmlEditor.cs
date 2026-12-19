using System.Xml.Linq;
using FreeX.Core.Model;

namespace FreeX.Core.IO;

/// <summary>Updates modeled error-bar fields while retaining other imported XML.</summary>
public static class ChartErrorBarXmlEditor
{
    private static readonly XNamespace C = "http://schemas.openxmlformats.org/drawingml/2006/chart";
    private static readonly XNamespace A = "http://schemas.openxmlformats.org/drawingml/2006/main";
    private static readonly string[] Order =
        ["errDir", "errBarType", "errValType", "noEndCap", "plus", "minus", "val", "spPr", "extLst"];

    public static string Update(string xml, ChartSeriesErrorBars updated)
    {
        var original = ChartErrorBarXmlReader.Read(xml, updated.SeriesIndex)
            ?? throw new ArgumentException("Invalid error-bar XML.", nameof(xml));
        var element = XElement.Parse(xml);
        var chart = new ChartModel();
        updated.ApplyTo(chart);
        var generated = XlsxChartXmlWriter.ToErrorBarsElement(chart, C, A);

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

        if (original.AxisDirection != updated.AxisDirection) Replace("errDir");
        if (original.Direction != updated.Direction) Replace("errBarType");
        if (original.Kind != updated.Kind)
        {
            Replace("errValType");
            Replace("val");
        }
        else if (original.Value != updated.Value) Replace("val");
        if (original.EndCaps != updated.EndCaps) Replace("noEndCap");
        if (original.Kind != updated.Kind || original.PlusRangeFormula != updated.PlusRangeFormula ||
            original.PlusRangeCacheXml != updated.PlusRangeCacheXml) Replace("plus");
        if (original.Kind != updated.Kind || original.MinusRangeFormula != updated.MinusRangeFormula ||
            original.MinusRangeCacheXml != updated.MinusRangeCacheXml) Replace("minus");
        if (original.Color != updated.Color || original.ThemeColor != updated.ThemeColor ||
            original.Thickness != updated.Thickness || original.DashStyle != updated.DashStyle)
            Replace("spPr");

        return element.ToString(SaveOptions.DisableFormatting);
    }
}
