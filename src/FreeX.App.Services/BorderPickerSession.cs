using FreeX.Core.Model;

namespace FreeX.App.Services;

/// <summary>
/// Renderer-neutral border picker state shared by the WPF and Avalonia shells.
/// Renderers own pointer capture and focus; this session owns picker defaults and
/// the begin/cancel/consume lifecycle for interactive border drawing.
/// </summary>
public sealed class BorderPickerSession
{
    public BorderStyle Style { get; private set; } = BorderStyle.Thin;

    public CellColor Color { get; private set; } = CellColor.Black;

    public BorderDrawMode DrawMode { get; private set; } = BorderDrawMode.None;

    public bool IsDrawModeActive => DrawMode != BorderDrawMode.None;

    /// <summary>
    /// Sets the line style. Like Excel, picking a line style or color turns on Draw Border when no
    /// draw mode is active (and keeps Draw Border Grid / Erase if one is).
    /// </summary>
    public void SetStyle(BorderStyle style)
    {
        Style = style;
        ActivateDrawAfterPickerChange();
    }

    public void SetColor(CellColor color)
    {
        Color = color;
        ActivateDrawAfterPickerChange();
    }

    private void ActivateDrawAfterPickerChange()
    {
        if (DrawMode == BorderDrawMode.None)
            DrawMode = BorderDrawMode.Draw;
    }

    /// <summary>
    /// Clicking the same draw command again turns the mode off, as in Excel. Returns whether a draw
    /// mode is active afterwards.
    /// </summary>
    public bool ToggleDrawMode(BorderDrawMode mode)
    {
        if (mode == BorderDrawMode.None)
            throw new ArgumentException("Border draw mode must be active.", nameof(mode));

        DrawMode = DrawMode == mode ? BorderDrawMode.None : mode;
        return IsDrawModeActive;
    }

    public void BeginDrawMode(BorderDrawMode mode)
    {
        if (mode == BorderDrawMode.None)
            throw new ArgumentException("Border draw mode must be active.", nameof(mode));

        DrawMode = mode;
    }

    public void CancelDrawMode() => DrawMode = BorderDrawMode.None;

    /// <summary>
    /// The plan for one stroke. The mode stays on afterwards (Excel keeps the pencil/eraser until
    /// Esc, the command is clicked again, or cell editing starts).
    /// </summary>
    public bool TryGetDrawPlan(out BorderDrawExecutionPlan plan)
    {
        if (!IsDrawModeActive)
        {
            plan = default;
            return false;
        }

        plan = new BorderDrawExecutionPlan(DrawMode, Style, Color);
        return true;
    }
}

public readonly record struct BorderDrawExecutionPlan(
    BorderDrawMode Mode,
    BorderStyle Style,
    CellColor Color);
