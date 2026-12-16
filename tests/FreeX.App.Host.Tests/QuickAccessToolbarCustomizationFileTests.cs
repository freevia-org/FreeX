using System.IO;
using System.Text.Json;
using FluentAssertions;

namespace FreeX.App.Host.Tests;

public sealed class QuickAccessToolbarCustomizationFileTests
{
    [Fact]
    public void Contract_ProvidesSharedMenuLabelsAndAllPickerPatterns()
    {
        QuickAccessToolbarCustomizationFile.ImportMenuHeader.Should().Be("_Import customization file...");
        QuickAccessToolbarCustomizationFile.ExportMenuHeader.Should().Be("_Export customization file...");
        QuickAccessToolbarCustomizationFile.FilePickerPatterns.Should().Equal(
            "*.freex-qat.json", "*.json", "*.*");
    }

    [Fact]
    public void Serialize_WritesFreeXOwnedJsonWithNormalizedCommands()
    {
        var json = QuickAccessToolbarCustomizationFile.Serialize(
            [
                QuickAccessToolbarCommandIds.Save,
                "bold",
                "MissingCommand",
                QuickAccessToolbarCommandIds.Bold
            ],
            quickAccessToolbarBelowRibbon: true);

        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        root.GetProperty("format").GetString().Should().Be(QuickAccessToolbarCustomizationFile.FileFormat);
        root.GetProperty("version").GetInt32().Should().Be(QuickAccessToolbarCustomizationFile.CurrentVersion);
        root.GetProperty("quickAccessToolbarBelowRibbon").GetBoolean().Should().BeTrue();
        root.GetProperty("showQuickAccessToolbar").GetBoolean().Should().BeTrue();
        root.GetProperty("showCommandLabels").GetBoolean().Should().BeFalse();
        root.GetProperty("commands")
            .EnumerateArray()
            .Select(element => element.GetString())
            .Should()
            .Equal(QuickAccessToolbarCommandIds.Save, QuickAccessToolbarCommandIds.Bold);
    }

    [Fact]
    public void TryDeserialize_NormalizesKnownCommandsAndDropsDuplicates()
    {
        var json = """
            {
              "format": "FreeX.QuickAccessToolbarCustomization",
              "version": 1,
              "quickAccessToolbarBelowRibbon": true,
              "commands": [ "save", "Bold", "SAVE", "Undo" ]
            }
            """;

        var result = QuickAccessToolbarCustomizationFile.TryDeserialize(json);

        result.Success.Should().BeTrue();
        result.Customization.Should().NotBeNull();
        result.Customization!.QuickAccessToolbarBelowRibbon.Should().BeTrue();
        result.Customization.ShowQuickAccessToolbar.Should().BeTrue("version 1 files without display fields preserve the visible default");
        result.Customization.ShowCommandLabels.Should().BeFalse();
        result.Customization.CommandIds.Should().Equal(
            QuickAccessToolbarCommandIds.Save,
            QuickAccessToolbarCommandIds.Bold,
            QuickAccessToolbarCommandIds.Undo);
    }

    [Fact]
    public void TryDeserialize_RejectsMixedUnknownCommandIdsInsteadOfSilentlyDroppingThem()
    {
        var json = """
            {
              "format": "FreeX.QuickAccessToolbarCustomization",
              "version": 1,
              "quickAccessToolbarBelowRibbon": true,
              "commands": [ "Save", "MissingCommand", "Bold", "missingcommand", "FutureCommand" ]
            }
            """;

        var result = QuickAccessToolbarCustomizationFile.TryDeserialize(json);

        result.Success.Should().BeFalse();
        result.Customization.Should().BeNull();
        result.ErrorMessage.Should().Contain("cannot add");
        result.ErrorMessage.Should().Contain("MissingCommand");
        result.ErrorMessage.Should().Contain("FutureCommand");
    }

    [Theory]
    [InlineData("""{ "format": "Office.CustomUI", "version": 1, "commands": [ "Save" ] }""", "not a FreeX")]
    [InlineData("""{ "format": "FreeX.QuickAccessToolbarCustomization", "version": 2, "commands": [ "Save" ] }""", "Unsupported")]
    [InlineData("""{ "format": "FreeX.QuickAccessToolbarCustomization", "version": 1, "commands": [ "Missing" ] }""", "cannot add")]
    [InlineData("""{ "format": "FreeX.QuickAccessToolbarCustomization", "version": 1 }""", "does not list any")]
    [InlineData("""{ """, "not valid FreeX")]
    public void TryDeserialize_RejectsInvalidCustomizationFiles(string json, string expectedErrorFragment)
    {
        var result = QuickAccessToolbarCustomizationFile.TryDeserialize(json);

        result.Success.Should().BeFalse();
        result.Customization.Should().BeNull();
        result.ErrorMessage.Should().Contain(expectedErrorFragment);
    }

    [Fact]
    public void TrySaveAndTryLoad_RoundTripThroughLocalJsonFile()
    {
        using var temp = new TestTemporaryDirectory();
        var path = Path.Combine(temp.Path, "toolbar.freex-qat.json");

        QuickAccessToolbarCustomizationFile.TrySave(
            path,
            [QuickAccessToolbarCommandIds.Open, QuickAccessToolbarCommandIds.Save],
            quickAccessToolbarBelowRibbon: false,
            out var errorMessage)
            .Should()
            .BeTrue(errorMessage);

        var result = QuickAccessToolbarCustomizationFile.TryLoad(path);

        result.Success.Should().BeTrue();
        result.Customization.Should().NotBeNull();
        result.Customization!.QuickAccessToolbarBelowRibbon.Should().BeFalse();
        result.Customization.CommandIds.Should().Equal(
            QuickAccessToolbarCommandIds.Open,
            QuickAccessToolbarCommandIds.Save);
    }
}
