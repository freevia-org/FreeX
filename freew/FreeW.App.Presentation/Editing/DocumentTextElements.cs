using System.Globalization;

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
}
