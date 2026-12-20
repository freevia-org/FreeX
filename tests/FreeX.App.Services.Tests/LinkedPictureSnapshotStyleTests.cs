using FluentAssertions;
using FreeX.Core.Commands;
using FreeX.Core.IO;
using FreeX.Core.Model;

namespace FreeX.App.Services.Tests;

public sealed class LinkedPictureSnapshotStyleTests
{
    [Fact]
    public void LinkedPictureRefresh_ReadsSpillMembersAndInheritedFormatting()
    {
        var workbook = new Workbook("Book");
        var sheet = workbook.AddSheet("Sheet1");
        var session = new WorkbookSessionFactory().Create(
            new StartupWorkbookLoadResult(workbook, "Book.fxl", "Opened .fxl.", IsFallback: false),
            viewportHeight: 240, viewportWidth: 320);
        using (session)
        {
            var a1 = new CellAddress(sheet.Id, 1, 1);
            var b1 = new CellAddress(sheet.Id, 1, 2);
            var a2 = new CellAddress(sheet.Id, 2, 1);
            var destination = new CellAddress(sheet.Id, 5, 4);
            sheet.RowStyles[2] = workbook.RegisterStyle(new CellStyle { NumberFormat = "0%", Bold = true });
            session.SelectCell(a1);
            session.CommitCellText("=SEQUENCE(2)").Success.Should().BeTrue();
            sheet.GetValue(a2).Should().Be(new NumberValue(2));
            session.SelectRange(new GridRange(a1, new CellAddress(sheet.Id, 2, 2)));
            var copied = session.CopySelectedRangeText();
            session.SelectCell(destination);
            session.PastePictureFromClipboardAtActiveCell(copied, linkedPicture: true).Success.Should().BeTrue();

            session.SelectCell(b1);
            session.CommitCellText("refresh").Success.Should().BeTrue();
            var member = sheet.Pictures.Single().Cells.Single(cell => cell.RowOffset == 1 && cell.ColumnOffset == 0);
            member.Text.Should().Be("200%");
            member.IsNumericOrDate.Should().BeTrue();
            member.Style!.Bold.Should().BeTrue();
            member.Style.NumberFormat.Should().Be("0%");
        }
    }
    [Fact]
    public void LinkedPictureRefresh_WhenSpillAnchorIsOutsideSourceRange_TracksRecalculationAndShrink()
    {
        var workbook = new Workbook("Book");
        var sheet = workbook.AddSheet("Sheet1");
        using var session = new WorkbookSessionFactory().Create(
            new StartupWorkbookLoadResult(workbook, "Book.fxl", "Opened .fxl.", IsFallback: false),
            viewportHeight: 240, viewportWidth: 320);
        var input = new CellAddress(sheet.Id, 1, 1);
        var anchor = new CellAddress(sheet.Id, 2, 1);
        var member = new CellAddress(sheet.Id, 3, 1);
        session.SelectCell(input);
        session.CommitCellText("3").Success.Should().BeTrue();
        session.SelectCell(anchor);
        session.CommitCellText("=SEQUENCE(A1)").Success.Should().BeTrue();
        session.SelectCell(member);
        var copied = session.CopySelectedRangeText();
        session.SelectCell(new CellAddress(sheet.Id, 5, 4));
        session.PastePictureFromClipboardAtActiveCell(copied, linkedPicture: true).Success.Should().BeTrue();

        session.SelectCell(input);
        session.CommitCellText("4").Success.Should().BeTrue();
        sheet.Pictures.Single().Cells.Single().Text.Should().Be("2");
        // Change the starting value as well, so the member's value changes without editing it.
        session.SelectCell(anchor);
        session.CommitCellText("=SEQUENCE(A1,1,10)").Success.Should().BeTrue();
        sheet.Pictures.Single().Cells.Single().Text.Should().Be("11");
        session.SelectCell(input);
        session.CommitCellText("1").Success.Should().BeTrue();
        sheet.Pictures.Single().Cells.Single().Text.Should().BeEmpty();

        session.CommitCellText("3").Success.Should().BeTrue();
        sheet.Pictures.Single().Cells.Single().Text.Should().Be("11");
        session.SelectCell(anchor);
        session.CommitCellText("5").Success.Should().BeTrue();
        sheet.Pictures.Single().Cells.Single().Text.Should().BeEmpty();
    }

