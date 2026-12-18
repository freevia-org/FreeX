using FreeX.Core.Model;

namespace FreeX.App.Presentation.Sparklines;

public readonly record struct SparklineAxisScale(
    double? Minimum,
    double? Maximum,
    double? MaximumAbsolute);

/// <summary>
/// Immutable group-scale lookup built once for a sparkline render pass.
/// </summary>
public sealed class SparklineAxisScalePlan
{
    private readonly IReadOnlyDictionary<(int Group, Guid Singleton), double> _groupMinimums;
    private readonly IReadOnlyDictionary<(int Group, Guid Singleton), double> _groupMaximums;
    private readonly IReadOnlyDictionary<(int Group, Guid Singleton), double> _groupMaximumAbsolutes;

    internal SparklineAxisScalePlan(
        IReadOnlyDictionary<(int Group, Guid Singleton), double> groupMinimums,
        IReadOnlyDictionary<(int Group, Guid Singleton), double> groupMaximums,
        IReadOnlyDictionary<(int Group, Guid Singleton), double> groupMaximumAbsolutes)
    {
        _groupMinimums = groupMinimums;
        _groupMaximums = groupMaximums;
        _groupMaximumAbsolutes = groupMaximumAbsolutes;
    }

    public SparklineAxisScale Resolve(SparklineModel sparkline)
    {
        ArgumentNullException.ThrowIfNull(sparkline);
        var key = GroupKey(sparkline);

        var minimum = sparkline.MinAxisType switch
        {
            SparklineAxisScaling.Custom => sparkline.ManualMin,
            SparklineAxisScaling.Group =>
                _groupMinimums.TryGetValue(key, out var value) && value != double.MaxValue
                    ? value
                    : null,
            _ => null,
        };

        var maximum = sparkline.MaxAxisType switch
        {
            SparklineAxisScaling.Custom => sparkline.ManualMax,
            SparklineAxisScaling.Group =>
                _groupMaximums.TryGetValue(key, out var value) && value != double.MinValue
                    ? value
                    : null,
            _ => null,
        };

        double? customMaximumAbsolute = null;
        if (sparkline.MaxAxisType == SparklineAxisScaling.Custom && sparkline.ManualMax.HasValue)
            customMaximumAbsolute = Math.Abs(sparkline.ManualMax.Value);
        if (sparkline.MinAxisType == SparklineAxisScaling.Custom && sparkline.ManualMin.HasValue)
        {
            var absoluteMinimum = Math.Abs(sparkline.ManualMin.Value);
            customMaximumAbsolute = customMaximumAbsolute.HasValue
                ? Math.Max(customMaximumAbsolute.Value, absoluteMinimum)
                : absoluteMinimum;
        }

        double? groupMaximumAbsolute = null;
        if (sparkline.MinAxisType == SparklineAxisScaling.Group ||
            sparkline.MaxAxisType == SparklineAxisScaling.Group)
        {
            groupMaximumAbsolute = _groupMaximumAbsolutes.TryGetValue(key, out var value)
                ? value
                : null;
        }

        var maximumAbsolute = customMaximumAbsolute.HasValue && groupMaximumAbsolute.HasValue
            ? Math.Max(customMaximumAbsolute.Value, groupMaximumAbsolute.Value)
            : customMaximumAbsolute ?? groupMaximumAbsolute;

        return new SparklineAxisScale(minimum, maximum, maximumAbsolute);
    }

    internal static (int Group, Guid Singleton) GroupKey(SparklineModel item) =>
        (item.GroupId, item.GroupId == 0 ? item.Id : Guid.Empty);
}

/// <summary>
/// Computes renderer-neutral individual, group, and custom sparkline axis bounds.
/// </summary>
public static class SparklineAxisScalePlanner
{
    public static SparklineAxisScalePlan Build(
        IEnumerable<SparklineModel> sparklines,
        IReadOnlyDictionary<Guid, IReadOnlyList<double>> sparklineValues)
    {
        ArgumentNullException.ThrowIfNull(sparklines);
        ArgumentNullException.ThrowIfNull(sparklineValues);

        var groupMinimums = new Dictionary<(int Group, Guid Singleton), double>();
        var groupMaximums = new Dictionary<(int Group, Guid Singleton), double>();
        var groupMaximumAbsolutes = new Dictionary<(int Group, Guid Singleton), double>();

        foreach (var sparkline in sparklines)
        {
            if ((sparkline.MinAxisType != SparklineAxisScaling.Group &&
                 sparkline.MaxAxisType != SparklineAxisScaling.Group) ||
                !sparklineValues.TryGetValue(sparkline.Id, out var values) ||
                values.Count == 0)
            {
                continue;
            }

            var key = SparklineAxisScalePlan.GroupKey(sparkline);
            if (!groupMinimums.ContainsKey(key))
            {
                groupMinimums[key] = double.MaxValue;
                groupMaximums[key] = double.MinValue;
                groupMaximumAbsolutes[key] = 0;
            }

            foreach (var value in values)
            {
                if (!double.IsFinite(value))
                    continue;

                if (value < groupMinimums[key])
                    groupMinimums[key] = value;
                if (value > groupMaximums[key])
                    groupMaximums[key] = value;

                var absolute = Math.Abs(value);
                if (absolute > groupMaximumAbsolutes[key])
                    groupMaximumAbsolutes[key] = absolute;
            }
        }

        return new SparklineAxisScalePlan(groupMinimums, groupMaximums, groupMaximumAbsolutes);
    }
}
