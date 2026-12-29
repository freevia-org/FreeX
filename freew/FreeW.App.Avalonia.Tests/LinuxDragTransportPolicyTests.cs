using FreeW.App.Avalonia.Editing;

namespace FreeW.App.Avalonia.Tests;

public sealed class LinuxDragTransportPolicyTests
{
    [Theory]
    [InlineData("XID", 42, true)]
    [InlineData("WL_SURFACE", 42, false)]
    [InlineData("XID", 0, false)]
    [InlineData(null, 0, false)]
    public void Xdnd_requires_an_actual_x11_surface(string? descriptor, int handle, bool expected) =>
        LinuxDragTransportPolicy.IsX11Surface(descriptor, handle).Should().Be(expected);

    [Fact]
    public void Native_surface_can_fall_back_even_when_display_is_also_set()
    {
        LinuxDragTransportPolicy.CanUseNativeFallback("WL_SURFACE", 42, false).Should().BeTrue();
        LinuxDragTransportPolicy.CanUseNativeFallback("WL_SURFACE", 42, true).Should().BeTrue();
        LinuxDragTransportPolicy.CanUseNativeFallback("XID", 42, false).Should().BeFalse();
        LinuxDragTransportPolicy.CanUseNativeFallback("XID", 42, true).Should().BeFalse();
        LinuxDragTransportPolicy.CanUseNativeFallback("XID", 0, true).Should().BeFalse();
        LinuxDragTransportPolicy.CanUseNativeFallback(null, 0, true).Should().BeTrue();
    }
}
