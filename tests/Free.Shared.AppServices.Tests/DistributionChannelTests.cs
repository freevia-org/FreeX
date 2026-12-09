namespace Free.Shared.AppServices.Tests;

public sealed class DistributionChannelTests
{
    [Theory]
    [InlineData(null, DistributionChannelKind.Direct)]
    [InlineData("", DistributionChannelKind.Direct)]
    [InlineData("Direct", DistributionChannelKind.Direct)]
    [InlineData("unknown", DistributionChannelKind.Direct)]
    [InlineData("MicrosoftStore", DistributionChannelKind.MicrosoftStore)]
    [InlineData(" msix ", DistributionChannelKind.MicrosoftStore)]
    [InlineData("MacAppStore", DistributionChannelKind.MacAppStore)]
    [InlineData("mas", DistributionChannelKind.MacAppStore)]
    public void Parse_MapsBuildPropertyValues(string? value, DistributionChannelKind expected) =>
        DistributionChannel.Parse(value).Should().Be(expected);

    [Fact]
    public void OnlyStoreChannels_AreStoreManaged()
    {
        DistributionChannel.IsStore(DistributionChannelKind.Direct).Should().BeFalse();
        DistributionChannel.IsStore(DistributionChannelKind.MicrosoftStore).Should().BeTrue();
        DistributionChannel.IsStore(DistributionChannelKind.MacAppStore).Should().BeTrue();
    }

    [Fact]
    public void DefaultBuild_IsStampedDirect()
    {
        // Directory.Build.props stamps every executable, including this test host, with the
        // channel; ordinary builds must stay Direct so self-update keeps working.
        DistributionChannel.FromAssembly(typeof(DistributionChannelTests).Assembly)
            .Should().Be(DistributionChannelKind.Direct);
        DistributionChannel.GetStoreProductUrl(typeof(DistributionChannelTests).Assembly)
            .Should().BeNull();
    }
}
