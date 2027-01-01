using FluentAssertions;

namespace FreeX.App.Avalonia.Tests;

public sealed class LinuxWindowHandleTests
{
    [Theory]
    [InlineData("XID", 123, true)]
    [InlineData("XID", 0, false)]
    [InlineData("Wayland", 123, false)]
    [InlineData(null, 123, false)]
    public void X11Activation_RequiresAnX11WindowHandle(string? descriptor, int handle, bool expected) =>
        X11WindowActivator.IsX11WindowHandle(descriptor, new IntPtr(handle)).Should().Be(expected);
}