    [Fact]
    public void LinkedPictureRefresh_TracksConditionalStylesAndRuleHistory()
    {
        var workbook = new Workbook("Book");
        var sheet = workbook.AddSheet("Sheet1");
        using var session = new WorkbookSessionFactory().Create(
            new StartupWorkbookLoadResult(workbook, "Book.fxl", "Opened .fxl.", IsFallback: false),
            viewportHeight: 240, viewportWidth: 320);
        var source = new CellAddress(sheet.Id, 1, 1);
        var range = new GridRange(source, source);
        session.SelectCell(source);
        session.CommitCellText("-150").Success.Should().BeTrue();
        var copied = session.CopySelectedRangeText();
        session.SelectCell(new CellAddress(sheet.Id, 5, 4));
        session.PastePictureFromClipboardAtActiveCell(copied, linkedPicture: true).Success.Should().BeTrue();

        var rule = new ConditionalFormat
        {
            RuleType = CfRuleType.CellValue,
            Operator = CfOperator.LessThan,
            Value1 = "0",
            AppliesTo = range,
            FormatIfTrue = new CellStyle { Bold = true, NumberFormat = "0.00" }
        };
        session.ExecuteCommandPreservingSelection(new ApplyConditionalFormatCommand(sheet.Id, rule)).Success.Should().BeTrue();
        var picture = sheet.Pictures.Single();
        picture.Cells.Single().Text.Should().Be("-150.00");
        picture.Cells.Single().Style!.Bold.Should().BeTrue();

        session.UndoLastEdit().Success.Should().BeTrue();
        picture.Cells.Single().Text.Should().Be("-150");
        session.RedoLastEdit().Success.Should().BeTrue();
        picture.Cells.Single().Text.Should().Be("-150.00");

        session.SelectCell(source);
        session.CommitCellText("150").Success.Should().BeTrue();
        picture.Cells.Single().Text.Should().Be("150");
        session.CommitCellText("-2").Success.Should().BeTrue();
        picture.Cells.Single().Text.Should().Be("-2.00");
        session.ExecuteCommandPreservingSelection(new ClearConditionalFormatsCommand(sheet.Id, range)).Success.Should().BeTrue();
        picture.Cells.Single().Text.Should().Be("-2");
        session.UndoLastEdit().Success.Should().BeTrue();
        picture.Cells.Single().Text.Should().Be("-2.00");
    }

    [Fact]
    public void LinkedPictureRefresh_TracksDataBarsAndIcons()
    {
        var workbook = new Workbook("Book");
        var sheet = workbook.AddSheet("Sheet1");
        using var session = new WorkbookSessionFactory().Create(
            new StartupWorkbookLoadResult(workbook, "Book.fxl", "Opened .fxl.", IsFallback: false),
            viewportHeight: 240, viewportWidth: 320);
        var a1 = new CellAddress(sheet.Id, 1, 1);
        var a2 = new CellAddress(sheet.Id, 2, 1);
        var b1 = new CellAddress(sheet.Id, 1, 2);
        var b2 = new CellAddress(sheet.Id, 2, 2);
        foreach (var address in new[] { a1, b1, a2, b2 })
        {
            session.SelectCell(address);
            session.CommitCellText(address.Row == 1 ? "0" : "100").Success.Should().BeTrue();
        }
        sheet.ConditionalFormats.Add(new ConditionalFormat
        {
            AppliesTo = new GridRange(a1, a2), RuleType = CfRuleType.DataBar, DataBarShowValue = false
        });
        sheet.ConditionalFormats.Add(new ConditionalFormat
        {
            AppliesTo = new GridRange(b1, b2), RuleType = CfRuleType.IconSet, IconSetStyle = "3TrafficLights1"
        });
        session.SelectRange(new GridRange(a1, b2));
        var copied = session.CopySelectedRangeText();
        session.SelectCell(new CellAddress(sheet.Id, 5, 4));
        session.PastePictureFromClipboardAtActiveCell(copied, linkedPicture: true).Success.Should().BeTrue();
        var picture = sheet.Pictures.Single();
        picture.Cells.Single(c => c.RowOffset == 1 && c.ColumnOffset == 0).ConditionalDataBar
            .Should().Match<ConditionalFormatDataBar?>(bar => bar.HasValue && !bar.Value.ShowValue);
        picture.Cells.Single(c => c.RowOffset == 1 && c.ColumnOffset == 1).ConditionalIcon.Should().NotBeNull();

        session.SelectCell(a2);
        session.CommitCellText("50").Success.Should().BeTrue();
        picture.Cells.Single(c => c.RowOffset == 1 && c.ColumnOffset == 0).ConditionalDataBar.Should().NotBeNull();
        picture.Cells.Single(c => c.RowOffset == 1 && c.ColumnOffset == 1).ConditionalIcon.Should().NotBeNull();
    }

    [Fact]
    public void ReopenedLinkedPicture_RefreshAndSaveRetainTheNewValue()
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
            Cells = { new PictureCellSnapshot(0, 0, "10", IsNumericOrDate: true) }
        });
        var adapter = new XlsxFileAdapter();
        using var first = new MemoryStream();
        adapter.Save(workbook, first);
        first.Position = 0;
        var loaded = adapter.Load(first);
        var loadedSheet = loaded.GetSheetAt(0);
        using var session = new WorkbookSessionFactory().Create(
            new StartupWorkbookLoadResult(loaded, "Book.xlsx", "Opened .xlsx.", IsFallback: false),
            viewportHeight: 240, viewportWidth: 320);
        session.SelectCell(new(loadedSheet.Id, 1, 1));
        session.CommitCellText("20").Success.Should().BeTrue();
        loadedSheet.Pictures.Single().Cells.Single().Text.Should().Be("20");

        using var saved = new MemoryStream();
        adapter.Save(loaded, saved);
        saved.Position = 0;
        var picture = new XlsxFileAdapter().Load(saved).GetSheetAt(0).Pictures.Single();
        picture.IsLinkedToSourceRange.Should().BeTrue();
        picture.Cells.Single().Text.Should().Be("20");
    }

}
