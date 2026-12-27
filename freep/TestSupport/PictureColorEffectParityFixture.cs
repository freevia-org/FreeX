using FreeP.App.Compositor;

namespace FreeP.TestSupport;

public sealed record PictureColorEffectScenario(
    string Name,
    PictureColorEffectPlan Plan,
    byte[] ExpectedBgra);

internal static class PictureColorEffectParityFixture
{
    public const int Width = 4;
    public const int Height = 1;

    public static byte[] SourceBgra =>
    [
        0, 0, 255, 255,
        0, 255, 0, 255,
        255, 0, 0, 255,
        64, 128, 192, 255,
    ];

    public static IReadOnlyList<PictureColorEffectScenario> Scenarios =>
    [
        new("Grayscale", new(true, null, null, null),
        [
            54, 54, 54, 255,
            182, 182, 182, 255,
            18, 18, 18, 255,
            136, 136, 136, 255,
        ]),
        new("BrightnessAndContrast", new(false, null, 0.25, -0.5),
        [
            111, 111, 239, 255,
            111, 239, 111, 255,
            239, 111, 111, 255,
            143, 175, 207, 255,
        ]),
        new("BiLevel", new(false, 0.5, null, null),
        [
            0, 0, 0, 255,
            255, 255, 255, 255,
            0, 0, 0, 255,
            255, 255, 255, 255,
        ]),
    ];
}
