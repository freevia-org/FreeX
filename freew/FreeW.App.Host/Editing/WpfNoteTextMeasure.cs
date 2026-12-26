using System.Collections.Concurrent;
using System.Globalization;
using System.Windows;
using System.Windows.Media;
using FreeW.App.Presentation.DocumentView;

namespace FreeW.App.Host.Editing;

internal static class WpfNoteTextMeasure
{
    private static readonly ConcurrentDictionary<(string Family, double Size, string Culture, string Text), double> Widths = new();

    internal static double Measure(NoteRowLayout layout, string text)
    {
        if (Widths.Count > 8192)
            Widths.Clear();
        var key = (string.IsNullOrWhiteSpace(layout.FontFamily) ? "Calibri" : layout.FontFamily,
            layout.FontSizePt, CultureInfo.CurrentCulture.Name, text);
        return Widths.GetOrAdd(key, static key =>
        {
            var formatted = new FormattedText(key.Text, CultureInfo.GetCultureInfo(key.Culture), FlowDirection.LeftToRight,
                new Typeface(new FontFamily(key.Family), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal),
                key.Size * 96 / 72, Brushes.Black, 1);
            return formatted.WidthIncludingTrailingWhitespace;
        });
    }
}
