namespace FreeX.Core.Model;

/// <summary>
/// The kind of legacy Excel form control (the controls under the Developer tab's
/// "Form Controls" group, stored as VML shapes + ctrlProps in the XLSX package).
/// </summary>
public enum FormControlKind
{
    /// <summary>An unrecognized or not-yet-modeled control type. The native XML is still preserved.</summary>
    Unknown,
    Button,
    CheckBox,
    OptionButton,
    DropDown,
    ListBox,
    GroupBox,
    Label,
    ScrollBar,
    Spinner,
}

/// <summary>
/// A legacy Excel form control loaded from an XLSX worksheet. Captures the modeled state
/// (type, anchor, checked/value/min/max, linked cell) so the control is no longer silently
/// dropped on load. Round-trip preservation of the underlying VML/ctrlProps package parts is
/// handled separately so unmodeled attributes are not lost.
/// </summary>
public sealed class FormControlModel
{
    /// <summary>Modeled control kind.</summary>
    public FormControlKind Kind { get; set; } = FormControlKind.Unknown;

    /// <summary>The control shape name (e.g. "Check Box 1"), when present. This is the internal
    /// shape NAME, not the visible label — see <see cref="Caption"/> for the displayed text.</summary>
    public string? Name { get; set; }

    /// <summary>The control's authored display text (its visible caption/label), read from the VML
    /// shape's <c>v:textbox</c>. <see langword="null"/> when the control has no authored caption
    /// (Excel draws no label in that case — the shape <see cref="Name"/> is NOT shown).</summary>
    public string? Caption { get; set; }

    /// <summary>The drawing shape id from the worksheet control element.</summary>
    public uint? ShapeId { get; set; }

    /// <summary>The cell anchor range the control is positioned over (from/to anchor cells).</summary>
    public GridRange? Anchor { get; set; }

    /// <summary>
    /// The control's sub-cell anchor offsets (per-cell <c>colOff</c>/<c>rowOff</c> in EMU), preserved
    /// from the worksheet <c>controlPr/anchor</c> or the VML <c>x:ClientData/x:Anchor</c>. Mirrors how
    /// pictures/slicers carry a <see cref="DrawingAnchorRange"/> so the control rect reflects the true
    /// sub-cell position+size rather than snapping to whole-cell spans. The anchor's cell columns/rows
    /// are 0-based (matching <see cref="DrawingAnchorRange"/>); <see langword="null"/> when no offsets
    /// were recoverable, in which case the render falls back to a whole-cell span over <see cref="Anchor"/>.
    /// </summary>
    public DrawingAnchorRange? AnchorOffsets { get; set; }

    /// <summary>
    /// Whether the control resizes when rows or columns are inserted or deleted inside it: the
    /// worksheet <c>controlPr/anchor</c>'s <c>sizeWithCells</c>. Excel draws its controls as "move
    /// but don't size with cells", so a column inserted inside such a control leaves its size alone.
    /// <see langword="true"/> (the earlier behaviour) for controls with no loaded anchor.
    /// </summary>
    public bool SizesWithCells { get; set; } = true;

    /// <summary>
    /// Whether the control moves when rows or columns are inserted or deleted before it: the
    /// worksheet <c>controlPr/anchor</c>'s <c>moveWithCells</c>. A control set to "don't move or size
    /// with cells" stays where it is, even when the cells under it are deleted.
    /// <see langword="true"/> for controls with no loaded anchor.
    /// </summary>
    public bool MovesWithCells { get; set; } = true;

    /// <summary>
    /// The worksheet cell the control is linked to (its result/state is mirrored there).
    /// May be an A1 reference, a defined-name, or a cross-sheet reference. Preserved verbatim.
    /// </summary>
    public string? LinkedCell { get; set; }

    /// <summary>For list-style controls, the source range whose items populate the list. Preserved verbatim.</summary>
    public string? ListFillRange { get; set; }

    /// <summary>For checkboxes and option buttons: whether the control is checked.</summary>
    public bool IsChecked { get; set; }

    /// <summary>For spinner/scrollbar controls: the current value.</summary>
    public int? Value { get; set; }

    /// <summary>For spinner/scrollbar controls: the minimum value.</summary>
    public int? Min { get; set; }

    /// <summary>For spinner/scrollbar controls: the maximum value.</summary>
    public int? Max { get; set; }

    /// <summary>For spinner/scrollbar controls: the incremental step.</summary>
    public int? Increment { get; set; }

    /// <summary>For scrollbar controls: the page-change amount.</summary>
    public int? PageChange { get; set; }

    /// <summary>For list/dropdown controls: the selected item index (1-based, Excel <c>sel</c>).</summary>
    public int? SelectedIndex { get; set; }

    /// <summary>
    /// The macro the control runs when clicked or changed (Excel's "Assign Macro", <c>OnAction</c>),
    /// as the file names it, such as <c>Macro1</c> or <c>Module1.Macro1</c>.
    /// </summary>
    public string? Macro { get; set; }

    /// <summary>
    /// For list/dropdown controls: the resolved display text of the currently selected item
    /// (the <see cref="SelectedIndex"/>-th cell value of <see cref="ListFillRange"/>). This is a
    /// render-time projection populated by the host before the control is handed to the renderer
    /// (see <c>FormControlListResolver</c>) so the UI layer never needs raw workbook/range access.
    /// <see langword="null"/> when there is no selection or the source range cannot be resolved.
    /// </summary>
    public string? SelectedText { get; set; }
}
