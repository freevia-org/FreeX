using System.Xml.Linq;
using FreeX.Core.Model;

namespace FreeX.Core.IO;

internal static partial class XlsxPivotTableWriter
{
    private static string ToPivotFieldGroupingText(PivotFieldGrouping grouping) =>
        grouping switch
        {
            PivotFieldGrouping.Year => "years",
            PivotFieldGrouping.Quarter => "quarters",
            PivotFieldGrouping.Month => "months",
            PivotFieldGrouping.Day => "days",
            PivotFieldGrouping.Hour => "hours",
            PivotFieldGrouping.Minute => "minutes",
            PivotFieldGrouping.Second => "seconds",
            PivotFieldGrouping.Discrete => "discrete",
            PivotFieldGrouping.NumberRange => "numberRange",
            _ => "none"
        };

    // Expresses the FreeX report layout as the OOXML CT_pivotTableDefinition layout attributes. There is
    // no single 'reportLayout' attribute in the schema; Excel derives the layout from these flags.
    // Internal (not private): also called from XlsxFileAdapter.SavePostProcessing.cs's
    // RewritePivotTableLayoutState to regenerate these attributes on the hasSourcePackage (preserved-part)
    // save path, where this class's own Save() never runs (R75-io-pivottable-layout-4-1).
    internal static XAttribute[] PivotReportLayoutAttributes(PivotReportLayout layout) =>
        layout switch
        {
            PivotReportLayout.Compact =>
            [
                new XAttribute("compact", "1"),
                new XAttribute("compactData", "1"),
                new XAttribute("outline", "1"),
                new XAttribute("outlineData", "0"),
                new XAttribute("gridDropZones", "0"),
            ],
            PivotReportLayout.Outline =>
            [
                new XAttribute("compact", "0"),
                new XAttribute("compactData", "0"),
                new XAttribute("outline", "1"),
                new XAttribute("outlineData", "1"),
                new XAttribute("gridDropZones", "0"),
            ],
            // Tabular
            _ =>
            [
                new XAttribute("compact", "0"),
                new XAttribute("compactData", "0"),
                new XAttribute("outline", "0"),
                new XAttribute("outlineData", "0"),
                new XAttribute("gridDropZones", "1"),
            ],
        };

    // CT_DataField's real OOXML attribute is showDataAs, whose ST_ShowDataAs tokens (ECMA-376 18.18.72)
    // are percentOfTotal/percentOfRow/percentOfCol/runTotal/difference/percentDiff/rankAscending/
    // rankDescending/percentOfParent* -- NOT the earlier FreeX-invented percentOf*Total/runningTotalIn/
    // differenceFrom/rankSmallest/rankLargest tokens, which real Excel silently ignores (R36-io-pivot-cache-2-1).
    // Internal (not private): also called from XlsxFileAdapter.SavePostProcessing.cs's
    // RewritePivotTableDataFieldSummaries (R75-io-pivottable-layout-4-1).
    internal static string ToPivotShowValuesAsText(PivotShowValuesAs showValuesAs) =>
        showValuesAs switch
        {
            PivotShowValuesAs.PercentOfGrandTotal => "percentOfTotal",
            PivotShowValuesAs.PercentOfRowTotal => "percentOfRow",
            PivotShowValuesAs.PercentOfColumnTotal => "percentOfCol",
            PivotShowValuesAs.RunningTotalIn => "runTotal",
            PivotShowValuesAs.DifferenceFrom => "difference",
            PivotShowValuesAs.PercentDifferenceFrom => "percentDiff",
            PivotShowValuesAs.PercentOf => "percent",
            PivotShowValuesAs.RankSmallest => "rankAscending",
            PivotShowValuesAs.RankLargest => "rankDescending",
            PivotShowValuesAs.Index => "index",
            PivotShowValuesAs.PercentOfParentRowTotal => "percentOfParentRow",
            PivotShowValuesAs.PercentOfParentColumnTotal => "percentOfParentCol",
            PivotShowValuesAs.PercentOfParentTotal => "percentOfParent",
            PivotShowValuesAs.PercentOfRunningTotalIn => "percentOfRunningTotal",
            _ => "normal"
        };

    // Excel 2010+ "Show Values As" modes that have no ST_ShowDataAs token. Excel stores them in the data
    // field's x14 extension (<x14:dataField pivotShowAs="..."/>, MS-XLSX 2.6.25 / 2.7.6) and then MUST NOT
    // write showDataAs on the base dataField, so the tokens below never go into showDataAs.
    internal const string X14DataFieldExtensionUri = "{E15A36E0-9728-4e99-A89B-3F7291B0FE68}";

