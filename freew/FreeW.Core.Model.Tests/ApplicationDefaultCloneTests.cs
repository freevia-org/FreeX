namespace FreeW.Core.Model.Tests;

public sealed class ApplicationDefaultCloneTests
{
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void CompareRetainsTheRevisedDocumentsApplicationDefaults(bool lineDefaults, bool runDefaults)
    {
        var original = Document(!lineDefaults, !runDefaults);
        var revised = Document(lineDefaults, runDefaults);

        var result = DocumentCompare.Compare(original, revised, "Reviewer", "2026-01-01T00:00:00Z");

        AssertDefaults(result, lineDefaults, runDefaults);
        AssertDefaults(original, !lineDefaults, !runDefaults);
        AssertDefaults(revised, lineDefaults, runDefaults);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void CombineRetainsTheSecondReviewersShellPolicy(bool lineDefaults, bool runDefaults)
    {
        var original = Document(!lineDefaults, !runDefaults);
        var first = Document(lineDefaults, runDefaults);
        var second = Document(!lineDefaults, !runDefaults);

        var result = DocumentCombine.Combine(original, first, "Reviewer A", second, "Reviewer B", "2026-01-01T00:00:00Z");

        AssertDefaults(result, !lineDefaults, !runDefaults);
        AssertDefaults(first, lineDefaults, runDefaults);
        AssertDefaults(second, !lineDefaults, !runDefaults);
    }

    private static TextDocument Document(bool lineDefaults, bool runDefaults)
    {
        var document = TextDocument.CreateEmpty();
        document.Blocks.Clear();
        document.Blocks.Add(new Paragraph("Shared text"));
        document.UseWordApplicationDefaultLineSpacing = lineDefaults;
        document.UseWordApplicationDefaultRunFormatting = runDefaults;
        return document;
    }

    private static void AssertDefaults(TextDocument document, bool lineDefaults, bool runDefaults)
    {
        document.UseWordApplicationDefaultLineSpacing.Should().Be(lineDefaults);
        document.UseWordApplicationDefaultRunFormatting.Should().Be(runDefaults);
    }
}
