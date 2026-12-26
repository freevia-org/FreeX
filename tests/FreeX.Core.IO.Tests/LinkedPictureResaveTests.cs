using FluentAssertions;
using FreeX.Core.IO;
using FreeX.Core.Model;

namespace FreeX.Core.IO.Tests;

public sealed class LinkedPictureResaveTests
{
    [Fact]
    public void RenamedAndRefreshedLoadedLinkedPicture_ReplacesItsOriginalAnchor()
    {
        var workbook = new Workbook("Book");
        var sheet = workbook.AddSheet("Sheet1");
        var source = new CellAddress(sheet.Id, 1, 1);
        sheet.SetCell(source, new NumberValue(10));
        sheet.Pictures.Add(new PictureModel
        {
            Name = "Original", Kind = PictureKind.CellRangeSnapshot, Anchor = new(sheet.Id, 3, 3),
            Width = 100, Height = 40, SourceRowCount = 1, SourceColumnCount = 1,
            IsLinkedToSourceRange = true, LinkedSourceRange = new GridRange(source, source),
            Cells = { new PictureCellSnapshot(0, 0, "10", new CellStyle { Bold = true }, true) }
        });

        var adapter = new XlsxFileAdapter();
        using var first = new MemoryStream();
        adapter.Save(workbook, first);
        first.Position = 0;
        var loaded = adapter.Load(first);
        var picture = loaded.GetSheetAt(0).Pictures.Single();
        picture.Name = "Renamed";
        picture.Cells[0] = picture.Cells[0] with { Text = "20" };

        using var second = new MemoryStream();
        adapter.Save(loaded, second);
        second.Position = 0;
        var survivor = new XlsxFileAdapter().Load(second).GetSheetAt(0).Pictures.Should().ContainSingle().Subject;
        survivor.Name.Should().Be("Renamed");
        survivor.Cells.Single().Text.Should().Be("20");
    }

    [Fact]
    public void LoadedLinkedPicture_ResavesRefreshedSnapshot()
    {
        var workbook = new Workbook("Book");
        var sheet = workbook.AddSheet("Sheet1");
        var source = new CellAddress(sheet.Id, 1, 1);
        sheet.SetCell(source, new NumberValue(10));
        sheet.Pictures.Add(new PictureModel
        {
            Name = "Linked picture", Kind = PictureKind.CellRangeSnapshot, Anchor = new(sheet.Id, 3, 3),
            Width = 100, Height = 40, SourceRowCount = 1, SourceColumnCount = 1,
            IsLinkedToSourceRange = true, LinkedSourceRange = new GridRange(source, source),
            Cells = { new PictureCellSnapshot(0, 0, "10", new CellStyle { Bold = true }, true) }
        });

        var adapter = new XlsxFileAdapter();
        using var first = new MemoryStream();
        adapter.Save(workbook, first);
        first.Position = 0;
        var loaded = adapter.Load(first);
        var loadedSheet = loaded.GetSheetAt(0);
        loadedSheet.SetCell(new(loadedSheet.Id, 1, 1), new NumberValue(20));
        var picture = loadedSheet.Pictures.Single();
        picture.Cells[0].Style!.Bold = false;
        picture.Cells[0] = picture.Cells[0] with { Text = "20", ConditionalIcon = new("3Arrows", 2, 3, true) };

        using var second = new MemoryStream();
        adapter.Save(loaded, second);
        second.Position = 0;
        var reloaded = new XlsxFileAdapter().Load(second).GetSheetAt(0).Pictures.Single();
        reloaded.IsLinkedToSourceRange.Should().BeTrue();
        reloaded.Cells.Single().Text.Should().Be("20");
        reloaded.Cells.Single().Style!.Bold.Should().BeFalse();
        reloaded.Cells.Single().ConditionalIcon.Should().Be(picture.Cells[0].ConditionalIcon);

        // The same live workbook can be saved again after undoing the edit.
        // Its source baseline must now describe the second package.
        loadedSheet.SetCell(new(loadedSheet.Id, 1, 1), new NumberValue(10));
        picture.Cells[0] = picture.Cells[0] with { Text = "10", ConditionalIcon = null };
        using var third = new MemoryStream();
        adapter.Save(loaded, third);
        third.Position = 0;
        var restored = new XlsxFileAdapter().Load(third).GetSheetAt(0).Pictures.Single();
        restored.Cells.Single().Text.Should().Be("10");
        restored.Cells.Single().ConditionalIcon.Should().BeNull();
    }
}
