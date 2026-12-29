using System.IO.Compression;
using System.Xml.Linq;
using FreeX.Core.Commands;
using FreeX.Core.IO;
using FreeX.Core.Model;
using FluentAssertions;

namespace FreeX.Integration.Tests;

/// <summary>
/// Excel stores a threaded comment twice: in the threadedComments part and as a legacy note "shim"
/// in the comments part, which Excel needs to show the thread. With a note on A4 and a thread on A5,
/// inserting a row above moved the note onto A5, the shim's old address. The comments part then
/// gave the note the thread's identity and dropped the shim, so Excel no longer showed the thread.
/// </summary>
public sealed class ThreadedCommentNextToANoteSurvivesInsertTests
{
    private static readonly XNamespace Main = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";

    [Fact]
    public void RowInsertedAbove_KeepsTheThreadsShimAndTheNoteApart()
    {
        var source = new Workbook("test");
        var sourceSheet = source.AddSheet("Notes");
        sourceSheet.Comments[new CellAddress(sourceSheet.Id, 4, 1)] = "plain note";
        sourceSheet.ThreadedComments[new CellAddress(sourceSheet.Id, 5, 1)] = new ThreadedComment("threaded on five", "Quinn");

        var adapter = new XlsxFileAdapter();
        using var original = new MemoryStream();
        adapter.Save(source, original);
        original.Position = 0;
        var workbook = adapter.Load(original);
        var sheet = workbook.Sheets[0];

        new InsertRowsCommand(sheet.Id, beforeRow: 3, count: 1).Apply(new TestCommandContext(workbook)).Success.Should().BeTrue();

        using var saved = new MemoryStream();
        adapter.Save(workbook, saved);
        saved.Position = 0;
        using (var zip = new ZipArchive(saved, ZipArchiveMode.Read, leaveOpen: true))
        {
            var commentsPath = zip.Entries.Single(e => e.FullName.StartsWith("xl/comments", StringComparison.Ordinal)).FullName;
            using var stream = zip.GetEntry(commentsPath)!.Open();
            var comments = XDocument.Load(stream);
            var authors = comments.Root!.Element(Main + "authors")!.Elements(Main + "author").Select(a => a.Value).ToList();
            var entries = comments.Descendants(Main + "comment")
                .ToDictionary(c => (string)c.Attribute("ref")!, c => (Author: authors[(int)c.Attribute("authorId")!], Text: string.Concat(c.Descendants(Main + "t").Select(t => t.Value))));

            entries.Keys.Should().BeEquivalentTo(["A5", "A6"]);
            entries["A5"].Text.Should().Contain("plain note");
            entries["A6"].Author.Should().StartWith("tc=", "A6 must hold the thread's legacy shim");
        }

        saved.Position = 0;
        var reloaded = new XlsxFileAdapter().Load(saved).Sheets[0];
        reloaded.Comments.Should().ContainKey(new CellAddress(reloaded.Id, 5, 1)).WhoseValue.Should().Be("plain note");
        reloaded.ThreadedComments.Should().ContainKey(new CellAddress(reloaded.Id, 6, 1));
    }
}
