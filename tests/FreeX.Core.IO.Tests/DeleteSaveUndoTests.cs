using System.IO.Compression;
using System.Reflection;
using FluentAssertions;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.Core.IO.Tests;

/// <summary>
/// Deleting a picture, shape or text box, saving, undoing and saving again lost the object: the
/// first save became the package objects loaded from the file are kept from, and the object that
/// undo brought back still counted on it. A group whose members were all deleted also came back on
/// reopen, because the group's anchor is kept by the group's own name.
/// </summary>
public sealed class DeleteSaveUndoTests
{
    // Excel's group of a rectangle, an oval (or a picture) and a level connector, at D6:F8.
    private static Workbook LoadGroup(bool withPicture) =>
        (Workbook)typeof(ExcelMadeShapeGroupSaveTests)
            .GetMethod("Load", BindingFlags.NonPublic | BindingFlags.Static)!
            .Invoke(null, [withPicture])!;

    private static (Workbook Workbook, string Drawing) SaveAndReopen(Workbook workbook)
    {
        using var saved = new MemoryStream();
        new XlsxFileAdapter().Save(workbook, saved);
        saved.Position = 0;
        string drawing;
        using (var archive = new ZipArchive(saved, ZipArchiveMode.Read, leaveOpen: true))
        {
            var entry = archive.Entries.FirstOrDefault(e => e.FullName.StartsWith("xl/drawings/drawing", StringComparison.Ordinal) && e.FullName.EndsWith(".xml", StringComparison.Ordinal));
            drawing = entry is null ? "" : new StreamReader(entry.Open()).ReadToEnd();
        }

        saved.Position = 0;
        return (new XlsxFileAdapter().Load(saved), drawing);
    }

    private static string[] Names(Workbook workbook) =>
        [.. workbook.GetSheetAt(0).DrawingShapes.Select(shape => shape.Name!), .. workbook.GetSheetAt(0).Pictures.Select(picture => picture.Name!)];

    private static List<DeleteDrawingObjectCommand> DeleteEach(Sheet sheet) =>
    [
        .. sheet.DrawingShapes.Select(shape => new DeleteDrawingObjectCommand(sheet.Id, SelectionPaneObjectKind.Shape, shape.Id)),
        .. sheet.Pictures.Select(picture => new DeleteDrawingObjectCommand(sheet.Id, SelectionPaneObjectKind.Picture, picture.Id)),
    ];

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void DeletingEveryGroupMember_LeavesNoGroup_AndUndoAfterASave_BringsThemAllBack(bool withPicture)
    {
        var workbook = LoadGroup(withPicture);
        var sheet = workbook.GetSheetAt(0);
        var names = Names(workbook);
        var context = new TestCommandContext(workbook);
        var deletes = DeleteEach(sheet);
        deletes.ForEach(delete => delete.Apply(context).Success.Should().BeTrue());

        var (reopened, drawing) = SaveAndReopen(workbook);
        Names(reopened).Should().BeEmpty();
        drawing.Should().NotContain("grpSp");

        Enumerable.Reverse(deletes).ToList().ForEach(delete => delete.Revert(context));
        Names(SaveAndReopen(workbook).Workbook).Should().BeEquivalentTo(names);
    }

    [Fact]
    public void DeletingOneGroupMember_TakesOnlyItOutOfTheGroup()
    {
        var workbook = LoadGroup(withPicture: false);
        var sheet = workbook.GetSheetAt(0);
        var oval = sheet.DrawingShapes.Single(shape => shape.Name == "Oval 3");
        new DeleteDrawingObjectCommand(sheet.Id, SelectionPaneObjectKind.Shape, oval.Id)
            .Apply(new TestCommandContext(workbook)).Success.Should().BeTrue();

        var (reopened, drawing) = SaveAndReopen(workbook);
        Names(reopened).Should().BeEquivalentTo(["Rectangle 2", "Connector 5"]);
        drawing.Should().Contain("grpSp");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void DeletingTheRowsUnderTheGroup_ThenSavingAndUndoing_BringsItsMembersBack(bool withPicture)
    {
        var workbook = LoadGroup(withPicture);
        var sheet = workbook.GetSheetAt(0);
        var names = Names(workbook);
        var context = new TestCommandContext(workbook);
        var delete = new DeleteRowsCommand(sheet.Id, 6, 3);
        delete.Apply(context).Success.Should().BeTrue();
        Names(SaveAndReopen(workbook).Workbook).Should().BeEmpty();

        delete.Revert(context);
        Names(SaveAndReopen(workbook).Workbook).Should().BeEquivalentTo(names);
    }

    [Fact]
    public void UndoingADeleteWithNoSaveBetween_StillKeepsTheObjectFromTheFile()
    {
        var workbook = LoadGroup(withPicture: false);
        var sheet = workbook.GetSheetAt(0);
        var context = new TestCommandContext(workbook);
        var deletes = DeleteEach(sheet);
        deletes.ForEach(delete => delete.Apply(context));
        Enumerable.Reverse(deletes).ToList().ForEach(delete => delete.Revert(context));

        sheet.DrawingShapes.Should().OnlyContain(shape => shape.IsSourceLoaded);
        SaveAndReopen(workbook).Drawing.Should().Contain("grpSp", "the untouched group is kept as Excel wrote it");
    }
}
