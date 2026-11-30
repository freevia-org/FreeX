using System.Text;
using FreeW.App.Presentation.Shell;
using FreeW.Core.IO;

namespace FreeW.App.Presentation.Tests;

public sealed class PreservedHeaderFooterSaveCompatibilityTests
{
    [Theory]
    [InlineData("copy.docx", false)]
    [InlineData("copy.rtf", true)]
    [InlineData("copy.odt", true)]
    [InlineData("copy.txt", true)]
    public void SourceOnlyStoryUsesExistingPackageLossWarningWithoutANativeWarning(string path, bool warns)
    {
        var document = TextDocument.CreateEmpty();
        var part = new PreservedPart("/word/header1.xml", Encoding.UTF8.GetBytes(
            "<w:hdr xmlns:w=\"http://schemas.openxmlformats.org/wordprocessingml/2006/main\"/>"),
            "application/vnd.openxmlformats-officedocument.wordprocessingml.header+xml");
        document.Preserved.Parts.Add(part);
        document.Header = HeaderFooter.FromPreservedSource(new HeaderFooterOriginalSource(part.PartName, "Unsupported", [part]));
        var persistence = new DocumentPersistenceWorkflow();
        persistence.TryResolveSaveTarget(path, 0, out var target).Should().BeTrue();

        var plan = DocumentSaveCompatibilityPlanner.Build(document, target);

        plan.RequiresConfirmation.Should().Be(warns);
        plan.Warnings.Any(warning => warning.Kind == DocumentSaveCompatibilityWarningKind.PreservedPackageParts)
            .Should().Be(warns);
        document.Header.HasContent.Should().BeTrue();
    }
}
