using FreeP.Core.Model;

namespace FreeP.Core.IO;

internal static class PptxTextVerticalTypeCodec
{
    public static TextVerticalType Read(string? value) => value switch
    {
        "vert" => TextVerticalType.Vertical,
        "vert270" => TextVerticalType.Vertical270,
        "eaVert" => TextVerticalType.EastAsianVertical,
        "wordArtVert" => TextVerticalType.WordArtVertical,
        "wordArtVertRtl" => TextVerticalType.WordArtVerticalRtl,
        _ => TextVerticalType.Horizontal
    };

    public static string Write(TextVerticalType value) => value switch
    {
        TextVerticalType.Vertical => "vert",
        TextVerticalType.Vertical270 => "vert270",
        TextVerticalType.EastAsianVertical => "eaVert",
        TextVerticalType.WordArtVertical => "wordArtVert",
        TextVerticalType.WordArtVerticalRtl => "wordArtVertRtl",
        _ => "horz"
    };
}
