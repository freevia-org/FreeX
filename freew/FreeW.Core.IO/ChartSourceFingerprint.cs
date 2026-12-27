using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Xml.Linq;
using FreeW.Core.Model;

namespace FreeW.Core.IO;

internal static class ChartSourceFingerprint
{
    private static readonly JsonSerializerOptions Options = new()
    {
        NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals
    };

    public static string Compute(Chart chart) =>
        Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(chart, Options)));

    public static string ComputeWithoutSize(Chart chart)
    {
        var copy = chart.Clone();
        copy.Source = null;
        copy.WidthPt = copy.HeightPt = 0;
        return Compute(copy);
    }

    public static string ComputeWithoutSeriesValues(Chart chart)
    {
        var copy = chart.Clone();
        copy.Source = null;
        copy.WidthPt = copy.HeightPt = 0;
        foreach (var series in copy.Series)
            series.Values.Clear();
        return Compute(copy);
    }

    public static string ComputeWithoutSizeAndTitle(Chart chart)
    {
        var copy = chart.Clone();
        copy.Source = null;
        copy.WidthPt = copy.HeightPt = 0;
        copy.Title = null;
        copy.CategoryAxisTitle = null;
        copy.ValueAxisTitle = null;
        copy.ShowLegend = false;
        return Compute(copy);
    }

    public static string ComputeWithoutData(Chart chart)
    {
        var copy = chart.Clone();
        copy.Source = null;
        copy.WidthPt = copy.HeightPt = 0;
        copy.Categories.Clear();
        foreach (var level in copy.CategoryParentLevels)
            level.Clear();
        foreach (var series in copy.Series)
        {
            series.Name = null;
            series.Values.Clear();
            if (copy.Kind == ChartKind.Bubble)
                series.BubbleSizes.Clear();
        }
        return Compute(copy);
    }

    public static string ComputeWithoutDataAndTitle(Chart chart)
    {
        var copy = chart.Clone();
        copy.Title = null;
        copy.CategoryAxisTitle = null;
        copy.ValueAxisTitle = null;
        copy.ShowLegend = false;
        return ComputeWithoutData(copy);
    }

    public static PreservedDrawing? OriginalDrawing(Chart? chart)
    {
        if (chart?.Source is not { } source)
            return null;
        if (source.Fingerprint == Compute(chart))
            return source.Drawing;
        if (source.SizeIndependentFingerprint != ComputeWithoutSize(chart)
            && source.DataIndependentFingerprint != ComputeWithoutData(chart)
            && source.TitleIndependentFingerprint != ComputeWithoutSizeAndTitle(chart)
            && source.DataAndTitleIndependentFingerprint != ComputeWithoutDataAndTitle(chart)
            || !double.IsFinite(chart.WidthPt)
            || !double.IsFinite(chart.HeightPt)
            || chart.WidthPt <= 0 || chart.HeightPt <= 0
            || chart.WidthPt > long.MaxValue / 12700.0 || chart.HeightPt > long.MaxValue / 12700.0)
            return null;

        // The size belongs to the drawing, not the chart part or its embedded workbook.
        var drawing = XElement.Parse(source.Drawing.Xml, LoadOptions.PreserveWhitespace);
        XNamespace wp = "http://schemas.openxmlformats.org/drawingml/2006/wordprocessingDrawing";
        var extents = drawing.Elements().Where(e => e.Name == wp + "inline" || e.Name == wp + "anchor")
            .Select(e => e.Element(wp + "extent")).ToArray();
        if (extents.Length != 1 || extents[0] is not { } extent
            || extent.Attribute("cx") is null || extent.Attribute("cy") is null)
            return null;
        extent.SetAttributeValue("cx", (long)Math.Round(chart.WidthPt * 12700));
        extent.SetAttributeValue("cy", (long)Math.Round(chart.HeightPt * 12700));
        return source.Drawing with { Xml = drawing.ToString(SaveOptions.DisableFormatting) };
    }

    public static bool CanPreserve(Chart chart, IReadOnlyList<PreservedPart> parts, IReadOnlyList<PreservedPart> originalParts) =>
        OriginalDrawing(chart) is { } drawing && drawing.References.All(reference =>
            parts.Any(part => part.PartName == reference.PreservedPartName && part.RelationshipType is not null))
        && (chart.Source!.SizeIndependentFingerprint == ComputeWithoutSize(chart)
            || ChartSeriesValuePreservation.WasUpdated(chart, parts, originalParts));
}
