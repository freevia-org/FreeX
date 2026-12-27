using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Media;
using FreeX.App.Presentation.Charts;

namespace FreeX.App.Avalonia.Charts;

internal static class ChartAxisTitleRunRenderer
{
    internal static void Apply(TextBlock block, IReadOnlyList<ChartAxisTitleRuns.TitleRun> runs, double scale)
    {
        foreach (var item in runs)
        {
            var run = new Run(item.Text);
            if (item.Bold is { } bold) run.FontWeight = bold ? FontWeight.Bold : FontWeight.Normal;
            if (item.Italic is { } italic) run.FontStyle = italic ? FontStyle.Italic : FontStyle.Normal;
            if (item.Underline == true && item.Strike)
            {
                var decorations = new TextDecorationCollection();
                foreach (var decoration in TextDecorations.Underline) decorations.Add(decoration);
                foreach (var decoration in TextDecorations.Strikethrough) decorations.Add(decoration);
                run.TextDecorations = decorations;
            }
            else if (item.Underline == true) run.TextDecorations = TextDecorations.Underline;
            else if (item.Strike) run.TextDecorations = TextDecorations.Strikethrough;
            if (item.Baseline != 0)
                run.BaselineAlignment = item.Baseline > 0 ? BaselineAlignment.Superscript : BaselineAlignment.Subscript;
            if (item.FontSize is { } size) run.FontSize = size * scale;
            if (item.FontFamily is { } family) run.FontFamily = new FontFamily(family);
            if (item.Color is { } color)
                run.Foreground = new SolidColorBrush(global::Avalonia.Media.Color.FromRgb(color.R, color.G, color.B));
            block.Inlines!.Add(run);
        }
    }
}
