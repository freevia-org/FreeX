using FluentAssertions;
using FreeX.Core.IO;
using FreeX.Core.Model;
using CellHAlign = FreeX.Core.Model.HorizontalAlignment;
using CellVAlign = FreeX.Core.Model.VerticalAlignment;

namespace FreeX.App.Services.Tests;

public sealed class CellStyleDiffPlannerTests
{
    [Fact]
    public void ClearFormatsDiff_RestoresExcelDefaultStyleAndRemovesBorders()
    {
        var diff = CellStyleDiffPlanner.ClearFormatsDiff();

        diff.Bold.Should().BeFalse();
        diff.Italic.Should().BeFalse();
        diff.Underline.Should().BeFalse();
        diff.DoubleUnderline.Should().BeFalse();
        diff.Strikethrough.Should().BeFalse();
        diff.Superscript.Should().BeFalse();
        diff.Subscript.Should().BeFalse();
        diff.FontName.Should().Be(WorkbookCreationDefaults.FontName);
        diff.FontSize.Should().Be(11);
        diff.ClearFill.Should().BeTrue();
        diff.NumberFormat.Should().Be("General");
        diff.HAlign.Should().Be(CellHAlign.General);
        diff.VAlign.Should().Be(CellVAlign.Bottom);
        diff.WrapText.Should().BeFalse();
        diff.ShrinkToFit.Should().BeFalse();
        diff.IndentLevel.Should().Be(0);
        diff.TextRotation.Should().Be(0);
        diff.BorderTop.Should().Be(new CellBorder(BorderStyle.None));
        diff.BorderRight.Should().Be(new CellBorder(BorderStyle.None));
        diff.BorderBottom.Should().Be(new CellBorder(BorderStyle.None));
        diff.BorderLeft.Should().Be(new CellBorder(BorderStyle.None));
        diff.Locked.Should().BeTrue();
        diff.Hidden.Should().BeFalse();
    }

