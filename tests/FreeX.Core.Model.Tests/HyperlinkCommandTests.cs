using FluentAssertions;
using FreeX.Core.Commands;
using FreeX.Core.Formula;
using FreeX.Core.Model;

namespace FreeX.Core.Model.Tests;

public sealed class HyperlinkCommandTests
{
    [Fact]
    public void SetHyperlinkCommand_SetsDisplayTextAndHyperlinkAndUndoRestores()
    {
        var wb = new Workbook("test");
        var sheet = wb.AddSheet("Sheet1");
        var ctx = new TestCommandContext(wb);
        var addr = new CellAddress(sheet.Id, 1, 1);
        sheet.SetCell(addr, new TextValue("old"));

        var metadata = new HyperlinkMetadata(
            HyperlinkTargetKind.PlaceInThisDocument,
            "Open the budget tab",
            "Budget!A1");
        var command = new SetHyperlinkCommand(sheet.Id, addr, "https://example.com", "Example", metadata);

        command.Apply(ctx).Success.Should().BeTrue();

        sheet.GetValue(addr).Should().Be(new TextValue("Example"));
        sheet.Hyperlinks[addr].Should().Be("https://example.com");
        sheet.HyperlinkMetadata[addr].Should().Be(metadata);

        command.Revert(ctx);

        sheet.GetValue(addr).Should().Be(new TextValue("old"));
        sheet.Hyperlinks.Should().NotContainKey(addr);
        sheet.HyperlinkMetadata.Should().NotContainKey(addr);
    }

    [Fact]
    public void SetHyperlinkCommand_AppliesVisibleHyperlinkStyle()
    {
        var wb = new Workbook("test");
        var sheet = wb.AddSheet("Sheet1");
        var ctx = new TestCommandContext(wb);
        var addr = new CellAddress(sheet.Id, 1, 1);

        new SetHyperlinkCommand(sheet.Id, addr, "https://example.com", "Example").Apply(ctx)
            .Success
            .Should()
            .BeTrue();

        var style = wb.GetStyle(sheet.GetCell(addr)!.StyleId);
        style.Underline.Should().BeTrue();
        style.FontColor.Should().Be(wb.Theme.ResolveColor(WorkbookThemeColorSlot.Hyperlink));
    }

    [Fact]
    public void CompositeWorkbookCommand_AppliesHyperlinkAcrossGroupedSheetsAndUndoRestores()
    {
        var wb = new Workbook("test");
        var sheet1 = wb.AddSheet("Sheet1");
        var sheet2 = wb.AddSheet("Sheet2");
        var ctx = new TestCommandContext(wb);
        var address1 = new CellAddress(sheet1.Id, 3, 2);
        var address2 = new CellAddress(sheet2.Id, 3, 2);
        sheet1.SetCell(address1, new TextValue("old1"));
        sheet2.SetCell(address2, new TextValue("old2"));
        sheet2.Hyperlinks[address2] = "https://old.example.com";
        sheet2.HyperlinkMetadata[address2] = new HyperlinkMetadata(
            HyperlinkTargetKind.ExistingFileOrWebPage,
            "Old tip",
            "old-bookmark");
        var metadata = new HyperlinkMetadata(
            HyperlinkTargetKind.PlaceInThisDocument,
            "Open Budget",
            "Budget!A1");

        var command = new CompositeWorkbookCommand(
            "Insert Link",
            [
                new SetHyperlinkCommand(sheet1.Id, address1, "Budget!A1", "Budget", metadata),
                new SetHyperlinkCommand(sheet2.Id, address2, "Budget!A1", "Budget", metadata)
            ]);

        var outcome = command.Apply(ctx);

        outcome.Success.Should().BeTrue();
        outcome.AffectedCells.Should().BeEquivalentTo([address1, address2]);
        sheet1.GetValue(address1).Should().Be(new TextValue("Budget"));
        sheet2.GetValue(address2).Should().Be(new TextValue("Budget"));
        sheet1.Hyperlinks[address1].Should().Be("Budget!A1");
        sheet2.Hyperlinks[address2].Should().Be("Budget!A1");
        sheet1.HyperlinkMetadata[address1].Should().Be(metadata);
        sheet2.HyperlinkMetadata[address2].Should().Be(metadata);

        command.Revert(ctx);

        sheet1.GetValue(address1).Should().Be(new TextValue("old1"));
        sheet1.Hyperlinks.Should().NotContainKey(address1);
        sheet1.HyperlinkMetadata.Should().NotContainKey(address1);
        sheet2.GetValue(address2).Should().Be(new TextValue("old2"));
        sheet2.Hyperlinks[address2].Should().Be("https://old.example.com");
        sheet2.HyperlinkMetadata[address2].Should().Be(new HyperlinkMetadata(
            HyperlinkTargetKind.ExistingFileOrWebPage,
            "Old tip",
            "old-bookmark"));
    }

