using FreeX.Core.Model;

namespace FreeX.Core.Commands;

/// <summary>Updates a supported 3-D chart's view settings as one undoable chart edit.</summary>
public sealed class SetChart3DViewCommand : IWorkbookCommand
{
    private readonly SheetId _sheetId;
    private readonly Guid _chartId;
    private readonly Chart3DViewModel _view;
    private Chart3DViewModel? _previous;
    private bool _applied;

    public string Label => "3-D Chart View";

    public SetChart3DViewCommand(SheetId sheetId, Guid chartId, Chart3DViewModel view)
    {
        _sheetId = sheetId;
        _chartId = chartId;
        _view = Clone(view);
    }

    public CommandOutcome Apply(ICommandContext ctx)
    {
        var sheet = ctx.GetSheet(_sheetId);
        if (!ChartCommandGuards.TryFindChart(sheet, _chartId, out var chart))
            return ChartCommandGuards.ChartNotFound();
        if (ChartCommandGuards.RejectIfEditObjectsBlocked(sheet, chart) is { } protectedOutcome)
            return protectedOutcome;
        if (!Supports(chart.Type))
            return new CommandOutcome(false, "3-D view settings are only available for 3-D chart types.");

        var normalized = Normalize(_view, chart.Type);
        if (Equals(chart.ThreeDView, normalized))
            return new CommandOutcome(true, IsNoOp: true);

        _previous = chart.ThreeDView is null ? null : Clone(chart.ThreeDView);
        chart.ThreeDView = normalized;
        _applied = true;
        return new CommandOutcome(true, AffectedCells: [chart.DataRange.Start]);
    }

    public void Revert(ICommandContext ctx)
    {
        if (!_applied || !ChartCommandGuards.TryFindChart(ctx.GetSheet(_sheetId), _chartId, out var chart))
            return;

        chart.ThreeDView = _previous is null ? null : Clone(_previous);
        _previous = null;
        _applied = false;
    }

    public static bool Supports(ChartType type) => type is
        ChartType.ThreeDColumn or ChartType.ThreeDBar or ChartType.ThreeDSurface or ChartType.ThreeDSurfaceWireframe;

    private static Chart3DViewModel Normalize(Chart3DViewModel view, ChartType type) => new()
    {
        RotationX = Math.Clamp(view.RotationX ?? 15, -90, 90),
        HeightPercent = Math.Clamp(view.HeightPercent ?? 100, 5, 500),
        RotationY = Math.Clamp(view.RotationY ?? 20, 0, 360),
        DepthPercent = Math.Clamp(view.DepthPercent ?? 100, 20, 2000),
        RightAngleAxes = view.RightAngleAxes ?? (type is ChartType.ThreeDColumn or ChartType.ThreeDBar),
        Perspective = Math.Clamp(view.Perspective ?? 0, 0, 240),
    };

    private static Chart3DViewModel Clone(Chart3DViewModel view) => new()
    {
        RotationX = view.RotationX,
        HeightPercent = view.HeightPercent,
        RotationY = view.RotationY,
        DepthPercent = view.DepthPercent,
        RightAngleAxes = view.RightAngleAxes,
        Perspective = view.Perspective,
    };

    private static bool Equals(Chart3DViewModel? left, Chart3DViewModel right) =>
        left is not null &&
        left.RotationX == right.RotationX &&
        left.HeightPercent == right.HeightPercent &&
        left.RotationY == right.RotationY &&
        left.DepthPercent == right.DepthPercent &&
        left.RightAngleAxes == right.RightAngleAxes &&
        left.Perspective == right.Perspective;
}
