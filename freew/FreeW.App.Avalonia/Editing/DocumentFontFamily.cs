using Avalonia.Media;
using Free.Shared.Pdf.Skia;

namespace FreeW.App.Avalonia.Editing;

internal static class DocumentFontFamily
{
    // Keep the document's requested name intact; substitute only for host rendering.
    public static FontFamily Resolve(string? name) =>
        string.IsNullOrWhiteSpace(name)
            ? FontFamily.Default
            : new FontFamily(SkiaTypefaceResolver.ResolveFamilyName(name)!);
}
