using FluentAssertions;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.Core.IO.Tests;

// Checked in Excel 365: a note whose first word is bold keeps that formatting when rows are
// inserted above it, and Excel saves the moved note with it. FreeX kept a note's formatting runs
// at the address the note was read from, so a note that rows, cells, a sort or a move had moved
// was saved as plain text.
public class NoteFormattingAfterMoveTests
{
    private sealed class Context(Workbook workbook) : ICommandContext
    {
        public Workbook Workbook { get; } = workbook;
        public Sheet GetSheet(SheetId id) => Workbook.GetSheet(id)!;
    }

    private static IReadOnlyList<CellTextRun> Runs(string first, string rest, bool italic = false) =>
    [
        new CellTextRun(first, !italic, italic ? true : null, null, null, "Tahoma", 9, null),
        new CellTextRun(rest, false, null, null, null, "Tahoma", 9, null),
    ];

    private static Workbook TwoNotes(out Sheet sheet)
    {
        var workbook = new Workbook("T");
        sheet = workbook.AddSheet("Sheet1");
        var first = new CellAddress(sheet.Id, 5, 3);
        var second = new CellAddress(sheet.Id, 6, 3);
        sheet.Comments[first] = "First note";
        sheet.CommentRuns[first] = Runs("First", " note");
        sheet.Comments[second] = "Second note";
        sheet.CommentRuns[second] = Runs("Second", " note", italic: true);
        return workbook;
    }

    public static TheoryData<string> Formats => new() { ".xlsx", ".xls", ".xlsb" };

    private static IFileAdapter Adapter(string format) => format switch
    {
        ".xls" => new LegacyXlsFileAdapter(),
        ".xlsb" => new XlsbFileAdapter(),
        _ => new XlsxFileAdapter(),
    };

    private static Workbook SaveAndLoad(Workbook workbook, string format)
    {
        using var stream = new MemoryStream();
        Adapter(format).Save(workbook, stream);
        return Adapter(format).Load(new MemoryStream(stream.ToArray()));
    }

    private static void ShouldHaveRuns(Sheet sheet, uint row, string text, string formatted, bool italic = false)
    {
        var address = new CellAddress(sheet.Id, row, 3);
        sheet.Comments[address].Should().Be(text);
        var runs = sheet.GetCommentRuns(address);
        runs.Should().NotBeNull($"the note at row {row} keeps its formatting");
        string.Concat(runs!.Where(run => italic ? run.Italic == true : run.Bold == true).Select(run => run.Text))
            .Should().Be(formatted);
    }

    [Theory]
    [MemberData(nameof(Formats))]
    public void NotesMovedByInsertedRows_AreSavedWithTheirFormatting(string format)
    {
        var workbook = TwoNotes(out var sheet);
        // One row above both: the first note moves onto the second note's old address.
        new InsertRowsCommand(sheet.Id, 2).Apply(new Context(workbook)).Success.Should().BeTrue();

        var saved = SaveAndLoad(workbook, format).Sheets[0];

        ShouldHaveRuns(saved, 6, "First note", "First");
        ShouldHaveRuns(saved, 7, "Second note", "Second", italic: true);
    }

    // The same, in a file opened in that format and saved back to it: a save that keeps what the
    // file has matched the file's notes by address, so the moved first note took the second note's
    // old entry and lost its formatting (.xlsx), and the first note stayed on in its old cell as
    // well (.xls, for a note on a cell the file has no record for).
    [Theory]
    [MemberData(nameof(Formats))]
    public void NotesMovedByInsertedRows_InAFileSavedBackToItsFormat_KeepTheirFormattingAndCells(string format)
    {
        var opened = SaveAndLoad(TwoNotes(out _), format);
        var sheet = opened.Sheets[0];
        new InsertRowsCommand(sheet.Id, 2).Apply(new Context(opened)).Success.Should().BeTrue();

        var saved = SaveAndLoad(opened, format).Sheets[0];

        saved.Comments.Keys.Select(address => address.ToA1()).Should().BeEquivalentTo(["C6", "C7"]);
        ShouldHaveRuns(saved, 6, "First note", "First");
        ShouldHaveRuns(saved, 7, "Second note", "Second", italic: true);
    }

    [Fact]
    public void NotesMovedByDeletedRows_KeepTheirFormatting_AndUndoPutsItBack()
    {
        var workbook = TwoNotes(out var sheet);
        var command = new DeleteRowsCommand(sheet.Id, 1, 2);
        command.Apply(new Context(workbook)).Success.Should().BeTrue();

        ShouldHaveRuns(sheet, 3, "First note", "First");
        ShouldHaveRuns(sheet, 4, "Second note", "Second", italic: true);

        command.Revert(new Context(workbook));
        ShouldHaveRuns(sheet, 5, "First note", "First");
        ShouldHaveRuns(sheet, 6, "Second note", "Second", italic: true);
    }

    [Fact]
    public void AnEditedNote_IsStillPlain()
    {
        var workbook = TwoNotes(out var sheet);
        new InsertRowsCommand(sheet.Id, 2).Apply(new Context(workbook)).Success.Should().BeTrue();
        var moved = new CellAddress(sheet.Id, 6, 3);
        new SetCommentCommand(sheet.Id, moved, "Rewritten").Apply(new Context(workbook)).Success.Should().BeTrue();

        sheet.GetCommentRuns(moved).Should().BeNull();
        ShouldHaveRuns(sheet, 7, "Second note", "Second", italic: true);
    }

    [Fact]
    public void TwoMovedNotesWithTheSameTextButDifferentFormatting_AreLeftPlain()
    {
        var workbook = new Workbook("T");
        var sheet = workbook.AddSheet("Sheet1");
        var first = new CellAddress(sheet.Id, 5, 3);
        var second = new CellAddress(sheet.Id, 8, 3);
        sheet.Comments[first] = sheet.Comments[second] = "Same note";
        sheet.CommentRuns[first] = Runs("Same", " note");
        sheet.CommentRuns[second] = Runs("Same", " note", italic: true);
        new InsertRowsCommand(sheet.Id, 2).Apply(new Context(workbook)).Success.Should().BeTrue();

        // Which runs went with which note is not known, so neither gets the other's formatting.
        sheet.GetCommentRuns(new CellAddress(sheet.Id, 6, 3)).Should().BeNull();
        sheet.GetCommentRuns(new CellAddress(sheet.Id, 9, 3)).Should().BeNull();
    }
}