    internal static readonly XNamespace X14Namespace = "http://schemas.microsoft.com/office/spreadsheetml/2009/9/main";

    /// <summary>The x14 ST_PivotShowAs token for <paramref name="showValuesAs"/>, or null for base-schema modes.</summary>
    internal static string? ToX14PivotShowAsText(PivotShowValuesAs showValuesAs) =>
        showValuesAs switch
        {
            PivotShowValuesAs.PercentOfParentTotal => "percentOfParent",
            PivotShowValuesAs.PercentOfParentRowTotal => "percentOfParentRow",
            PivotShowValuesAs.PercentOfParentColumnTotal => "percentOfParentCol",
            PivotShowValuesAs.PercentOfRunningTotalIn => "percentOfRunningTotal",
            PivotShowValuesAs.RankSmallest => "rankAscending",
            PivotShowValuesAs.RankLargest => "rankDescending",
            _ => null
        };

    /// <summary>
    /// The base-schema showDataAs token for <paramref name="showValuesAs"/>, or null when the attribute
    /// must be omitted (no calculation, or an x14-only mode carried by <see cref="ToX14DataFieldExtension"/>).
    /// </summary>
    internal static string? ToPivotShowDataAsAttributeText(PivotShowValuesAs showValuesAs) =>
        showValuesAs == PivotShowValuesAs.None || ToX14PivotShowAsText(showValuesAs) is not null
            ? null
            : ToPivotShowValuesAsText(showValuesAs);

    /// <summary>The dataField extLst carrying an x14-only Show Values As mode, or null when none is needed.</summary>
    internal static XElement? ToX14DataFieldExtension(PivotShowValuesAs showValuesAs, XNamespace workbookNs) =>
        ToX14PivotShowAsText(showValuesAs) is { } pivotShowAs
            ? new XElement(
                workbookNs + "extLst",
                new XElement(
                    workbookNs + "ext",
                    new XAttribute("uri", X14DataFieldExtensionUri),
                    new XAttribute(XNamespace.Xmlns + "x14", X14Namespace),
                    new XElement(X14Namespace + "dataField", new XAttribute("pivotShowAs", pivotShowAs))))
            : null;

    private static string ToPivotValueFilterKindText(PivotValueFilterKind kind) =>
        kind switch
        {
            PivotValueFilterKind.Bottom => "bottom",
            PivotValueFilterKind.GreaterThan => "greaterThan",
            PivotValueFilterKind.GreaterThanOrEqual => "greaterThanOrEqual",
            PivotValueFilterKind.LessThan => "lessThan",
            PivotValueFilterKind.LessThanOrEqual => "lessThanOrEqual",
            PivotValueFilterKind.Equals => "equals",
            PivotValueFilterKind.DoesNotEqual => "doesNotEqual",
            PivotValueFilterKind.Between => "between",
            PivotValueFilterKind.NotBetween => "notBetween",
            PivotValueFilterKind.AboveAverage => "aboveAverage",
            PivotValueFilterKind.BelowAverage => "belowAverage",
            _ => "top"
        };

    private static string ToPivotLabelFilterKindText(PivotLabelFilterKind kind) =>
        kind switch
        {
            PivotLabelFilterKind.DoesNotEqual => "doesNotEqual",
            PivotLabelFilterKind.BeginsWith => "beginsWith",
            PivotLabelFilterKind.EndsWith => "endsWith",
            PivotLabelFilterKind.Contains => "contains",
            PivotLabelFilterKind.DoesNotContain => "doesNotContain",
            PivotLabelFilterKind.GreaterThan => "greaterThan",
            PivotLabelFilterKind.GreaterThanOrEqual => "greaterThanOrEqual",
            PivotLabelFilterKind.LessThan => "lessThan",
            PivotLabelFilterKind.LessThanOrEqual => "lessThanOrEqual",
            PivotLabelFilterKind.Between => "between",
            _ => "equals"
        };

    // ST_FilterOperator tokens for the filler <customFilter operator="..."/> inside a native pivot
    // filter's required <autoFilter> (see ToPivotFilterAutoFilterFillerXml).
    private static string ToPivotComparisonAutoFilterOperator(PivotValueFilterKind kind) =>
        kind switch
        {
            PivotValueFilterKind.GreaterThan => "greaterThan",
            PivotValueFilterKind.GreaterThanOrEqual => "greaterThanOrEqual",
            PivotValueFilterKind.LessThan => "lessThan",
            PivotValueFilterKind.LessThanOrEqual => "lessThanOrEqual",
            PivotValueFilterKind.DoesNotEqual => "notEqual",
            PivotValueFilterKind.Between or PivotValueFilterKind.NotBetween => "greaterThanOrEqual",
            _ => "equal"
        };
}
