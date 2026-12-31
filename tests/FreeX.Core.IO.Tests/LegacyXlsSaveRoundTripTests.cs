using FluentAssertions;
using FreeX.Core.IO;
using FreeX.Core.Model;
using NPOI.HSSF.UserModel;
using NPOI.POIFS.FileSystem;
using NPOI.SS.UserModel;
using NPOI.SS.Util;
using ModelCellAddress = FreeX.Core.Model.CellAddress;
using ModelCellStyle = FreeX.Core.Model.CellStyle;

namespace FreeX.Core.IO.Tests;

/// <summary>
/// Saving back to the Excel 97-2003 format (.xls/.xlt). The save starts from the opened file's
/// own bytes, so the VBA project and everything FreeX does not model is carried through, while
/// cell content, formatting, merges, row/column sizes and the sheet list follow the model.
/// </summary>
public sealed class LegacyXlsSaveRoundTripTests
{
    private static readonly byte[] VbaDirStreamBytes = [0x01, 0x10, 0x20, 0x30, 0x40, 0x50, 0x60, 0x70];
    private static readonly byte[] VbaModuleStreamBytes = Enumerable.Range(0, 600).Select(value => (byte)(value % 251)).ToArray();
    private static readonly byte[] ProjectStreamBytes = "ID=\"{00000000-0000-0000-0000-000000000000}\"\r\nDocument=ThisWorkbook/&H00000000\r\n"u8.ToArray();

    [Fact]
    public void Formats_XlsAndXltCanBeSaved_XlsbBelongsToTheBinaryWorkbookAdapter()
    {
        var adapter = new LegacyXlsFileAdapter();

        adapter.Formats.Single(format => format.Extension == ".xls").CanSave.Should().BeTrue();
        adapter.Formats.Single(format => format.Extension == ".xlt").CanSave.Should().BeTrue();
        adapter.Formats.Should().NotContain(format => format.Extension == ".xlsb",
            ".xlsb files open and save through XlsbFileAdapter, which keeps their formulas");
    }

    [Fact]
    public void Save_MacroWorkbook_KeepsVbaStorageAndWritesCellEdits()
    {
        var adapter = new LegacyXlsFileAdapter();
        var workbook = adapter.Load(new MemoryStream(BuildXlsWithVbaProject()));
        workbook.HasVbaProjectPackage.Should().BeTrue();

        var sheet = workbook.Sheets[0];
        sheet.SetCell(new ModelCellAddress(sheet.Id, 1, 1), new TextValue("edited"));
        sheet.SetCell(new ModelCellAddress(sheet.Id, 5, 3), new NumberValue(12.5));

        var saved = SaveToBytes(adapter, workbook, out var result);

        result.Warnings.Should().BeEmpty();
        {
            var poifs = new POIFSFileSystem(new MemoryStream(saved));
            var vbaRoot = (DirectoryEntry)poifs.Root.GetEntry("_VBA_PROJECT_CUR");
            ReadDocument((DirectoryEntry)vbaRoot.GetEntry("VBA"), "dir").Should().Equal(VbaDirStreamBytes);
            ReadDocument((DirectoryEntry)vbaRoot.GetEntry("VBA"), "Module1").Should().Equal(VbaModuleStreamBytes);
            ReadDocument(vbaRoot, "PROJECT").Should().Equal(ProjectStreamBytes);
        }

        var reloaded = adapter.Load(new MemoryStream(saved));
        reloaded.HasVbaProjectPackage.Should().BeTrue();
        reloaded.Sheets[0].GetValue(1, 1).Should().Be(new TextValue("edited"));
        reloaded.Sheets[0].GetValue(5, 3).Should().Be(new NumberValue(12.5));
        reloaded.Sheets[0].CodeName.Should().Be("Sheet1Code", "the sheet keeps the code name its VBA module is bound to");
    }

