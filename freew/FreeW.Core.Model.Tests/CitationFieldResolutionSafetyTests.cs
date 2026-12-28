using FreeW.Core.Model;

namespace FreeW.Core.Model.Tests;

public class CitationFieldResolutionSafetyTests
{
    [Theory]
    [InlineData(" REF Example ")]
    [InlineData(" BIBLIOGRAPHY ")]
    public void NonCitationField_RetainsCachedResult(string instruction)
    {
        var doc = TextDocument.CreateEmpty();
        doc.Sources.Add(new Source { Tag = "Example", Author = "Doe", Year = "2024" });

        Citations.ResolveCitationField(doc, new ComplexField(instruction), "original").Should().Be("original");
    }

    [Fact]
    public void LockedCitation_RetainsCachedResult()
    {
        var doc = TextDocument.CreateEmpty();
        doc.Sources.Add(new Source { Tag = "Example", Author = "Doe", Year = "2024" });

        Citations.ResolveCitationField(doc, new ComplexField(" CITATION Example ").WithLock(true), "original")
            .Should().Be("original");
    }
}