    [Fact]
    public void CellStylePreset_Normal_AppliesDefaultsToVisibleAndProtectionFields()
    {
        var styled = new CellStyle
        {
            Bold = true,
            Italic = true,
            Underline = true,
            DoubleUnderline = true,
            Strikethrough = true,
            Superscript = true,
            Subscript = true,
            FontName = "Aptos",
            FontSize = 18,
            FontColor = new CellColor(12, 34, 56),
            FillColor = new CellColor(90, 91, 92),
            NumberFormat = "$#,##0.00",
            HorizontalAlignment = CellHAlign.Center,
            VerticalAlignment = CellVAlign.Top,
            WrapText = true,
            ShrinkToFit = true,
            IndentLevel = 3,
            TextRotation = 45,
            BorderTop = new CellBorder(BorderStyle.Thick, new CellColor(1, 2, 3)),
            BorderRight = new CellBorder(BorderStyle.Thick, new CellColor(1, 2, 3)),
            BorderBottom = new CellBorder(BorderStyle.Thick, new CellColor(1, 2, 3)),
            BorderLeft = new CellBorder(BorderStyle.Thick, new CellColor(1, 2, 3)),
            Locked = false,
            Hidden = true
        };

        var result = CellStyleDiffPlanner.GetCellStylePresetDiff(CellStylePreset.Normal).ApplyTo(styled);

        var expected = CellStyle.Default.Clone();
        expected.FontName = WorkbookCreationDefaults.FontName;
        expected.FontScheme = CellFontScheme.None;
        result.Should().Be(expected);
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, null)]
    public void UnderlineDiff_TurnsOffStrikethroughWhenEnabled(bool enabled, bool? expectedStrikethrough)
    {
        var diff = CellStyleDiffPlanner.UnderlineDiff(enabled);

        diff.Underline.Should().Be(enabled);
        diff.Strikethrough.Should().Be(expectedStrikethrough);
    }

    [Fact]
    public void TextDecorationDiffs_ClearConflictingModes()
    {
        CellStyleDiffPlanner.StrikethroughDiff(enabled: true)
            .Should()
            .Match<StyleDiff>(diff =>
                diff.Strikethrough == true &&
                diff.Underline == false &&
                diff.DoubleUnderline == false);
        CellStyleDiffPlanner.DoubleUnderlineDiff(enabled: true)
            .Should()
            .Match<StyleDiff>(diff =>
                diff.DoubleUnderline == true &&
                diff.Underline == false &&
                diff.Strikethrough == false);
    }

    [Theory]
    [InlineData(CellStylePreset.Input, 255, 255, 204, false, "#,##0.00")]
    [InlineData(CellStylePreset.Output, 242, 242, 242, true, "#,##0.00")]
    [InlineData(CellStylePreset.Calculation, 242, 220, 219, true, "#,##0.00")]
    [InlineData(CellStylePreset.CheckCell, 252, 228, 214, true, "General")]
    [InlineData(CellStylePreset.LinkedCell, 221, 235, 247, false, "General")]
    [InlineData(CellStylePreset.ExplanatoryText, 242, 242, 242, false, "General")]
    public void CellStylePreset_ModelingPresets_HaveExpectedStyleTraits(
        CellStylePreset preset,
        byte fillR,
        byte fillG,
        byte fillB,
        bool bold,
        string numberFormat)
    {
        var diff = CellStyleDiffPlanner.GetCellStylePresetDiff(preset);

        diff.FillColor.Should().Be(new CellColor(fillR, fillG, fillB));
        diff.Bold.Should().Be(bold);
        diff.NumberFormat.Should().Be(numberFormat);
    }

    [Theory]
    [InlineData(CellStylePreset.Good, 198, 239, 206, 0, 97, 0)]
    [InlineData(CellStylePreset.Bad, 255, 199, 206, 156, 0, 6)]
    [InlineData(CellStylePreset.Neutral, 255, 235, 156, 156, 101, 0)]
    public void CellStylePreset_StatusPresets_ApplyExpectedColorsWithoutResettingUnrelatedFields(
        CellStylePreset preset,
        byte fillR,
        byte fillG,
        byte fillB,
        byte fontR,
        byte fontG,
        byte fontB)
    {
        var baseStyle = new CellStyle
        {
            NumberFormat = "$#,##0.00",
            BorderTop = new CellBorder(BorderStyle.Thick, new CellColor(1, 2, 3)),
            BorderRight = new CellBorder(BorderStyle.Dashed, new CellColor(4, 5, 6)),
            BorderBottom = new CellBorder(BorderStyle.Double, new CellColor(7, 8, 9)),
            BorderLeft = new CellBorder(BorderStyle.Dotted, new CellColor(10, 11, 12))
        };

        var result = CellStyleDiffPlanner.GetCellStylePresetDiff(preset).ApplyTo(baseStyle);

        result.FillColor.Should().Be(new CellColor(fillR, fillG, fillB));
        result.FontColor.Should().Be(new CellColor(fontR, fontG, fontB));
        result.NumberFormat.Should().Be(baseStyle.NumberFormat);
        result.BorderTop.Should().Be(baseStyle.BorderTop);
        result.BorderRight.Should().Be(baseStyle.BorderRight);
        result.BorderBottom.Should().Be(baseStyle.BorderBottom);
        result.BorderLeft.Should().Be(baseStyle.BorderLeft);
    }

    [Fact]
    public void CellStylePreset_HeadingNoteWarningAndTotal_HaveExpectedDisplaySemantics()
    {
        var heading1 = CellStyleDiffPlanner.GetCellStylePresetDiff(CellStylePreset.Heading1);
        var heading2 = CellStyleDiffPlanner.GetCellStylePresetDiff(CellStylePreset.Heading2);
        var heading3 = CellStyleDiffPlanner.GetCellStylePresetDiff(CellStylePreset.Heading3);
        var note = CellStyleDiffPlanner.GetCellStylePresetDiff(CellStylePreset.Note);
        var warning = CellStyleDiffPlanner.GetCellStylePresetDiff(CellStylePreset.WarningText);
        var total = CellStyleDiffPlanner.GetCellStylePresetDiff(CellStylePreset.Total);

        heading1.Bold.Should().BeTrue();
        heading1.FontSize.Should().Be(15);
        heading1.FillColor.Should().BeNull();
        heading1.FillThemeColor.Should().BeNull();
        heading1.ClearFill.Should().BeTrue();
        heading1.FontColor.Should().Be(CellColor.Black);
        heading1.BorderBottom.Should().NotBeNull();
        heading1.BorderBottom!.Value.Style.Should().Be(BorderStyle.Medium);
        heading1.BorderBottom.Value.ThemeColor.Should().Be(
            new WorkbookThemeColorReference(WorkbookThemeColorSlot.Accent1));
        heading2.Bold.Should().BeTrue();
        heading2.FontSize.Should().Be(14);
        heading2.FillColor.Should().BeNull();
        heading2.ClearFill.Should().BeTrue();
        heading2.BorderBottom.Should().NotBeNull();
        heading2.BorderBottom!.Value.Style.Should().Be(BorderStyle.Thin);
        heading2.BorderBottom.Value.ThemeColor.Should().Be(
            new WorkbookThemeColorReference(WorkbookThemeColorSlot.Accent1));
        heading3.BorderBottom!.Value.ThemeColor.Should().Be(
            new WorkbookThemeColorReference(WorkbookThemeColorSlot.Accent1));
        note.FillColor.Should().Be(new CellColor(255, 255, 204));
        note.BorderBottom.Should().Be(new CellBorder(BorderStyle.Thin, CellColor.Black));
        warning.FillColor.Should().Be(new CellColor(255, 192, 0));
        warning.FontColor.Should().Be(CellColor.Black);
        warning.Bold.Should().BeTrue();
        total.Bold.Should().BeTrue();
        total.BorderTop.Should().Be(new CellBorder(BorderStyle.Thin, CellColor.Black));
        total.BorderBottom.Should().Be(new CellBorder(BorderStyle.Double, CellColor.Black));
    }

    [Fact]
    public void CellStylePreset_AccentBorder_RemainsThemeBoundAfterXlsxRoundTrip()
    {
        var theme = WorkbookTheme.Office.WithColor(WorkbookThemeColorSlot.Accent1, new CellColor(100, 150, 200));
        var workbook = new Workbook("AccentStyleThemeRoundTrip") { Theme = theme };
        var sheet = workbook.AddSheet("Sheet1");
        var style = CellStyleDiffPlanner.GetCellStylePresetDiff(CellStylePreset.Accent1_20, theme)
            .ApplyTo(new CellStyle());
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), Cell.FromValue(new NumberValue(1)));
        sheet.GetCell(1, 1)!.StyleId = workbook.RegisterStyle(style);

        using var stream = new MemoryStream();
        var adapter = new XlsxFileAdapter();
        adapter.Save(workbook, stream);
        stream.Position = 0;
        var reloaded = adapter.Load(stream);
        var reloadedCell = reloaded.GetSheetAt(0)!.GetCell(1, 1)!;
        var reloadedStyle = reloaded.GetStyle(reloadedCell.StyleId);
        var changedTheme = reloaded.Theme.WithColor(WorkbookThemeColorSlot.Accent1, new CellColor(215, 35, 95));

        reloadedStyle.FillThemeColor.Should().Be(new WorkbookThemeColorReference(WorkbookThemeColorSlot.Accent1, 0.8));
        reloadedStyle.BorderBottom.ThemeColor.Should().Be(new WorkbookThemeColorReference(WorkbookThemeColorSlot.Accent1));
        reloadedStyle.BorderBottom.ResolveColor(changedTheme).Should().Be(new CellColor(215, 35, 95));
    }

    [Fact]
    public void CellStylePreset_InputOutputAndCalculation_UseReadableBorders()
    {
        var presets = new[] { CellStylePreset.Input, CellStylePreset.Output, CellStylePreset.Calculation };

        foreach (var preset in presets)
        {
            var diff = CellStyleDiffPlanner.GetCellStylePresetDiff(preset);

            diff.BorderTop.Should().Be(new CellBorder(BorderStyle.Thin, new CellColor(128, 128, 128)));
            diff.BorderRight.Should().Be(new CellBorder(BorderStyle.Thin, new CellColor(128, 128, 128)));
            diff.BorderBottom.Should().Be(new CellBorder(BorderStyle.Thin, new CellColor(128, 128, 128)));
            diff.BorderLeft.Should().Be(new CellBorder(BorderStyle.Thin, new CellColor(128, 128, 128)));
        }
    }

    [Fact]
    public void CellStylePreset_LinkedCell_ClearsConflictingTextDecorations()
    {
        var styled = new CellStyle
        {
            DoubleUnderline = true,
            Strikethrough = true
        };

        var result = CellStyleDiffPlanner.GetCellStylePresetDiff(CellStylePreset.LinkedCell).ApplyTo(styled);

        result.Underline.Should().BeTrue();
        result.DoubleUnderline.Should().BeFalse();
        result.Strikethrough.Should().BeFalse();
    }

    [Fact]
    public void CellStylePreset_DisplayNamesCoverEnumBackedMenus()
    {
        Enum.GetValues<CellStylePreset>()
            .Select(CellStyleDiffPlanner.GetCellStylePresetDisplayName)
            .Should()
            .Equal(
                "Normal",
                "Good",
                "Bad",
                "Neutral",
                "Input",
                "Output",
                "Calculation",
                "Check Cell",
                "Linked Cell",
                "Explanatory Text",
                "Heading 1",
                "Heading 2",
                "Note",
                "Warning Text",
                "Total",
                "20% - Accent 1",
                "20% - Accent 2",
                "20% - Accent 3",
                "20% - Accent 4",
                "20% - Accent 5",
                "20% - Accent 6",
                "40% - Accent 1",
                "40% - Accent 2",
                "40% - Accent 3",
                "40% - Accent 4",
                "40% - Accent 5",
                "40% - Accent 6",
                "60% - Accent 1",
                "60% - Accent 2",
                "60% - Accent 3",
                "60% - Accent 4",
                "60% - Accent 5",
                "60% - Accent 6",
                "Heading 3",
                "Heading 4",
                "Title",
                "Currency",
                "Currency [0]",
                "Comma",
                "Comma [0]",
                "Percent",
                "Hyperlink",
                "Followed Hyperlink");
    }

    [Fact]
    public void CellStylePreset_AccentDepthPresets_DifferByFillColorAndUseReadableFontAndBorder()
    {
        var presets = AccentDepthPresetData()
            .Select(row => (CellStylePreset)row[0])
            .ToArray();

        var diffs = presets.Select(CellStyleDiffPlanner.GetCellStylePresetDiff).ToList();

        diffs.Select(diff => diff.FillThemeColor).Should().OnlyHaveUniqueItems();
        diffs.Should().AllSatisfy(diff =>
        {
            diff.FillColor.Should().BeNull();
            diff.FillThemeColor.Should().NotBeNull();
            diff.FontColor.Should().Be(CellColor.Black);
            diff.BorderBottom.Should().NotBeNull();
            diff.BorderBottom!.Value.Style.Should().Be(BorderStyle.Thin);
        });
    }

    [Theory]
    [MemberData(nameof(AccentDepthPresetData))]
    public void CellStylePreset_AccentDepthPresets_ResolveFromWorkbookTheme(
        CellStylePreset preset,
        WorkbookThemeColorSlot slot,
        double expectedTint)
    {
        var theme = WorkbookTheme.Office
            .WithColor(WorkbookThemeColorSlot.Accent1, new CellColor(100, 150, 200))
            .WithColor(WorkbookThemeColorSlot.Accent2, new CellColor(40, 80, 120))
            .WithColor(WorkbookThemeColorSlot.Accent3, new CellColor(20, 60, 100))
            .WithColor(WorkbookThemeColorSlot.Accent4, new CellColor(10, 50, 90))
            .WithColor(WorkbookThemeColorSlot.Accent5, new CellColor(80, 20, 100))
            .WithColor(WorkbookThemeColorSlot.Accent6, new CellColor(30, 120, 60));

        var diff = CellStyleDiffPlanner.GetCellStylePresetDiff(preset, theme);

        diff.FillColor.Should().BeNull();
        diff.FillThemeColor.Should().Be(new WorkbookThemeColorReference(slot, expectedTint));
        diff.FillThemeColor!.Value.Resolve(theme).Should().Be(theme.ResolveColor(slot, expectedTint));
        diff.BorderBottom.Should().Be(new CellBorder(
            BorderStyle.Thin,
            theme.GetColor(slot),
            new WorkbookThemeColorReference(slot)));

        var appliedStyle = diff.ApplyTo(new CellStyle());
        var changedTheme = theme.WithColor(slot, new CellColor(215, 35, 95));
        appliedStyle.BorderBottom.ThemeColor.Should().Be(new WorkbookThemeColorReference(slot));
        appliedStyle.BorderBottom.ResolveColor(changedTheme).Should().Be(new CellColor(215, 35, 95));
        diff.FontColor.Should().Be(CellColor.Black);
    }

    public static IEnumerable<object[]> AccentDepthPresetData()
    {
        yield return [CellStylePreset.Accent1_20, WorkbookThemeColorSlot.Accent1, 0.8];
        yield return [CellStylePreset.Accent2_20, WorkbookThemeColorSlot.Accent2, 0.8];
        yield return [CellStylePreset.Accent3_20, WorkbookThemeColorSlot.Accent3, 0.8];
        yield return [CellStylePreset.Accent4_20, WorkbookThemeColorSlot.Accent4, 0.8];
        yield return [CellStylePreset.Accent5_20, WorkbookThemeColorSlot.Accent5, 0.8];
        yield return [CellStylePreset.Accent6_20, WorkbookThemeColorSlot.Accent6, 0.8];
        yield return [CellStylePreset.Accent1_40, WorkbookThemeColorSlot.Accent1, 0.6];
        yield return [CellStylePreset.Accent2_40, WorkbookThemeColorSlot.Accent2, 0.6];
        yield return [CellStylePreset.Accent3_40, WorkbookThemeColorSlot.Accent3, 0.6];
        yield return [CellStylePreset.Accent4_40, WorkbookThemeColorSlot.Accent4, 0.6];
        yield return [CellStylePreset.Accent5_40, WorkbookThemeColorSlot.Accent5, 0.6];
        yield return [CellStylePreset.Accent6_40, WorkbookThemeColorSlot.Accent6, 0.6];
        yield return [CellStylePreset.Accent1_60, WorkbookThemeColorSlot.Accent1, 0.4];
        yield return [CellStylePreset.Accent2_60, WorkbookThemeColorSlot.Accent2, 0.4];
        yield return [CellStylePreset.Accent3_60, WorkbookThemeColorSlot.Accent3, 0.4];
        yield return [CellStylePreset.Accent4_60, WorkbookThemeColorSlot.Accent4, 0.4];
        yield return [CellStylePreset.Accent5_60, WorkbookThemeColorSlot.Accent5, 0.4];
        yield return [CellStylePreset.Accent6_60, WorkbookThemeColorSlot.Accent6, 0.4];
    }
}