    [Fact]
    public void Save_WritesFormulasValuesStylesMergesAndSizes()
    {
        var adapter = new LegacyXlsFileAdapter();
        var workbook = adapter.Load(new MemoryStream(BuildPlainXls()));
        var sheet = workbook.Sheets[0];
        var id = sheet.Id;

        sheet.SetCell(new ModelCellAddress(id, 2, 1), new NumberValue(4));
        sheet.SetCell(new ModelCellAddress(id, 3, 1), new BoolValue(true));
        sheet.SetCell(new ModelCellAddress(id, 4, 1), ErrorValue.DivByZero);
        var formula = Cell.FromFormula("SUM(A1:A2)");
        formula.Value = new NumberValue(46);
        sheet.SetCell(new ModelCellAddress(id, 1, 2), formula);

        var styleId = workbook.RegisterStyle(new ModelCellStyle
        {
            Bold = true,
            FontName = "Arial",
            FontSize = 14,
            FillPatternStyle = CellFillPatternStyle.Solid,
            FillColor = new CellColor(0x12, 0x34, 0x56),
            NumberFormat = "0.00%"
        });
        sheet.GetCell(2, 1)!.StyleId = styleId;

        sheet.AddMergedRegion(new GridRange(new ModelCellAddress(id, 7, 1), new ModelCellAddress(id, 8, 3)));
        sheet.ColumnWidths[4] = 20;
        sheet.RowHeights[6] = 40;
        sheet.HiddenRows.Add(9);

        var saved = SaveToBytes(adapter, workbook, out _);

        using var hssf = new HSSFWorkbook(new MemoryStream(saved));
        var target = hssf.GetSheetAt(0);
        target.GetRow(0).GetCell(1).CellFormula.Should().Be("SUM(A1:A2)");
        target.GetRow(0).GetCell(1).NumericCellValue.Should().Be(46, "the cached result is written with the formula");
        target.GetRow(1).GetCell(0).NumericCellValue.Should().Be(4);
        target.GetRow(2).GetCell(0).BooleanCellValue.Should().BeTrue();
        target.GetRow(3).GetCell(0).ErrorCellValue.Should().Be(FormulaError.DIV0.Code);
        target.NumMergedRegions.Should().Be(1);
        target.GetMergedRegion(0).FormatAsString().Should().Be("A7:C8");
        target.GetColumnWidth(3).Should().Be(5303); // 20 plus the cell padding, as Excel stores it
        target.GetRow(5).HeightInPoints.Should().Be(30);
        target.GetRow(8).ZeroHeight.Should().BeTrue();

        var style = target.GetRow(1).GetCell(0).CellStyle;
        style.GetDataFormatString().Should().Be("0.00%");
        style.FillPattern.Should().Be(FillPattern.SolidForeground);
        var fill = hssf.GetCustomPalette().GetColor(style.FillForegroundColor).GetTriplet();
        fill.Should().Equal(0x12, 0x34, 0x56);
        var font = hssf.GetFontAt(style.FontIndex);
        font.IsBold.Should().BeTrue();
        font.FontName.Should().Be("Arial");
        font.FontHeightInPoints.Should().Be(14);

        var reloaded = adapter.Load(new MemoryStream(saved));
        reloaded.Sheets[0].GetCell(1, 2)!.FormulaText.Should().Be("SUM(A1:A2)");
        reloaded.GetStyle(reloaded.Sheets[0].GetCell(2, 1)!.StyleId).Bold.Should().BeTrue();
    }

    [Fact]
    public void Save_UnchangedCellsKeepTheirOriginalFormat()
    {
        var adapter = new LegacyXlsFileAdapter();
        var source = BuildPlainXls();
        short originalXf;
        using (var original = new HSSFWorkbook(new MemoryStream(source)))
            originalXf = original.GetSheetAt(0).GetRow(0).GetCell(0).CellStyle.Index;

        var workbook = adapter.Load(new MemoryStream(source));
        var sheet = workbook.Sheets[0];
        sheet.SetCell(new ModelCellAddress(sheet.Id, 3, 3), new NumberValue(1)); // force a real rewrite
        var saved = SaveToBytes(adapter, workbook, out _);

        using var hssf = new HSSFWorkbook(new MemoryStream(saved));
        hssf.GetSheetAt(0).GetRow(0).GetCell(0).CellStyle.Index.Should().Be(originalXf);
        hssf.NumCellStyles.Should().Be(new HSSFWorkbook(new MemoryStream(source)).NumCellStyles,
            "an unchanged workbook should not gain cell formats");
    }

