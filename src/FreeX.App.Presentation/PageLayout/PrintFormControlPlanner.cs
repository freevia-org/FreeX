using FreeX.App.Presentation.ConditionalFormatting;
using FreeX.App.Presentation.Drawing;
using FreeX.Core.Model;

namespace FreeX.App.Presentation.PageLayout;

/// <summary>Paints legacy form controls using the same geometry as the worksheet controls.</summary>
public static class PrintFormControlPlanner
{
    private static readonly PresentationRgb White = new(255, 255, 255);
    private static readonly PresentationRgb Black = new(0, 0, 0);
    private static readonly PresentationRgb Gray = new(128, 128, 128);
    private static readonly PresentationRgb Chrome = new(224, 224, 224);
    private static readonly PresentationRgb Selection = new(204, 232, 255);

    public static IReadOnlyList<PrintPreviewPaintInstruction> BuildInstructions(PageFormControlBlock block, bool blackAndWhite)
    {
        var result = new List<PrintPreviewPaintInstruction>();
        var rect = block.Bounds;
        var scale = block.Scale;
        var border = blackAndWhite ? Black : Gray;
        var chrome = blackAndWhite ? White : Chrome;
        var font = new PageTextFont("Arial", 11 * scale, false, false, Black);
        void Box(LayoutRect r, PresentationRgb? fill, PresentationRgb? stroke = null) =>
            result.Add(PrintPreviewPaintInstruction.Rectangle(r, fill, stroke, scale));
        void Text(LayoutRect r, string? text, PageTextAlignment alignment = PageTextAlignment.Left)
        {
            if (string.IsNullOrWhiteSpace(text) || r.Width <= 0 || r.Height <= 0) return;
            result.Add(PrintPreviewPaintInstruction.TextRun(
                new LayoutPoint(r.Left + 2 * scale, r.Top + Math.Max(0, (r.Height - font.FontSize) / 2)),
                Math.Max(0, r.Width - 4 * scale), text, font, alignment) with { Clip = r });
        }
        void Triangle(LayoutRect r, FormControlTriangleDirection direction)
        {
            var t = FormControlRenderPlanner.GetTriangleLayout(r, direction);
            result.Add(PrintPreviewPaintInstruction.Polygon([t.First, t.Second, t.Third], Black));
        }
        void Button(LayoutRect r) => Box(r, chrome, border);
        var control = block.Model;
        switch (control.Kind)
        {
            case FormControlKind.CheckBox:
            case FormControlKind.OptionButton:
                var glyph = FormControlRenderPlanner.GetGlyphRect(rect, 13 * scale);
                if (control.Kind == FormControlKind.CheckBox)
                {
                    Box(glyph, White, border);
                    if (control.IsChecked)
                    {
                        var a = new LayoutPoint(glyph.Left + glyph.Width * .2, glyph.Top + glyph.Height * .52);
                        var b = new LayoutPoint(glyph.Left + glyph.Width * .42, glyph.Top + glyph.Height * .74);
                        var c = new LayoutPoint(glyph.Left + glyph.Width * .8, glyph.Top + glyph.Height * .24);
                        result.Add(PrintPreviewPaintInstruction.Line(a, b, Black, 1.6 * scale));
                        result.Add(PrintPreviewPaintInstruction.Line(b, c, Black, 1.6 * scale));
                    }
                }
                else
                {
                    result.Add(PrintPreviewPaintInstruction.Ellipse(glyph, White, border, scale));
                    if (control.IsChecked)
                        result.Add(PrintPreviewPaintInstruction.Ellipse(new LayoutRect(glyph.Left + glyph.Width * .25,
                            glyph.Top + glyph.Height * .25, glyph.Width * .5, glyph.Height * .5), Black));
                }
                Text(new LayoutRect(glyph.Right + 2 * scale, rect.Top, Math.Max(0, rect.Right - glyph.Right - 2 * scale), rect.Height),
                    FormControlRenderPlanner.GetCaption(control));
                break;
            case FormControlKind.Button:
                Button(rect);
                Text(rect, FormControlRenderPlanner.GetCaption(control), PageTextAlignment.Center);
                break;
            case FormControlKind.Label:
                Text(rect, FormControlRenderPlanner.GetCaption(control));
                break;
            case FormControlKind.GroupBox:
                var group = FormControlRenderPlanner.GetGroupBoxLayout(rect, 14 * scale);
                Box(group.Frame, null, border);
                var caption = FormControlRenderPlanner.GetCaption(control);
                if (caption.Length > 0)
                {
                    var captionRect = new LayoutRect(group.Caption.Left + 6 * scale, group.Caption.Top,
                        Math.Max(0, Math.Min(group.Caption.Width - 6 * scale, (caption.Length * 7 + 4) * scale)), group.Caption.Height);
                    Box(captionRect, White);
                    Text(captionRect, caption);
                }
                break;
            case FormControlKind.DropDown:
                Box(rect, White, border);
                var drop = FormControlRenderPlanner.GetDropDownButtonRect(rect);
                Button(drop);
                Triangle(drop, FormControlTriangleDirection.Down);
                Text(FormControlRenderPlanner.GetDropDownTextRect(rect, drop), block.SelectedText);
                break;
            case FormControlKind.ListBox:
                Box(rect, White, border);
                var rowHeight = FormControlRenderPlanner.ListItemRowHeight * scale;
                for (var i = 0; i < block.Items.Count; i++)
                {
                    var row = new LayoutRect(rect.Left + scale, rect.Top + scale + i * rowHeight,
                        Math.Max(0, rect.Width - 2 * scale), Math.Min(rowHeight, rect.Height - scale - i * rowHeight));
                    if (row.Height <= 0) break;
                    if (control.SelectedIndex == block.FirstItemIndex + i)
                        Box(row, blackAndWhite ? Chrome : Selection);
                    Text(row, block.Items[i]);
                }
                break;
            case FormControlKind.Spinner:
            case FormControlKind.ScrollBar:
                if (control.Kind == FormControlKind.ScrollBar) Box(rect, chrome, border);
                var pair = control.Kind == FormControlKind.Spinner
                    ? FormControlRenderPlanner.GetSpinnerButtonLayout(rect, 17 * scale)
                    : FormControlRenderPlanner.GetScrollBarButtonLayout(rect);
                Button(pair.FirstButton);
                Button(pair.SecondButton);
                Triangle(pair.FirstButton, pair.FirstDirection);
                Triangle(pair.SecondButton, pair.SecondDirection);
                break;
        }
        // Keep all chrome and captions inside the visible portion of the page and control.
        var clip = LayoutRect.FromCorners(Math.Max(rect.Left, block.BodyClip.Left), Math.Max(rect.Top, block.BodyClip.Top),
            Math.Min(rect.Right, block.BodyClip.Right), Math.Min(rect.Bottom, block.BodyClip.Bottom));
        for (var i = 0; i < result.Count; i++)
        {
            var local = result[i].Clip ?? clip;
            var x = Math.Max(clip.Left, local.Left);
            var y = Math.Max(clip.Top, local.Top);
            var intersection = new LayoutRect(x, y, Math.Max(0, Math.Min(clip.Right, local.Right) - x),
                Math.Max(0, Math.Min(clip.Bottom, local.Bottom) - y));
            result[i] = result[i] with { Clip = intersection };
        }
        return result;
    }
}
