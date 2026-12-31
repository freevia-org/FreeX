using FluentAssertions;

namespace FreeX.App.Avalonia.Tests;

public sealed class LinuxKeyLockIndicatorTests
{
    [Theory]
    [InlineData(0u, 0, false)]
    [InlineData(4u, 2, true)]
    [InlineData(0x80000000u, 31, true)]
    [InlineData(4u, -1, null)]
    [InlineData(4u, 32, null)]
    public void DecodeIndicator_PreservesUnknownAndKnownStates(uint state, int index, bool? expected) =>
        X11KeyLockState.DecodeIndicator(state, index).Should().Be(expected);
}
