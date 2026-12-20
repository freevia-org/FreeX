using System.Runtime.InteropServices;

namespace FreeX.App.Services;

internal readonly record struct BidiVisualRun(int Start, int Length, bool RightToLeft);

/// <summary>Resolves visual runs using the Unicode bidi implementation supplied by macOS.</summary>
internal static class MacOsBidiLayout
{
    private const string Icu = "/usr/lib/libicucore.A.dylib";

    public static IReadOnlyList<BidiVisualRun>? TryGetVisualRuns(string text, bool rightToLeft)
    {
        // Avoid native calls for the common Latin-only case. Include surrogate
        // pairs for supplementary right-to-left scripts and explicit bidi controls.
        if (!OperatingSystem.IsMacOS() || string.IsNullOrEmpty(text) ||
            !text.Any(c => c is >= '\u0590' and <= '\u08ff' or >= '\u202a' and <= '\u202e'
                or >= '\u2066' and <= '\u2069' or >= '\ufb1d' and <= '\ufeff' or >= '\ud800' and <= '\udfff'))
            return null;

        var pinned = GCHandle.Alloc(text, GCHandleType.Pinned);
        IntPtr bidi = IntPtr.Zero;
        try
        {
            bidi = Open();
            if (bidi == IntPtr.Zero) return null;
            var error = 0;
            SetParagraph(bidi, pinned.AddrOfPinnedObject(), text.Length, (byte)(rightToLeft ? 1 : 0), IntPtr.Zero, ref error);
            if (error > 0) return null;
            var count = CountRuns(bidi, ref error);
            if (error > 0 || count <= 0 || count > text.Length) return null;
            var runs = new BidiVisualRun[count];
            for (var index = 0; index < count; index++)
            {
                var direction = GetVisualRun(bidi, index, out var start, out var length);
                if (direction is not (0 or 1) || start < 0 || length <= 0 || start > text.Length - length)
                    return null;
                runs[index] = new(start, length, direction == 1);
            }
            return runs;
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
        {
            return null;
        }
        finally
        {
            if (bidi != IntPtr.Zero) Close(bidi);
            pinned.Free();
        }
    }

    [DllImport(Icu, EntryPoint = "ubidi_open")]
    private static extern IntPtr Open();

    [DllImport(Icu, EntryPoint = "ubidi_close")]
    private static extern void Close(IntPtr bidi);

    [DllImport(Icu, EntryPoint = "ubidi_setPara")]
    private static extern void SetParagraph(IntPtr bidi, IntPtr text, int length, byte level, IntPtr embeddingLevels, ref int error);

    [DllImport(Icu, EntryPoint = "ubidi_countRuns")]
    private static extern int CountRuns(IntPtr bidi, ref int error);

    [DllImport(Icu, EntryPoint = "ubidi_getVisualRun")]
    private static extern int GetVisualRun(IntPtr bidi, int index, out int start, out int length);
}