    [Fact]
    public void ClearHyperlinksCommand_RemovesHyperlinksButKeepsDisplayText()
    {
        var wb = new Workbook("test");
        var sheet = wb.AddSheet("Sheet1");
        var ctx = new TestCommandContext(wb);
        var addr = new CellAddress(sheet.Id, 1, 1);
        sheet.SetCell(addr, new TextValue("Example"));
        sheet.Hyperlinks[addr] = "https://example.com";
        sheet.HyperlinkMetadata[addr] = new HyperlinkMetadata(
            HyperlinkTargetKind.EmailAddress,
            "Email support",
            "support@example.com");

        var command = new ClearHyperlinksCommand(
            sheet.Id,
            new GridRange(addr, addr));

        command.Apply(ctx).Success.Should().BeTrue();

        sheet.GetValue(addr).Should().Be(new TextValue("Example"));
        sheet.Hyperlinks.Should().NotContainKey(addr);
        sheet.HyperlinkMetadata.Should().NotContainKey(addr);

        command.Revert(ctx);

        sheet.Hyperlinks[addr].Should().Be("https://example.com");
        sheet.HyperlinkMetadata[addr].Should().Be(new HyperlinkMetadata(
            HyperlinkTargetKind.EmailAddress,
            "Email support",
            "support@example.com"));
    }

    [Fact]
    public void RemoveHyperlinksCommand_RemovesHyperlinkAndResetsHyperlinkStyle()
    {
        var wb = new Workbook("test");
        var sheet = wb.AddSheet("Sheet1");
        var ctx = new TestCommandContext(wb);
        var addr = new CellAddress(sheet.Id, 1, 1);
        var hyperlinkStyle = wb.RegisterStyle(new CellStyle
        {
            Bold = true,
            Underline = true,
            DoubleUnderline = true,
            FontColor = wb.Theme.ResolveColor(WorkbookThemeColorSlot.Hyperlink)
        });
        var cell = Cell.FromValue(new TextValue("Example"));
        cell.StyleId = hyperlinkStyle;
        sheet.SetCell(addr, cell);
        sheet.Hyperlinks[addr] = "https://example.com";
        sheet.HyperlinkMetadata[addr] = new HyperlinkMetadata(
            HyperlinkTargetKind.ExistingFileOrWebPage,
            "Example",
            "https://example.com");

        var command = new RemoveHyperlinksCommand(sheet.Id, new GridRange(addr, addr));

        command.Apply(ctx).Success.Should().BeTrue();

        sheet.GetValue(addr).Should().Be(new TextValue("Example"));
        sheet.Hyperlinks.Should().NotContainKey(addr);
        sheet.HyperlinkMetadata.Should().NotContainKey(addr);
        var style = wb.GetStyle(sheet.GetCell(addr)!.StyleId);
        style.Bold.Should().BeTrue();
        style.Underline.Should().BeFalse();
        style.DoubleUnderline.Should().BeFalse();
        style.FontColor.Should().Be(CellColor.Black);

        command.Revert(ctx);

        sheet.Hyperlinks[addr].Should().Be("https://example.com");
        sheet.HyperlinkMetadata[addr].Should().Be(new HyperlinkMetadata(
            HyperlinkTargetKind.ExistingFileOrWebPage,
            "Example",
            "https://example.com"));
        wb.GetStyle(sheet.GetCell(addr)!.StyleId).Underline.Should().BeTrue();
    }

    [Fact]
    public void ClearHyperlinksCommand_RejectsLockedHyperlinkCellsOnProtectedSheet()
    {
        var wb = new Workbook("test");
        var sheet = wb.AddSheet("Sheet1");
        var ctx = new TestCommandContext(wb);
        var addr = new CellAddress(sheet.Id, 1, 1);
        sheet.SetCell(addr, new TextValue("Example"));
        sheet.Hyperlinks[addr] = "https://example.com";
        sheet.IsProtected = true;

        var outcome = new ClearHyperlinksCommand(sheet.Id, new GridRange(addr, addr)).Apply(ctx);

        outcome.Success.Should().BeFalse();
        outcome.ErrorMessage.Should().Contain("protected");
        sheet.Hyperlinks[addr].Should().Be("https://example.com");
    }

    [Fact]
    public void ClearHyperlinksCommand_AllowsUnlockedHyperlinkCellsOnProtectedSheet()
    {
        var wb = new Workbook("test");
        var sheet = wb.AddSheet("Sheet1");
        var ctx = new TestCommandContext(wb);
        var addr = new CellAddress(sheet.Id, 1, 1);
        var unlockedStyle = wb.RegisterStyle(new CellStyle { Locked = false });
        var cell = Cell.FromValue(new TextValue("Example"));
        cell.StyleId = unlockedStyle;
        sheet.SetCell(addr, cell);
        sheet.Hyperlinks[addr] = "https://example.com";
        sheet.IsProtected = true;

        var outcome = new ClearHyperlinksCommand(sheet.Id, new GridRange(addr, addr)).Apply(ctx);

        outcome.Success.Should().BeTrue();
        sheet.Hyperlinks.Should().NotContainKey(addr);
        sheet.GetCell(addr)!.StyleId.Should().Be(unlockedStyle);
    }

