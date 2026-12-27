using FluentAssertions;

namespace Free.Shared.Pdf.Tests;

public sealed class PdfOutlineObjectsTests
{
    [Fact]
    public void Build_LinksHierarchyAndConvertsTopLeftCoordinates()
    {
        var objects = PdfOutlineObjects.Build(10,
        [
            new("Chapter", 0) { Level = 1, X = 12, Y = 30 },
            new("Section", 1) { Level = 2, X = 15, Y = 40 },
            new("Detail", 1) { Level = 3 },
            new("Next", 1) { Level = 1 },
            new("Invalid", 9)
        ], [20, 21], [800, 600]);

        objects.Should().HaveCount(5);
        objects[0].Should().Contain("/First 11 0 R /Last 14 0 R /Count 4");
        objects[1].Should().Contain("/Parent 10 0 R /Next 14 0 R")
            .And.Contain("/First 12 0 R /Last 12 0 R /Count 2")
            .And.Contain("/Dest [20 0 R /XYZ 12 770 null]");
        objects[2].Should().Contain("/Parent 11 0 R").And.Contain("/Dest [21 0 R /XYZ 15 560 null]");
        objects[3].Should().Contain("/Parent 12 0 R");
        objects[4].Should().Contain("/Parent 10 0 R /Prev 11 0 R");
    }
}
