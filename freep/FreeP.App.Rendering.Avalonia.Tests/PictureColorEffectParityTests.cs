using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Headless;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using FreeP.App.Rendering.Avalonia;
using FreeP.TestSupport;

namespace FreeP.App.Rendering.Avalonia.Tests;

public sealed class PictureColorEffectParityTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(SlideHeadlessApp).Assembly);

    [Theory]
    [MemberData(nameof(Scenarios))]
    public async Task AppliesEffectsToSourcePixels(PictureColorEffectScenario scenario)
    {
        byte[] actual = [];
        await Session.Dispatch(() =>
        {
            var sourcePixels = PictureColorEffectParityFixture.SourceBgra;
            var handle = GCHandle.Alloc(sourcePixels, GCHandleType.Pinned);
            try
            {
                using var source = new Bitmap(
                    PixelFormat.Bgra8888,
                    AlphaFormat.Unpremul,
                    handle.AddrOfPinnedObject(),
                    new PixelSize(PictureColorEffectParityFixture.Width, PictureColorEffectParityFixture.Height),
                    new Vector(96, 96),
                    PictureColorEffectParityFixture.Width * 4);
                using var transformed = SlideCanvas.ApplyColorEffectsAvalonia(source, scenario.Plan);
                using var framebuffer = transformed.Lock();
                actual = new byte[scenario.ExpectedBgra.Length];
                Marshal.Copy(framebuffer.Address, actual, 0, actual.Length);
            }
            finally
            {
                handle.Free();
            }
        }, CancellationToken.None);

        Assert.Equal(scenario.ExpectedBgra, actual);
    }

    public static IEnumerable<object[]> Scenarios =>
        PictureColorEffectParityFixture.Scenarios.Select(scenario => new object[] { scenario });
}
