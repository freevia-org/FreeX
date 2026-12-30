using System.IO.Compression;
using FluentAssertions;
using FreeX.Core.Model;

namespace FreeX.Core.IO.Tests;

public sealed class XlsxThreadedCommentPartAllocationTests
{
    [Fact]
    public void NormalizeKeepsRelationshipToAllocatedPartWhenEarlierIndexIsOccupied()
    {
        var workbook = new Workbook("Book");
        var sheet = workbook.AddSheet("Sheet1");
        var address = new CellAddress(sheet.Id, 2, 1);
        using var package = XlsxPackageTestHelper.SaveWorkbook(workbook);
        XlsxWorkbookWorksheetPathMap paths;
        using (var archive = new ZipArchive(package, ZipArchiveMode.Update, leaveOpen: true))
        {
            // An unreferenced retained part reserves index 1. Save must allocate index 2.
            using (var entry = archive.CreateEntry("xl/threadedComments/threadedComment1.xml").Open())
            using (var writer = new StreamWriter(entry))
                writer.Write("<ThreadedComments/>");
            paths = XlsxWorkbookWorksheetPathMap.TryCreate(archive)!;
        }

        sheet.ThreadedComments[address] = new ThreadedComment("Review", "Author");
        XlsxWorksheetThreadedCommentMapper.Save(package, workbook, paths);
        XlsxWorksheetThreadedCommentMapper.NormalizePackageGraph(package, workbook, paths);

        package.Position = 0;
        using var result = new ZipArchive(package, ZipArchiveMode.Read, leaveOpen: true);
        result.GetEntry("xl/threadedComments/threadedComment2.xml").Should().NotBeNull();
        var comments = XlsxWorksheetThreadedCommentMapper.Read(result, paths.SheetPathsByName[sheet.Name]);
        comments.Should().ContainSingle().Which.Comment.Text.Should().Be("Review");
    }
}