    [Fact]
    public void Save_WithoutEdits_WritesTheOpenedFileBackUnchanged()
    {
        var adapter = new LegacyXlsFileAdapter();
        var source = BuildXlsWithVbaProject();
        var workbook = adapter.Load(new MemoryStream(source));

        var saved = SaveToBytes(adapter, workbook, out var result);

        result.Warnings.Should().BeEmpty();
        saved.Should().Equal(source);
    }

    [Fact]
    public void Save_FollowsSheetDeletesAddsRenamesAndOrder()
    {
        var adapter = new LegacyXlsFileAdapter();
        var workbook = adapter.Load(new MemoryStream(BuildThreeSheetXls()));
        workbook.Sheets.Select(sheet => sheet.Name).Should().Equal("One", "Two", "Three");

        workbook.RemoveSheet(workbook.Sheets[1].Id);           // drop "Two"
        workbook.Sheets[1].Name = "Two";                      // reuse the dropped sheet's name
        workbook.Sheets[0].Name = "First";
        var added = workbook.AddSheet("Added");
        added.SetCell(new ModelCellAddress(added.Id, 1, 1), new TextValue("new"));
        workbook.MoveSheet(2, 0);
        workbook.Sheets[2].IsHidden = true;

        var saved = SaveToBytes(adapter, workbook, out _);

        using var hssf = new HSSFWorkbook(new MemoryStream(saved));
        Enumerable.Range(0, hssf.NumberOfSheets).Select(index => hssf.GetSheetName(index))
            .Should().Equal("Added", "First", "Two");
        hssf.GetSheetAt(0).GetRow(0).GetCell(0).StringCellValue.Should().Be("new");
        hssf.GetSheetAt(1).GetRow(0).GetCell(0).StringCellValue.Should().Be("first sheet");
        hssf.GetSheetAt(2).GetRow(0).GetCell(0).StringCellValue.Should().Be("third sheet");
        hssf.IsSheetHidden(2).Should().BeTrue();
    }

    [Fact]
    public void Save_CrossSheetFormulaSurvivesRenameAndReorder()
    {
        var adapter = new LegacyXlsFileAdapter();
        byte[] source;
        using (var original = new HSSFWorkbook())
        {
            var one = original.CreateSheet("One");
            original.CreateSheet("Two").CreateRow(0).CreateCell(0).SetCellValue(21);
            one.CreateRow(0).CreateCell(0).SetCellFormula("Two!A1*2");
            source = WriteHssf(original);
        }

        var workbook = adapter.Load(new MemoryStream(source));
        workbook.Sheets[0].GetCell(1, 1)!.FormulaText.Should().Be("Two!A1*2");
        // What RenameSheetCommand does: rename, then rewrite the formulas that point at the sheet.
        workbook.Sheets[1].Name = "Data";
        workbook.Sheets[0].SetFormula(new ModelCellAddress(workbook.Sheets[0].Id, 1, 1), "Data!A1*2");
        workbook.MoveSheet(1, 0);
        var modelFormula = workbook.Sheets[1].GetCell(1, 1)!.FormulaText;

        var saved = SaveToBytes(adapter, workbook, out var result);

        result.Warnings.Should().BeEmpty();
        using var hssf = new HSSFWorkbook(new MemoryStream(saved));
        hssf.GetSheetName(0).Should().Be("Data");
        var formulaCell = hssf.GetSheetAt(1).GetRow(0).GetCell(0);
        formulaCell.CellType.Should().Be(CellType.Formula);
        formulaCell.CellFormula.Should().Be(modelFormula);
        new HSSFFormulaEvaluator(hssf).Evaluate(formulaCell).NumberValue.Should().Be(42);
    }

    [Fact]
    public void Save_KeepsCommentsAndHyperlinksOnEditedSheets()
    {
        var adapter = new LegacyXlsFileAdapter();
        var workbook = adapter.Load(new MemoryStream(BuildXlsWithCommentAndHyperlink()));
        var sheet = workbook.Sheets[0];
        sheet.SetCell(new ModelCellAddress(sheet.Id, 1, 1), new TextValue("changed"));

        var saved = SaveToBytes(adapter, workbook, out var result);

        result.Warnings.Should().BeEmpty();
        var reloaded = adapter.Load(new MemoryStream(saved));
        var reloadedSheet = reloaded.Sheets[0];
        reloadedSheet.GetValue(1, 1).Should().Be(new TextValue("changed"));
        reloadedSheet.Comments[new ModelCellAddress(reloadedSheet.Id, 1, 1)].Should().Be("a note");
        reloadedSheet.Hyperlinks[new ModelCellAddress(reloadedSheet.Id, 2, 1)].Should().Be("https://example.com/");
    }

