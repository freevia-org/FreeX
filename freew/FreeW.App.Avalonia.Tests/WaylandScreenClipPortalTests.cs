using FreeW.App.Avalonia.Editing;

namespace FreeW.App.Avalonia.Tests;

public sealed class WaylandScreenClipPortalTests
{
    [Theory]
    [InlineData("file:///tmp/freew%20clip.png", true)]
    [InlineData("https://example.com/clip.png", false)]
    [InlineData("file://server/share/clip.png", false)]
    [InlineData("relative.png", false)]
    [InlineData(null, false)]
    public void PortalOnlyAcceptsLocalFileUris(string? value, bool expected)
    {
        WaylandScreenClipPortal.TryGetLocalImageUri(value, out _).Should().Be(expected);
    }
}
