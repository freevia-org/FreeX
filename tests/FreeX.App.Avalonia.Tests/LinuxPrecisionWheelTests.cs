namespace FreeX.App.Avalonia.Tests;

public sealed class LinuxPrecisionWheelTests
{
    [Theory]
    [InlineData(true, false, true)]
    [InlineData(false, true, true)]
    [InlineData(false, false, false)]
    public void PrecisionWheelInput_IsEnabledForLinuxAndMacOS(bool linux, bool macOS, bool expected) =>
        MainWindow.UsePrecisionWheelInput(linux, macOS).Should().Be(expected);

    [Fact]
    public void ChildWheel_AccumulatesFractionalPacketsOnLinux()
    {
        if (!OperatingSystem.IsLinux())
            return;

        var accumulator = new PointerWheelNotchAccumulator();
        MainWindow.ResolveChildWheelNotches(-0.25, accumulator).Should().Be(0);
        MainWindow.ResolveChildWheelNotches(-0.75, accumulator).Should().Be(-1);
    }
}
