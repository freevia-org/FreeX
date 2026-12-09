namespace Free.Shared.AppServices.Tests;

public sealed class PlatformLaunchArgumentsTests
{
    [Fact]
    public void MacOS_DropsProcessSerialNumberAndUserDefaultsPairs()
    {
        string[] arguments =
        [
            "-psn_0_12345",
            "-AppleLanguages", "(de-DE)",
            "/Users/test/Book.xlsx",
            "-NSDocumentRevisionsDebugMode", "YES",
            "-AppleLocale", "de_DE",
            "Other.csv",
        ];

        PlatformLaunchArguments.RemoveSystemArguments(arguments, isMacOS: true)
            .Should().Equal("/Users/test/Book.xlsx", "Other.csv");
    }

    [Fact]
    public void MacOS_KeepsFileNamesThatOnlyLookLikeOptions()
    {
        string[] arguments = ["-Applesauce.csv", "-NSFile.xlsx", "-AppleReport.xlsx"];

        PlatformLaunchArguments.RemoveSystemArguments(arguments, isMacOS: true)
            .Should().Equal(arguments);
    }

    [Fact]
    public void OtherPlatforms_AreUnchanged()
    {
        string[] arguments = ["-AppleLanguages", "(de-DE)", "Book.xlsx"];

        PlatformLaunchArguments.RemoveSystemArguments(arguments, isMacOS: false)
            .Should().Equal(arguments);
    }
}
