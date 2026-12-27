using System.Windows.Media;
using System.Windows.Media.Imaging;
using FreeP.App.Rendering.Wpf;
using FreeP.TestSupport;

namespace FreeP.App.Host.Tests;

public sealed class PictureColorEffectParityTests
{
    [StaTheory]
    [MemberData(nameof(Scenarios))]
    public void AppliesEffectsToSourcePixels(PictureColorEffectScenario scenario)
    {
        var source = BitmapSource.Create(
            PictureColorEffectParityFixture.Width,
            PictureColorEffectParityFixture.Height,
            96,
            96,
            PixelFormats.Bgra32,
            null,
            PictureColorEffectParityFixture.SourceBgra,
            PictureColorEffectParityFixture.Width * 4);

        var transformed = SlideCanvas.ApplyColorEffectsWpf(source, scenario.Plan);
        var actual = new byte[scenario.ExpectedBgra.Length];
        transformed.CopyPixels(actual, PictureColorEffectParityFixture.Width * 4, 0);

        Assert.Equal(scenario.ExpectedBgra, actual);
    }

    public static IEnumerable<object[]> Scenarios =>
        PictureColorEffectParityFixture.Scenarios.Select(scenario => new object[] { scenario });
}
