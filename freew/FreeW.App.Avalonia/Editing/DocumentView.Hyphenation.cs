using System.Globalization;
using FreeW.App.Presentation.Dialogs;
using FreeW.App.Presentation.DocumentView;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Editing;

public sealed partial class DocumentView
{
    internal IReadOnlyList<int> BuildHostHyphenationOffsets(
        string text, ParagraphFormatting paragraph, Func<int, string?> languageAt)
    {
        if (!OperatingSystem.IsLinux())
            return AutomaticHyphenationDisplayPlanner.BuildBreakOffsets(text, _doc.Page, paragraph);
        if (!_doc.Page.AutoHyphenation || paragraph.SuppressAutoHyphens)
            return [];

        var offsets = new List<int>();
        static bool WordChar(char c) => char.IsLetter(c) ||
            CharUnicodeInfo.GetUnicodeCategory(c) is UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark;
        for (var start = 0; start < text.Length;)
        {
            if (!WordChar(text[start])) { start++; continue; }
            var end = start + 1;
            while (end < text.Length && WordChar(text[end])) end++;
            var word = text[start..end];
            // Authored soft hyphens already provide a break; do not add automatic ones around them.
            if ((start == 0 || text[start - 1] != Hyphenator.SoftHyphen)
                && (end == text.Length || text[end] != Hyphenator.SoftHyphen)
                && (!_doc.Page.DoNotHyphenateCaps || !word.Where(char.IsLetter).All(char.IsUpper)))
            {
                var language = languageAt(start);
                var breaks = HostHyphenationBreakPoints(word, language);
                offsets.AddRange(breaks.Select(offset => start + offset));
            }
            start = end;
        }
        return offsets;
    }

    private string? HyphenationLanguage(RunFormatting format) => format.LanguageTag ?? _doc.DefaultRun.LanguageTag;

    internal ManualHyphenationSession CreateManualHyphenationSession() =>
        ManualHyphenationPlanner.CreateSession(_doc, OperatingSystem.IsLinux() ? HostHyphenationBreakPoints : null);

    private static IReadOnlyList<int> HostHyphenationBreakPoints(string word, string? language)
    {
        var breaks = LinuxHyphenationProvider.Default?.BreakPoints(word, language);
        if (breaks is not null) return breaks;
        return string.IsNullOrWhiteSpace(language)
            || language.Equals("en", StringComparison.OrdinalIgnoreCase)
            || language.StartsWith("en-", StringComparison.OrdinalIgnoreCase)
            || language.StartsWith("en_", StringComparison.OrdinalIgnoreCase)
            ? Hyphenator.BreakPoints(word) : [];
    }
}
