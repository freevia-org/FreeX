using System.Globalization;
using System.Text;

namespace FreeW.App.Presentation.Editing;

/// <summary>Maps UTF-16 document offsets to Unicode text-element boundaries.</summary>
public static class DocumentTextElements
{
    public static int Previous(string text, int offset)
    {
        offset = Math.Clamp(offset, 0, text.Length);
        if (offset == 0) return 0;
        var starts = StringInfo.ParseCombiningCharacters(text);
        var index = Array.BinarySearch(starts, offset);
        return starts[index >= 0 ? index - 1 : ~index - 1];
    }

    public static int Next(string text, int offset)
    {
        offset = Math.Clamp(offset, 0, text.Length);
        if (offset == text.Length) return offset;
        var starts = StringInfo.ParseCombiningCharacters(text);
        var index = Array.BinarySearch(starts, offset);
        var next = index >= 0 ? index + 1 : ~index;
        return next < starts.Length ? starts[next] : text.Length;
    }

    public static int Floor(string text, int offset) =>
        offset <= 0 ? 0 : offset >= text.Length ? text.Length : Previous(text, offset + 1);

    public static int Ceiling(string text, int offset) =>
        offset <= 0 ? 0 : offset >= text.Length ? text.Length : Next(text, offset - 1);

    public static int WordBoundary(string text, int offset, bool forward)
    {
        var starts = StringInfo.ParseCombiningCharacters(text);
        offset = Math.Clamp(offset, 0, text.Length);
        var index = offset == text.Length ? starts.Length : Array.BinarySearch(starts, offset);
        if (index < 0) index = ~index - 1;
        if (forward)
        {
            if (index == starts.Length) return text.Length;
            var kind = Kind(text, starts[index]);
            while (index < starts.Length && Kind(text, starts[index]) == kind) index++;
            while (index < starts.Length && Kind(text, starts[index]) == 0) index++;
        }
        else
        {
            while (index > 0 && Kind(text, starts[index - 1]) == 0) index--;
            if (index == 0) return 0;
            var kind = Kind(text, starts[index - 1]);
            while (index > 0 && Kind(text, starts[index - 1]) == kind) index--;
        }
        return index == starts.Length ? text.Length : starts[index];
    }

    private static int Kind(string text, int offset)
    {
        if (char.IsWhiteSpace(text[offset])) return 0;
        if (Rune.TryGetRuneAt(text, offset, out var rune)
            && (Rune.IsLetterOrDigit(rune) || rune.Value == '_'))
            return 1;
        return 2;
    }
}
