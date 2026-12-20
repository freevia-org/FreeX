using System.Text;

namespace FreeX.App.Presentation.Text;

public readonly record struct TextBidiRun(int Start, int Length, bool RightToLeft);

/// <summary>Optional visual run ordering supplied by a host text engine.</summary>
public interface IBidirectionalTextMeasurer : ITextMeasurer
{
    IReadOnlyList<TextBidiRun>? GetBidiRuns(string text, bool rightToLeft);
}

/// <summary>Identifies lines whose strong letters all have right-to-left direction.</summary>
public static class TextDirection
{
    public static bool IsRightToLeftOnly(string text)
    {
        var foundRightToLeft = false;
        foreach (var rune in text.EnumerateRunes())
        {
            if (!Rune.IsLetterOrDigit(rune)) continue;
            if ((rune.Value is >= 0x0590 and <= 0x08ff or >= 0xfb1d and <= 0xfdff or >= 0xfe70 and <= 0xfeff)
                && Rune.IsLetter(rune))
                foundRightToLeft = true;
            else
                return false;
        }
        return foundRightToLeft;
    }
}