    [Fact]
    public void Save_WritesNewAndEditedNotesAndLinksAndRemovesDeletedAnnotations()
    {
        var adapter = new LegacyXlsFileAdapter();
        var workbook = adapter.Load(new MemoryStream(BuildXlsWithCommentAndHyperlink()));
        var sheet = workbook.Sheets[0];
        var note = new ModelCellAddress(sheet.Id, 1, 1);
        var link = new ModelCellAddress(sheet.Id, 2, 1);
        var added = new ModelCellAddress(sheet.Id, 3, 3);
        sheet.Comments[note] = "edited note";
        sheet.CommentAuthors[note] = "Editor";
        sheet.ShownComments.Add(note);
        sheet.Comments[added] = "new note";
        sheet.CommentAuthors[added] = "Author";
        sheet.Hyperlinks[link] = "https://example.org/";
        sheet.Hyperlinks[added] = "Sheet1!A1";
        sheet.HyperlinkMetadata[added] = new HyperlinkMetadata(
            HyperlinkTargetKind.PlaceInThisDocument, Bookmark: "Sheet1!A1");

        var saved = SaveToBytes(adapter, workbook, out var result);
        result.Warnings.Should().BeEmpty();
        using (var hssf = new HSSFWorkbook(new MemoryStream(saved)))
        {
            var target = hssf.GetSheetAt(0);
            target.GetRow(0).GetCell(0).CellComment.String.String.Should().Be("edited note");
            target.GetRow(0).GetCell(0).CellComment.Author.Should().Be("Editor");
            target.GetRow(1).GetCell(0).Hyperlink.Address.Should().Be("https://example.org/");
            ((HSSFHyperlink)target.GetRow(2).GetCell(2).Hyperlink).TextMark.Should().Be("Sheet1!A1");
        }

        var reloaded = adapter.Load(new MemoryStream(saved));
        var reloadedSheet = reloaded.Sheets[0];
        var reloadedNote = new ModelCellAddress(reloadedSheet.Id, 1, 1);
        var reloadedLink = new ModelCellAddress(reloadedSheet.Id, 2, 1);
        var reloadedAdded = new ModelCellAddress(reloadedSheet.Id, 3, 3);
        reloadedSheet.Comments[reloadedAdded].Should().Be("new note");
        reloadedSheet.CommentAuthors[reloadedAdded].Should().Be("Author");
        reloadedSheet.ShownComments.Should().Contain(reloadedNote);
        reloadedSheet.Comments.Remove(reloadedNote);
        reloadedSheet.CommentAuthors.Remove(reloadedNote);
        reloadedSheet.ShownComments.Remove(reloadedNote);
        reloadedSheet.Hyperlinks.Remove(reloadedLink);
        reloadedSheet.HyperlinkMetadata.Remove(reloadedLink);
        var removed = SaveToBytes(adapter, reloaded, out var removal);
        removal.Warnings.Should().BeEmpty();
        var final = adapter.Load(new MemoryStream(removed)).Sheets[0];
        final.Comments.Should().NotContainKey(new ModelCellAddress(final.Id, 1, 1));
        final.Hyperlinks.Should().NotContainKey(new ModelCellAddress(final.Id, 2, 1));
        final.Comments[new ModelCellAddress(final.Id, 3, 3)].Should().Be("new note");
    }