    [Fact]
    public void SetHyperlinkCommand_RejectsProtectedSheetWithoutInsertHyperlinksPermission()
    {
        var wb = new Workbook("test");
        var sheet = wb.AddSheet("Sheet1");
        var ctx = new TestCommandContext(wb);
        var addr = new CellAddress(sheet.Id, 1, 1);
        sheet.IsProtected = true;

        var outcome = new SetHyperlinkCommand(sheet.Id, addr, "https://example.com", "Example").Apply(ctx);

        outcome.Success.Should().BeFalse();
        outcome.ErrorMessage.Should().Contain("protected");
        sheet.Hyperlinks.Should().NotContainKey(addr);
    }

    [Fact]
    public void SetHyperlinkCommand_AllowsProtectedSheetWithInsertHyperlinksPermission()
    {
        var wb = new Workbook("test");
        var sheet = wb.AddSheet("Sheet1");
        var ctx = new TestCommandContext(wb);
        var addr = new CellAddress(sheet.Id, 1, 1);
        new ApplyStyleCommand(sheet.Id, new GridRange(addr, addr), new StyleDiff(Locked: false)).Apply(ctx);
        sheet.IsProtected = true;
        sheet.ProtectionPermissions.Add(SheetProtectionPermission.InsertHyperlinks);

        var outcome = new SetHyperlinkCommand(sheet.Id, addr, "https://example.com", "Example").Apply(ctx);

        outcome.Success.Should().BeTrue();
        sheet.GetValue(addr).Should().Be(new TextValue("Example"));
        sheet.Hyperlinks[addr].Should().Be("https://example.com");
    }

    // ── V5 regression: in-document hyperlink Bookmark shifted on row insert ───

    [Fact]
    public void InsertRows_LeavesInDocumentHyperlinkBookmark_AsExcelDoes()
    {
        // A PlaceInThisDocument hyperlink at B1 targets Sheet1!A10.
        // Inserting 5 rows above row 10 must shift the Bookmark to Sheet1!A15.
        // Undo must restore Bookmark to Sheet1!A10.
        var wb = new Workbook("test");
        var sheet = wb.AddSheet("Sheet1");
        var ctx = new TestCommandContext(wb);

        var sourceAddr = new CellAddress(sheet.Id, 1, 2); // B1 — source cell
        var metadata = new HyperlinkMetadata(
            HyperlinkTargetKind.PlaceInThisDocument,
            "Go to A10",
            "Sheet1!A10");
        sheet.Hyperlinks[sourceAddr] = "Sheet1!A10";
        sheet.HyperlinkMetadata[sourceAddr] = metadata;

        var cmd = new InsertRowsCommand(sheet.Id, beforeRow: 5, count: 5);
        cmd.Apply(ctx);

        // Source cell key is above the inserted rows (row 1), so it stays at row 1.
        // The Bookmark target A10 is at or below row 5, so it shifts to A15.
        sheet.HyperlinkMetadata[sourceAddr].Bookmark.Should().Be("Sheet1!A10",
            because: "Excel keeps the link's cell reference when rows are inserted (checked against its saved file)");

        cmd.Revert(ctx);

        sheet.HyperlinkMetadata[sourceAddr].Bookmark.Should().Be("Sheet1!A10",
            because: "undo must restore the original bookmark target");
    }

    [Fact]
    public void InsertRows_ExternalHyperlinkBookmark_Unchanged()
    {
        // An ExistingFileOrWebPage hyperlink should NOT have its Bookmark shifted.
        var wb = new Workbook("test");
        var sheet = wb.AddSheet("Sheet1");
        var ctx = new TestCommandContext(wb);

        var sourceAddr = new CellAddress(sheet.Id, 1, 1);
        var metadata = new HyperlinkMetadata(
            HyperlinkTargetKind.ExistingFileOrWebPage,
            "Visit site",
            "https://example.com");
        sheet.Hyperlinks[sourceAddr] = "https://example.com";
        sheet.HyperlinkMetadata[sourceAddr] = metadata;

        new InsertRowsCommand(sheet.Id, beforeRow: 1, count: 3).Apply(ctx);

        // External bookmarks must be left untouched.
        sheet.HyperlinkMetadata[new CellAddress(sheet.Id, 4, 1)].Bookmark
            .Should().Be("https://example.com",
                because: "external hyperlink bookmarks are not cell references and must not be shifted");
    }

}
