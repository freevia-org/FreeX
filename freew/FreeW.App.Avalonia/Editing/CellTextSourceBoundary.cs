using System.Globalization;

namespace FreeW.App.Avalonia.Editing;

// Displayed fields are atomic in the model; ordinary text uses UTF-16 grapheme boundaries.
internal static class CellTextSourceBoundary
{
    internal static (int Start, int End) Map(int sourceStart, int sourceLength, int displayLength,
        int elementStart, int elementEnd, int index, bool field)
    {
        if (field)
            return (index == 0 ? sourceStart : -1,
                index == displayLength - 1 ? sourceStart + sourceLength : -1);

        return (index == elementStart ? sourceStart + elementStart : -1,
            index == elementEnd - 1 ? sourceStart + elementEnd : -1);
    }

    internal static int[] GraphemeStarts(string text) => StringInfo.ParseCombiningCharacters(text);

    // Wrapped field fragments have no editable interior source boundary. Use the
    // owning run's start for hit testing, while keeping the final authored endpoint.
    internal static (int Start, int End) ForCaret(int start, int end, int fieldOwner) =>
        (start >= 0 ? start : fieldOwner, end >= 0 ? end : fieldOwner);
}