    [Fact]
    public void Save_NewWorkbookWritesAnnotationsAndWarnsForALinkTooLongForXls()
    {
        var adapter = new LegacyXlsFileAdapter();
        var workbook = new Workbook("Book1");
        var sheet = workbook.AddSheet("Sheet1");
        var address = new ModelCellAddress(sheet.Id, 1, 1);
        var unsupported = new ModelCellAddress(sheet.Id, 2, 1);
        sheet.Comments[address] = "note on a blank cell";
        sheet.Hyperlinks[address] = "mailto:example@example.com";
        sheet.HyperlinkMetadata[address] = new HyperlinkMetadata(HyperlinkTargetKind.EmailAddress);
        sheet.Hyperlinks[unsupported] = "https://example.com/" + new string('x', 5000);

        var saved = SaveToBytes(adapter, workbook, out var result);
        result.Warnings.Should().ContainSingle(w => w.StartsWith("[xls-annotations]", StringComparison.Ordinal));
        var reloaded = adapter.Load(new MemoryStream(saved)).Sheets[0];
        var reloadedAddress = new ModelCellAddress(reloaded.Id, 1, 1);
        reloaded.Comments[reloadedAddress].Should().Be("note on a blank cell");
        reloaded.Hyperlinks[reloadedAddress].Should().Be("mailto:example@example.com");
        reloaded.Hyperlinks.Should().NotContainKey(new ModelCellAddress(reloaded.Id, 2, 1));
    }

    [Fact]
    public void Save_ChangingOneCellOfARangeHyperlink_KeepsTheLinkOnTheOtherCell()
    {
        using var hssf = new HSSFWorkbook();
        var target = hssf.CreateSheet("Sheet1");
        var first = target.CreateRow(0).CreateCell(0);
        first.SetCellValue("first");
        target.CreateRow(1).CreateCell(0).SetCellValue("second");
        var link = new HSSFHyperlink(HyperlinkType.Url) { Address = "https://example.com/" };
        first.Hyperlink = link;
        link.LastRow = 1;

        var adapter = new LegacyXlsFileAdapter();
        var workbook = adapter.Load(new MemoryStream(WriteHssf(hssf)));
        var sheet = workbook.Sheets[0];
        sheet.Hyperlinks[new ModelCellAddress(sheet.Id, 1, 1)] = "https://example.org/";
        var saved = SaveToBytes(adapter, workbook, out var result);
        result.Warnings.Should().BeEmpty();
        using var restored = new HSSFWorkbook(new MemoryStream(saved));
        var restoredSheet = restored.GetSheetAt(0);
        restoredSheet.GetRow(0).GetCell(0).Hyperlink.Address.Should().Be("https://example.org/");
        var kept = restoredSheet.GetRow(1).GetCell(0).Hyperlink;
        kept.Address.Should().Be("https://example.com/");
        kept.FirstRow.Should().Be(1);
    }

    [Fact]
    public void Save_AChangedConditionalFormat_IsSaved_WithoutAWarning()
    {
        var adapter = new LegacyXlsFileAdapter();
        var workbook = adapter.Load(new MemoryStream(BuildXlsWithRulesAndShape()));
        workbook.Sheets[0].ConditionalFormats.Should().ContainSingle().Which.Value1 = "20";

        var saved = SaveToBytes(adapter, workbook, out var result);

        result.Warnings.Should().NotContain(warning => warning.StartsWith("[xls-save]", StringComparison.Ordinal));
        adapter.Load(new MemoryStream(saved)).Sheets[0].ConditionalFormats.Should().ContainSingle().Which.Value1.Should().Be("20");
    }

    [Theory]
    [InlineData("drawing")]
    public void Save_WarnsWhenAnExistingUnsupportedFeatureChangesWithoutChangingTheCount(string feature)
    {
        var adapter = new LegacyXlsFileAdapter();
        var workbook = adapter.Load(new MemoryStream(BuildXlsWithRulesAndShape()));
        var sheet = workbook.Sheets[0];
        sheet.ConditionalFormats.Should().ContainSingle();
        sheet.DataValidations.Should().ContainSingle();
        sheet.DrawingShapes.Should().ContainSingle();

        switch (feature)
        {
            case "drawing":
                sheet.DrawingShapes[0].Width += 10;
                break;
        }

        SaveToBytes(adapter, workbook, out var result);

        result.Warnings.Should().ContainSingle(warning => warning.StartsWith("[xls-save]", StringComparison.Ordinal));
    }

