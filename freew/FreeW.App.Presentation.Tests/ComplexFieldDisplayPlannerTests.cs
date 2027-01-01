using FreeW.App.Presentation.DocumentView;
using FreeW.Core.Model;

namespace FreeW.App.Presentation.Tests;

public sealed class ComplexFieldDisplayPlannerTests
{
    [Theory]
    [InlineData("PAGE", RunFieldKind.PageNumber)]
    [InlineData("DATE", RunFieldKind.Date)]
    [InlineData("TIME", RunFieldKind.Time)]
    [InlineData("FILENAME", RunFieldKind.FileName)]
    [InlineData("AUTHOR", RunFieldKind.Author)]
    [InlineData("NUMPAGES", RunFieldKind.NumPages)]
    [InlineData("TITLE", RunFieldKind.Title)]
    [InlineData("SUBJECT", RunFieldKind.Subject)]
    [InlineData("KEYWORDS", RunFieldKind.Keywords)]
    [InlineData("COMMENTS", RunFieldKind.DocComments)]
    public void ResolveLiveKind_UsesOneSharedKeywordMap(string keyword, RunFieldKind expected)
    {
        ComplexFieldDisplayPlanner.ResolveLiveKind(keyword).Should().Be(expected);
    }

    [Theory]
    [InlineData(" SECTION ", 2, 7, "2")]
    [InlineData(" SECTION \\* ROMAN ", 4, 7, "IV")]
    [InlineData(" SECTIONPAGES ", 2, 7, "7")]
    [InlineData(" SECTIONPAGES \\* alphabetic ", 2, 27, "aa")]
    public void ResolvePageSectionField_UsesPagedContextAndNumericPicture(
        string instruction,
        int sectionOrdinal,
        int sectionPageCount,
        string expected)
    {
        ComplexFieldDisplayPlanner.ResolvePageSectionField(
                new ComplexField(instruction),
                "stale",
                sectionOrdinal,
                sectionPageCount)
            .Should().Be(expected);
    }

    [Fact]
    public void ResolvePageSectionField_WithoutMatchingContextKeepsCachedResult()
    {
        ComplexFieldDisplayPlanner.ResolvePageSectionField(
                new ComplexField(" SECTIONPAGES "),
                "cached",
                sectionOrdinal: 0,
                sectionPageCount: 0)
            .Should().Be("cached");
    }

    [Theory]
    [InlineData(" SECTION ")]
    [InlineData(" SECTIONPAGES \\* ROMAN ")]
    public void ResolvePageSectionField_LockedFieldKeepsCachedResult(string instruction)
    {
        ComplexFieldDisplayPlanner.ResolvePageSectionField(
                new ComplexField(instruction).WithLock(true),
                "cached",
                sectionOrdinal: 3,
                sectionPageCount: 8)
            .Should().Be("cached");
    }

    [Theory]
    [InlineData(" DATE \\@ \"dddd, MMMM d, yyyy 'at' h:mm AM/PM\" ", "Saturday, July 25, 2026 at 4:05 PM")]
    [InlineData(" TIME \\@ \"HH:mm:ss\" ", "16:05:09")]
    public void ApplyTemporalPicture_UsesAuthoredWordPicture(string instruction, string expected)
    {
        var value = new DateTime(2026, 7, 25, 16, 5, 9);

        ComplexFieldDisplayPlanner.ApplyTemporalPicture(
                new ComplexField(instruction),
                value,
                languageTag: "en-US",
                System.Globalization.CultureInfo.InvariantCulture,
                fallback: "stale")
            .Should().Be(expected);
    }

    [Theory]
    [InlineData(" DATE ")]
    [InlineData(" TIME \\@ \"broken token\" ")]
    [InlineData(" AUTHOR \\@ \"yyyy\" ")]
    public void ApplyTemporalPicture_MissingMalformedOrNonTemporalInstructionKeepsFallback(string instruction)
    {
        ComplexFieldDisplayPlanner.ApplyTemporalPicture(
                new ComplexField(instruction),
                new DateTime(2026, 7, 25),
                languageTag: null,
                System.Globalization.CultureInfo.InvariantCulture,
                fallback: "last result")
            .Should().Be("last result");
    }

    [Fact]
    public void ApplyTemporalPicture_UsesRunLanguageForNames()
    {
        ComplexFieldDisplayPlanner.ApplyTemporalPicture(
                new ComplexField(" DATE \\@ \"dddd, d. MMMM yyyy\" "),
                new DateTime(2026, 8, 6),
                languageTag: "de-DE",
                System.Globalization.CultureInfo.InvariantCulture,
                fallback: "stale")
            .Should().Be("Donnerstag, 6. August 2026");
    }

    [Fact]
    public void Build_UsesWordFieldCodeShape_AndKeepsCodePresentationSeparateFromResult()
    {
        var document = TextDocument.CreateEmpty();
        var field = new ComplexField(" TITLE ", ShowCode: true);

        var plan = ComplexFieldDisplayPlanner.Build(field, "Current title", document);

        plan.Text.Should().Be("{ TITLE }");
        plan.IsFieldCode.Should().BeTrue();
        plan.SuppressedResult.Should().BeFalse();
    }

    [Fact]
    public void Build_KeepsBibliographyCacheVisibleWhenGeneratedRegionFollows()
    {
        var document = TextDocument.CreateEmpty();
        document.Blocks.Clear();
        document.Blocks.Add(new Paragraph("References") { StyleId = Citations.HeadingStyleId });
        var field = new ComplexField(" BIBLIOGRAPHY \\l 1033 ");

        var plan = ComplexFieldDisplayPlanner.Build(field, "Stale cache", document);

        plan.Text.Should().Be("Stale cache");
        plan.SuppressedResult.Should().BeFalse();
        plan.IsFieldCode.Should().BeFalse();
    }
}
