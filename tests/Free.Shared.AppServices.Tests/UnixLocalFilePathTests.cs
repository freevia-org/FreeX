namespace Free.Shared.AppServices.Tests;

public sealed class UnixLocalFilePathTests
{
    [Theory]
    [InlineData("/tmp/Revenue%20Report.xlsx")]
    [InlineData("/tmp/Revenue#1.xlsx")]
    [InlineData("/tmp/Revenue?draft.xlsx")]
    public void UnixAbsolutePathsPreserveLiteralFileNameCharacters(string path)
    {
        LocalFilePath.TryNormalize(path, isWindows: false, out var normalized).Should().BeTrue();
        normalized.Should().Be(path);
    }

    [Fact]
    public void FileUrisStillDecodeEscapedCharacters()
    {
        LocalFilePath.TryNormalize("file:///tmp/Revenue%20Report.xlsx", isWindows: false, out var normalized)
            .Should().BeTrue();
        normalized.Should().Be("/tmp/Revenue Report.xlsx");
    }

    [Fact]
    public void StartupDeduplicatesEquivalentUnixPaths()
    {
        if (OperatingSystem.IsWindows())
            return;

        var plan = StartupFileOpenPlanner.Plan(
            ["/tmp/exports/../Revenue%20Report.xlsx", "/tmp/Revenue%20Report.xlsx"],
            recoveryAccepted: false, fileExists: _ => true);
        plan.Entries.Should().ContainSingle().Which.Path.Should().Be("/tmp/Revenue%20Report.xlsx");
    }
}