    [Fact]
    public void Save_CellEditWithUnchangedUnsupportedFeatures_DoesNotWarn()
    {
        var adapter = new LegacyXlsFileAdapter();
        var workbook = adapter.Load(new MemoryStream(BuildXlsWithRulesAndShape()));
        var sheet = workbook.Sheets[0];
        sheet.ConditionalFormats.Should().ContainSingle();
        sheet.DataValidations.Should().ContainSingle();
        sheet.DrawingShapes.Should().ContainSingle();
        sheet.SetCell(new ModelCellAddress(sheet.Id, 1, 1), new TextValue("changed"));

        var saved = SaveToBytes(adapter, workbook, out var result);

        result.Warnings.Should().BeEmpty();
        var reloaded = adapter.Load(new MemoryStream(saved)).Sheets[0];
        reloaded.ConditionalFormats.Should().ContainSingle();
        reloaded.DataValidations.Should().ContainSingle();
        reloaded.DrawingShapes.Should().ContainSingle();
    }

    [Fact]
    public void Save_FormulaBiffCannotStore_KeepsValueAndWarns()
    {
        var adapter = new LegacyXlsFileAdapter();
        var workbook = new Workbook("Book1");
        var sheet = workbook.AddSheet("Sheet1");
        var formula = Cell.FromFormula("Table1[[#This Row],[Amount]]*2");
        formula.Value = new NumberValue(8);
        sheet.SetCell(new ModelCellAddress(sheet.Id, 1, 1), formula);

        var saved = SaveToBytes(adapter, workbook, out var result);

        result.Warnings.Should().ContainSingle(warning => warning.StartsWith("[formulas]", StringComparison.Ordinal));
        using var hssf = new HSSFWorkbook(new MemoryStream(saved));
        var cell = hssf.GetSheetAt(0).GetRow(0).GetCell(0);
        cell.CellType.Should().Be(CellType.Numeric);
        cell.NumericCellValue.Should().Be(8);
    }

    [Fact]
    public void Save_NewWorkbook_WritesAValidXls()
    {
        var adapter = new LegacyXlsFileAdapter();
        var workbook = new Workbook("Book1");
        var sheet = workbook.AddSheet("Data");
        sheet.SetCell(new ModelCellAddress(sheet.Id, 1, 1), new TextValue("hello"));
        sheet.SetCell(new ModelCellAddress(sheet.Id, 1, 2), new NumberValue(3));
        sheet.SetFormula(new ModelCellAddress(sheet.Id, 1, 3), "B1*2");
        workbook.DefineNamedRange("MyCell", new GridRange(new ModelCellAddress(sheet.Id, 1, 2), new ModelCellAddress(sheet.Id, 1, 2)));
        sheet.SetCell(new ModelCellAddress(sheet.Id, 70000, 1), new NumberValue(1));

        var saved = SaveToBytes(adapter, workbook, out var result);

        result.Warnings.Should().ContainSingle(warning => warning.StartsWith("[xls-limits]", StringComparison.Ordinal));
        var reloaded = adapter.Load(new MemoryStream(saved));
        reloaded.Sheets.Should().ContainSingle().Which.Name.Should().Be("Data");
        reloaded.Sheets[0].GetValue(1, 1).Should().Be(new TextValue("hello"));
        reloaded.Sheets[0].GetCell(1, 3)!.FormulaText.Should().Be("B1*2");
        reloaded.NamedRanges.Should().ContainKey("MyCell");
    }

    [Fact]
    public void Save_TwiceInARow_UsesTheFirstSaveAsTheNewSource()
    {
        var adapter = new LegacyXlsFileAdapter();
        var workbook = adapter.Load(new MemoryStream(BuildXlsWithVbaProject()));
        var added = workbook.AddSheet("Added");
        added.SetCell(new ModelCellAddress(added.Id, 1, 1), new NumberValue(1));
        SaveToBytes(adapter, workbook, out _);

        added.SetCell(new ModelCellAddress(added.Id, 1, 1), new NumberValue(2));
        var second = SaveToBytes(adapter, workbook, out _);

        using var hssf = new HSSFWorkbook(new MemoryStream(second));
        hssf.NumberOfSheets.Should().Be(2, "the sheet added before the first save must not be duplicated");
        hssf.GetSheetAt(1).GetRow(0).GetCell(0).NumericCellValue.Should().Be(2);
        var poifs = new POIFSFileSystem(new MemoryStream(second));
        poifs.Root.HasEntry("_VBA_PROJECT_CUR").Should().BeTrue();
    }

    [Fact]
    public void Save_ValuesOnlyWorkbook_RefusesToOverwrite()
    {
        var adapter = new LegacyXlsFileAdapter();
        var path = Path.Combine(AppContext.BaseDirectory, "Fixtures", "Simple.xlsb");
        using var stream = File.OpenRead(path);
        var workbook = adapter.Load(stream);

        var act = () => adapter.Save(workbook, new MemoryStream());

        act.Should().Throw<NotSupportedException>().WithMessage("*values only*");
    }

    [Fact]
    public void Save_MacroWorkbookFromAnotherFormat_WarnsMacrosAreNotWritten()
    {
        var adapter = new LegacyXlsFileAdapter();
        var workbook = new Workbook("Book1") { HasVbaProjectPackage = true };
        workbook.AddSheet("Sheet1");

        SaveToBytes(adapter, workbook, out var result);

        result.Warnings.Should().ContainSingle(warning => warning.StartsWith("[macros]", StringComparison.Ordinal));
    }

    [Fact]
    public void Save_KeepsRichTextOfUnchangedCells_AndDropsItForEditedText()
    {
        var source = new HSSFWorkbook();
        var sourceSheet = source.CreateSheet("Sheet1");
        var bold = source.CreateFont();
        bold.IsBold = true;
        var kept = new HSSFRichTextString("Hello World");
        kept.ApplyFont(0, 5, bold);
        var edited = new HSSFRichTextString("Bold start");
        edited.ApplyFont(0, 4, bold);
        var row = sourceSheet.CreateRow(0);
        row.CreateCell(0).SetCellValue(kept);
        row.CreateCell(1).SetCellValue(edited);
        byte[] sourceBytes;
        using (var buffer = new MemoryStream())
        {
            source.Write(buffer);
            sourceBytes = buffer.ToArray();
        }

        var adapter = new LegacyXlsFileAdapter();
        var workbook = adapter.Load(new MemoryStream(sourceBytes));
        var sheet = workbook.Sheets[0];
        sheet.SetCell(new ModelCellAddress(sheet.Id, 1, 2), new TextValue("Plain now"));
        sheet.SetCell(new ModelCellAddress(sheet.Id, 20, 1), new NumberValue(1));

        var saved = new HSSFWorkbook(new MemoryStream(SaveToBytes(adapter, workbook, out _)));
        var savedRow = saved.GetSheetAt(0).GetRow(0);

        var keptCell = (HSSFRichTextString)savedRow.GetCell(0).RichStringCellValue;
        keptCell.String.Should().Be("Hello World");
        keptCell.NumFormattingRuns.Should().BeGreaterThan(0, "formatting runs FreeX does not model must not be flattened");
        saved.GetFontAt(keptCell.GetFontAtIndex(0)).IsBold.Should().BeTrue();
        savedRow.GetCell(1).StringCellValue.Should().Be("Plain now");
        ((HSSFRichTextString)savedRow.GetCell(1).RichStringCellValue).NumFormattingRuns.Should().Be(0);
    }

    private static byte[] SaveToBytes(LegacyXlsFileAdapter adapter, Workbook workbook, out XlsxSaveResult result)
    {
        using var output = new MemoryStream();
        result = adapter.SaveWithWarnings(workbook, output);
        return output.ToArray();
    }

    private static byte[] ReadDocument(DirectoryEntry directory, string name)
    {
        using var stream = new DocumentInputStream((DocumentEntry)directory.GetEntry(name));
        var bytes = new byte[stream.Available()];
        stream.ReadExactly(bytes, 0, bytes.Length);
        return bytes;
    }

    private static byte[] WriteHssf(HSSFWorkbook hssf)
    {
        using var stream = new MemoryStream();
        hssf.Write(stream, leaveOpen: true);
        return stream.ToArray();
    }

    private static byte[] BuildPlainXls()
    {
        using var hssf = new HSSFWorkbook();
        var sheet = hssf.CreateSheet("Sheet1");
        var style = hssf.CreateCellStyle();
        style.Alignment = NPOI.SS.UserModel.HorizontalAlignment.Center;
        var cell = sheet.CreateRow(0).CreateCell(0);
        cell.SetCellValue(42);
        cell.CellStyle = style;
        return WriteHssf(hssf);
    }

    private static byte[] BuildThreeSheetXls()
    {
        using var hssf = new HSSFWorkbook();
        var one = hssf.CreateSheet("One");
        one.CreateRow(0).CreateCell(0).SetCellValue("first sheet");
        hssf.CreateSheet("Two").CreateRow(0).CreateCell(0).SetCellValue("second sheet");
        hssf.CreateSheet("Three").CreateRow(0).CreateCell(0).SetCellValue("third sheet");
        return WriteHssf(hssf);
    }

    private static byte[] BuildXlsWithRulesAndShape()
    {
        using var hssf = new HSSFWorkbook();
        var sheet = (HSSFSheet)hssf.CreateSheet("Sheet1");
        sheet.CreateRow(0).CreateCell(0).SetCellValue("original");
        var helper = sheet.GetDataValidationHelper();
        var validation = helper.CreateValidation(
            helper.CreateExplicitListConstraint(["Open", "Closed"]),
            new CellRangeAddressList(1, 2, 0, 0));
        sheet.AddValidationData(validation);
        var formats = sheet.SheetConditionalFormatting;
        var rule = formats.CreateConditionalFormattingRule(ComparisonOperator.GreaterThan, "10");
        formats.AddConditionalFormatting([new CellRangeAddress(1, 2, 1, 1)], rule);
        var shape = ((HSSFPatriarch)sheet.CreateDrawingPatriarch())
            .CreateSimpleShape(new HSSFClientAnchor(32, 64, 800, 220, 1, 3, 4, 6));
        shape.ShapeType = HSSFSimpleShape.OBJECT_TYPE_OVAL;
        return WriteHssf(hssf);
    }

    private static byte[] BuildXlsWithCommentAndHyperlink()
    {
        using var hssf = new HSSFWorkbook();
        var sheet = hssf.CreateSheet("Sheet1");
        var cell = sheet.CreateRow(0).CreateCell(0);
        cell.SetCellValue("original");
        var patriarch = sheet.CreateDrawingPatriarch();
        var comment = patriarch.CreateCellComment(new HSSFClientAnchor(0, 0, 0, 0, 1, 0, 3, 3));
        comment.String = new HSSFRichTextString("a note");
        comment.Author = "Reviewer";
        cell.CellComment = comment;

        var linkCell = sheet.CreateRow(1).CreateCell(0);
        linkCell.SetCellValue("link");
        linkCell.Hyperlink = new HSSFHyperlink(HyperlinkType.Url) { Address = "https://example.com/" };
        return WriteHssf(hssf);
    }

    // A realistic VBA project layout: a _VBA_PROJECT_CUR storage holding a VBA storage (dir stream
    // and a module stream) and a PROJECT stream, plus a sheet code name for the module to bind to.
    private static byte[] BuildXlsWithVbaProject()
    {
        using var hssf = new HSSFWorkbook();
        var sheet = (HSSFSheet)hssf.CreateSheet("Sheet1");
        sheet.CreateRow(0).CreateCell(0).SetCellValue("original");
        SetSheetCodeName(sheet, "Sheet1Code");
        var baseBytes = WriteHssf(hssf);

        var poifs = new POIFSFileSystem(new MemoryStream(baseBytes));
        var vbaRoot = poifs.Root.CreateDirectory("_VBA_PROJECT_CUR");
        var vba = vbaRoot.CreateDirectory("VBA");
        vba.CreateDocument("dir", new MemoryStream(VbaDirStreamBytes));
        vba.CreateDocument("Module1", new MemoryStream(VbaModuleStreamBytes));
        vbaRoot.CreateDocument("PROJECT", new MemoryStream(ProjectStreamBytes));

        using var output = new MemoryStream();
        poifs.WriteFileSystem(output);
        return output.ToArray();
    }

    // CODENAME (0x01BA) record: 2-byte length, 1-byte flags (0 = compressed), then the name.
    private static void SetSheetCodeName(HSSFSheet sheet, string codeName)
    {
        var data = new byte[3 + codeName.Length];
        BitConverter.GetBytes((ushort)codeName.Length).CopyTo(data, 0);
        data[2] = 0;
        System.Text.Encoding.ASCII.GetBytes(codeName).CopyTo(data, 3);
        var record = new NPOI.HSSF.Record.UnknownRecord(0x01BA, data);
        var records = sheet.Sheet.Records;
        var eofIndex = records.FindLastIndex(item => item is NPOI.HSSF.Record.EOFRecord);
        records.Insert(eofIndex, record);
    }
}
