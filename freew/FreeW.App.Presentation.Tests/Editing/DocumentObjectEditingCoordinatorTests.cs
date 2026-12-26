using System.IO;
using FreeW.App.Presentation.Editing;

namespace FreeW.App.Presentation.Tests.Editing;

public sealed class DocumentObjectEditingCoordinatorTests
{
    [Fact]
    public void InvalidTarget_DoesNotEnterUndoHistoryOrRaiseChanged()
    {
        var session = SessionWith(new Paragraph("body"));
        var changed = 0;
        session.Changed += () => changed++;

        var result = session.Objects.SetImageCrop(
            new DocumentObjectTarget(0, 99),
            0.1,
            0.2,
            0.3,
            0.4);

        result.Applied.Should().BeFalse();
        result.Kind.Should().Be(DocumentObjectKind.None);
        changed.Should().Be(0);
        session.Commands.CanUndo.Should().BeFalse();
    }

    [Fact]
    public void NestedImageSpecificMutation_IsRejectedWithoutHistory()
    {
        var image = new InlineImage([], 80, 40);
        var group = new DrawingGroup();
        group.Children.Add(image);
        group.ChildOffsets.Add((0, 0));
        var paragraph = new Paragraph();
        paragraph.Runs.Add(Run.FromDrawingGroup(group));
        var session = SessionWith(paragraph);

        var result = session.Objects.SetImageSize(
            new DocumentObjectTarget(0, 0, [0]),
            120,
            60);

        result.Applied.Should().BeFalse();
        (image.WidthPt, image.HeightPt).Should().Be((80, 40));
        session.Commands.CanUndo.Should().BeFalse();
    }

    [Fact]
    public void Group_IgnoresInlineObjectsWithoutEnteringHistory()
    {
        var paragraph = new Paragraph();
        paragraph.Runs.Add(Run.FromImage(new InlineImage([], 80, 40)));
        paragraph.Runs.Add(Run.FromImage(new InlineImage([], 60, 30)));
        var session = SessionWith(paragraph);

        var result = session.Objects.Group(
            [new DocumentObjectTarget(0, 0), new DocumentObjectTarget(0, 1)]);

        result.Applied.Should().BeFalse();
        paragraph.Runs.Count.Should().Be(2);
        session.Commands.CanUndo.Should().BeFalse();
    }

    [Fact]
    public void ImageShapeChartAndSmartArtMutations_ShareSessionHistoryAndUndoInOrder()
    {
        var image = new InlineImage([], 80, 40);
        var shape = new Shape(ShapeKind.Rectangle, 72, 36);
        var chart = new Chart();
        var smartArt = SmartArt.Create(SmartArtKind.List, ["One", "Two"]);
        var paragraph = new Paragraph();
        paragraph.Runs.Add(Run.FromImage(image));
        paragraph.Runs.Add(Run.FromShape(shape));
        paragraph.Runs.Add(Run.FromChart(chart));
        paragraph.Runs.Add(Run.FromSmartArt(smartArt));
        var session = SessionWith(paragraph);
        var changed = 0;
        session.Changed += () => changed++;

        session.Objects.SetImageCrop(new DocumentObjectTarget(0, 0), 0.1, 0.2, 0.3, 0.4)
            .Applied.Should().BeTrue();
        session.Objects.SetShapeFill(new DocumentObjectTarget(0, 1), "#112233")
            .Applied.Should().BeTrue();
        session.Objects.SetChartTitle(new DocumentObjectTarget(0, 2), "Revenue")
            .Applied.Should().BeTrue();
        session.Objects.SetSmartArtColor(new DocumentObjectTarget(0, 3), "colorful1")
            .Applied.Should().BeTrue();

        changed.Should().Be(4);
        image.CropLeft.Should().Be(0.1);
        shape.FillColorHex.Should().Be("#112233");
        chart.Title.Should().Be("Revenue");
        smartArt.ColorSchemeId.Should().Be("colorful1");

        session.Commands.Undo().Should().BeTrue();
        smartArt.ColorSchemeId.Should().BeNull();
        session.Commands.Undo().Should().BeTrue();
        chart.Title.Should().BeNull();
        session.Commands.Undo().Should().BeTrue();
        shape.FillColorHex.Should().BeNull();
        session.Commands.Undo().Should().BeTrue();
        image.HasCrop.Should().BeFalse();
        session.Commands.CanUndo.Should().BeFalse();
    }

    [Fact]
    public void ChartDesignPreviewSwitchAndCancelRestoreTheCompleteBaselineWithoutUndo()
    {
        var chart = new Chart
        {
            StyleId = ChartStyle.Catalog[6].Id,
            ColorSchemeId = ChartColorScheme.Catalog[6].Id,
            QuickLayoutId = ChartQuickLayout.Catalog[7].Id,
        };
        var paragraph = new Paragraph();
        paragraph.Runs.Add(Run.FromChart(chart));
        var session = SessionWith(paragraph);
        var target = new DocumentObjectTarget(0, 0);
        var changed = 0;
        session.Changed += () => changed++;

        session.ChartDesignPreview.PreviewStyle(target, ChartStyle.Catalog[1]).Should().BeTrue();
        chart.StyleId.Should().Be(ChartStyle.Catalog[1].Id);
        chart.ColorSchemeId.Should().Be(ChartColorScheme.Catalog[6].Id);

        session.ChartDesignPreview.PreviewColorScheme(target, ChartColorScheme.Catalog[1]).Should().BeTrue();
        chart.StyleId.Should().Be(ChartStyle.Catalog[6].Id, "each preview starts from the full captured baseline");
        chart.ColorSchemeId.Should().Be(ChartColorScheme.Catalog[1].Id);

        session.ChartDesignPreview.PreviewQuickLayout(target, ChartQuickLayout.Catalog[1]).Should().BeTrue();
        chart.ColorSchemeId.Should().Be(ChartColorScheme.Catalog[6].Id);
        chart.QuickLayoutId.Should().Be(ChartQuickLayout.Catalog[1].Id);

        session.ChartDesignPreview.Cancel().Should().Be(target);
        (chart.StyleId, chart.ColorSchemeId, chart.QuickLayoutId).Should().Be(
            (ChartStyle.Catalog[6].Id, ChartColorScheme.Catalog[6].Id, ChartQuickLayout.Catalog[7].Id));
        changed.Should().Be(0);
        session.Commands.CanUndo.Should().BeFalse();
    }

    [Fact]
    public void ChartDesignPreviewFreezesFirstTargetAndCommitsExactlyOneUndoEntry()
    {
        var firstChart = new Chart { StyleId = 3, ColorSchemeId = "colorful3", QuickLayoutId = 4 };
        var secondChart = new Chart { StyleId = 5, ColorSchemeId = "mono-blue", QuickLayoutId = 6 };
        var paragraph = new Paragraph();
        paragraph.Runs.Add(Run.FromChart(firstChart));
        paragraph.Runs.Add(Run.FromChart(secondChart));
        var session = SessionWith(paragraph);
        var firstTarget = new DocumentObjectTarget(0, 0);
        var secondTarget = new DocumentObjectTarget(0, 1);
        var committedScheme = ChartColorScheme.Catalog[5];
        var changed = 0;
        session.Changed += () => changed++;

        session.ChartDesignPreview.PreviewStyle(firstTarget, ChartStyle.Catalog[1]).Should().BeTrue();
        session.ChartDesignPreview.PreviewQuickLayout(secondTarget, ChartQuickLayout.Catalog[8]).Should().BeTrue();
        session.ChartDesignPreview.ActiveTarget.Should().Be(firstTarget);
        firstChart.QuickLayoutId.Should().Be(ChartQuickLayout.Catalog[8].Id);
        secondChart.QuickLayoutId.Should().Be(6);

        session.ChartDesignPreview.CommitColorScheme(secondTarget, committedScheme).Applied.Should().BeTrue();
        (firstChart.StyleId, firstChart.ColorSchemeId, firstChart.QuickLayoutId).Should().Be(
            (3, committedScheme.Id, 4));
        (secondChart.StyleId, secondChart.ColorSchemeId, secondChart.QuickLayoutId).Should().Be(
            (5, "mono-blue", 6));
        changed.Should().Be(1);
        session.Commands.CanUndo.Should().BeTrue();

        session.Commands.Undo().Should().BeTrue();
        (firstChart.StyleId, firstChart.ColorSchemeId, firstChart.QuickLayoutId).Should().Be(
            (3, "colorful3", 4));
        session.Commands.CanUndo.Should().BeFalse();
    }

    [Fact]
    public void LoadingAnotherDocumentCancelsAnActiveChartDesignPreview()
    {
        var chart = new Chart { StyleId = 4, ColorSchemeId = "colorful4", QuickLayoutId = 5 };
        var paragraph = new Paragraph();
        paragraph.Runs.Add(Run.FromChart(chart));
        var session = SessionWith(paragraph);

        session.ChartDesignPreview.PreviewStyle(
            new DocumentObjectTarget(0, 0),
            ChartStyle.Catalog[7]).Should().BeTrue();

        session.LoadDocument(TextDocument.CreateEmpty());

        (chart.StyleId, chart.ColorSchemeId, chart.QuickLayoutId).Should().Be((4, "colorful4", 5));
        session.ChartDesignPreview.HasActivePreview.Should().BeFalse();
    }

    [Fact]
    public void SmartArtDesignPreviewSwitchAndCancelRestoreTheCompleteBaselineWithoutUndo()
    {
        var smartArt = SmartArt.Create(SmartArtKind.Hierarchy, ["One", "Two"]);
        smartArt.LayoutId = "orgchart1";
        smartArt.ColorSchemeId = "accent3";
        smartArt.StyleId = "moderate1";
        var paragraph = new Paragraph();
        paragraph.Runs.Add(Run.FromSmartArt(smartArt));
        var session = SessionWith(paragraph);
        var target = new DocumentObjectTarget(0, 0);
        var changed = 0;
        session.Changed += () => changed++;

        var layout = SmartArtLayoutPreset.Catalog.First(item => item.Id == "process1");
        session.SmartArtDesignPreview.PreviewLayout(target, layout).Should().BeTrue();
        (smartArt.Kind, smartArt.LayoutId).Should().Be((SmartArtKind.Process, "process1"));

        var color = SmartArtColorScheme.Catalog[1];
        session.SmartArtDesignPreview.PreviewColorScheme(target, color).Should().BeTrue();
        (smartArt.Kind, smartArt.LayoutId).Should().Be(
            (SmartArtKind.Hierarchy, "orgchart1"),
            "each preview starts from the complete captured baseline");
        smartArt.ColorSchemeId.Should().Be(color.Id);

        var style = SmartArtStyle.Catalog[1];
        session.SmartArtDesignPreview.PreviewStyle(target, style).Should().BeTrue();
        smartArt.ColorSchemeId.Should().Be("accent3");
        smartArt.StyleId.Should().Be(style.Id);

        session.SmartArtDesignPreview.Cancel().Should().Be(target);
        (smartArt.Kind, smartArt.LayoutId, smartArt.ColorSchemeId, smartArt.StyleId).Should().Be(
            (SmartArtKind.Hierarchy, "orgchart1", "accent3", "moderate1"));
        changed.Should().Be(0);
        session.Commands.CanUndo.Should().BeFalse();
    }

    [Fact]
    public void SmartArtDesignPreviewFreezesFirstTargetAndCommitsExactlyOneUndoEntry()
    {
        var first = SmartArt.Create(SmartArtKind.List, ["First"]);
        first.LayoutId = "list1";
        first.ColorSchemeId = "colorful1";
        first.StyleId = "flat1";
        var second = SmartArt.Create(SmartArtKind.Process, ["Second"]);
        second.LayoutId = "process1";
        second.ColorSchemeId = "colorful2";
        second.StyleId = "subtle1";
        var paragraph = new Paragraph();
        paragraph.Runs.Add(Run.FromSmartArt(first));
        paragraph.Runs.Add(Run.FromSmartArt(second));
        var session = SessionWith(paragraph);
        var firstTarget = new DocumentObjectTarget(0, 0);
        var secondTarget = new DocumentObjectTarget(0, 1);
        var committedStyle = SmartArtStyle.Catalog[5];
        var changed = 0;
        session.Changed += () => changed++;

        session.SmartArtDesignPreview.PreviewColorScheme(
            firstTarget,
            SmartArtColorScheme.Catalog[2]).Should().BeTrue();
        session.SmartArtDesignPreview.PreviewLayout(
            secondTarget,
            SmartArtLayoutPreset.Catalog[3]).Should().BeTrue();
        session.SmartArtDesignPreview.ActiveTarget.Should().Be(firstTarget);
        first.LayoutId.Should().Be(SmartArtLayoutPreset.Catalog[3].Id);
        second.LayoutId.Should().Be("process1");

        session.SmartArtDesignPreview.CommitStyle(secondTarget, committedStyle).Applied.Should().BeTrue();
        (first.Kind, first.LayoutId, first.ColorSchemeId, first.StyleId).Should().Be(
            (SmartArtKind.List, "list1", "colorful1", committedStyle.Id));
        (second.Kind, second.LayoutId, second.ColorSchemeId, second.StyleId).Should().Be(
            (SmartArtKind.Process, "process1", "colorful2", "subtle1"));
        changed.Should().Be(1);
        session.Commands.CanUndo.Should().BeTrue();

        session.Commands.Undo().Should().BeTrue();
        (first.Kind, first.LayoutId, first.ColorSchemeId, first.StyleId).Should().Be(
            (SmartArtKind.List, "list1", "colorful1", "flat1"));
        session.Commands.CanUndo.Should().BeFalse();
    }

    [Fact]
    public void LoadingAnotherDocumentCancelsAnActiveSmartArtDesignPreview()
    {
        var smartArt = SmartArt.Create(SmartArtKind.List, ["One"]);
        smartArt.LayoutId = "list1";
        smartArt.ColorSchemeId = "colorful1";
        smartArt.StyleId = "flat1";
        var paragraph = new Paragraph();
        paragraph.Runs.Add(Run.FromSmartArt(smartArt));
        var session = SessionWith(paragraph);

        session.SmartArtDesignPreview.PreviewStyle(
            new DocumentObjectTarget(0, 0),
            SmartArtStyle.Catalog[4]).Should().BeTrue();

        session.LoadDocument(TextDocument.CreateEmpty());

        (smartArt.Kind, smartArt.LayoutId, smartArt.ColorSchemeId, smartArt.StyleId).Should().Be(
            (SmartArtKind.List, "list1", "colorful1", "flat1"));
        session.SmartArtDesignPreview.HasActivePreview.Should().BeFalse();
    }

    [Fact]
    public void NestedShapeMutation_PreservesFullChildPathAndUndo()
    {
        var nestedShape = new Shape(ShapeKind.Rectangle, 30, 20);
        var inner = new DrawingGroup();
        inner.Children.Add(nestedShape);
        inner.Children.Add(new InlineImage([], 10, 10));
        inner.ChildOffsets.Add((1, 2));
        inner.ChildOffsets.Add((3, 4));
        var outer = new DrawingGroup();
        outer.Children.Add(new InlineImage([], 12, 12));
        outer.Children.Add(inner);
        outer.ChildOffsets.Add((5, 6));
        outer.ChildOffsets.Add((7, 8));
        var paragraph = new Paragraph();
        paragraph.Runs.Add(Run.FromDrawingGroup(outer));
        var session = SessionWith(paragraph);
        var target = new DocumentObjectTarget(0, 0, [1, 0]);

        var result = session.Objects.SetShapeKind(target, ShapeKind.Ellipse);

        result.Should().Be(new DocumentObjectEditResult(true, target, DocumentObjectKind.Shape));
        nestedShape.Kind.Should().Be(ShapeKind.Ellipse);
        session.Commands.Undo().Should().BeTrue();
        nestedShape.Kind.Should().Be(ShapeKind.Rectangle);
        session.Commands.CanUndo.Should().BeFalse();
    }

    [Fact]
    public void ShapePosition_ResolvesDirectPlacementAndNestedGroupOffset()
    {
        var direct = new Shape(ShapeKind.Rectangle, 30, 20)
        {
            Placement = new FloatingPlacement
            {
                HorizontalOffsetPt = 12,
                VerticalOffsetPt = 18,
                HorizontalAnchor = HorizontalAnchor.Page,
                VerticalAnchor = VerticalAnchor.Margin,
            },
        };
        var nested = new Shape(ShapeKind.Ellipse, 10, 10);
        var group = new DrawingGroup();
        group.Children.Add(nested);
        group.ChildOffsets.Add((7, 9));
        var paragraph = new Paragraph();
        paragraph.Runs.Add(Run.FromShape(direct));
        paragraph.Runs.Add(Run.FromDrawingGroup(group));
        var session = SessionWith(paragraph);

        session.Objects.GetShapePosition(new DocumentObjectTarget(0, 0)).Should().Be(
            new DocumentShapePositionPlan(12, 18, HorizontalAnchor.Page, VerticalAnchor.Margin, false));
        session.Objects.GetShapePosition(new DocumentObjectTarget(0, 1, [0])).Should().Be(
            new DocumentShapePositionPlan(7, 9, HorizontalAnchor.Column, VerticalAnchor.Paragraph, true));
    }

    [Fact]
    public void WordArtResizeAndMove_RestoresOptionalBoundsAndPlacementOnUndo()
    {
        var art = new WordArt("Title")
        {
            HeightPt = 45,
            Placement = new FloatingPlacement { Wrapping = ImageWrapping.Square, HorizontalOffsetPt = 10, VerticalOffsetPt = 20 }
        };
        var paragraph = new Paragraph();
        paragraph.Runs.Add(Run.FromWordArt(art));
        var session = SessionWith(paragraph);
        var target = new DocumentObjectTarget(0, 0);

        session.Objects.ResizeAndMove(target, 180, 70, 3, -2).Applied.Should().BeTrue();
        (art.WidthPt, art.HeightPt).Should().Be((180, 70));
        (art.Placement.HorizontalOffsetPt, art.Placement.VerticalOffsetPt).Should().Be((13, 18));
        session.Commands.Undo().Should().BeTrue();
        art.WidthPt.Should().BeNull();
        art.HeightPt.Should().Be(45);
        (art.Placement.HorizontalOffsetPt, art.Placement.VerticalOffsetPt).Should().Be((10, 20));
        session.Commands.Redo().Should().BeTrue();
        (art.WidthPt, art.HeightPt).Should().Be((180, 70));
    }

    [Fact]
    public void ResizeAndMoveFloatingImage_IsOneUndoableEdit()
    {
        var image = new InlineImage([], 80, 40)
        {
            Wrapping = ImageWrapping.Square,
            HorizontalOffsetPt = 10,
            VerticalOffsetPt = 20
        };
        var paragraph = new Paragraph();
        paragraph.Runs.Add(Run.FromImage(image));
        var session = SessionWith(paragraph);
        var changed = 0;
        session.Changed += () => changed++;

        session.Objects.ResizeAndMove(
                new DocumentObjectTarget(0, 0),
                120,
                60,
                3,
                -2)
            .Applied.Should().BeTrue();

        changed.Should().Be(1);
        (image.WidthPt, image.HeightPt).Should().Be((120, 60));
        (image.HorizontalOffsetPt, image.VerticalOffsetPt).Should().Be((13, 18));

        session.Commands.Undo().Should().BeTrue();
        (image.WidthPt, image.HeightPt).Should().Be((80, 40));
        (image.HorizontalOffsetPt, image.VerticalOffsetPt).Should().Be((10, 20));
        session.Commands.CanUndo.Should().BeFalse();
    }

    [Fact]
    public void RotateBy_UsesSharedDeltaSemanticsAndUndo()
    {
        var chart = new Chart
        {
            RotationAngle = 350,
            Placement = new FloatingPlacement { Wrapping = ImageWrapping.Square }
        };
        var paragraph = new Paragraph();
        paragraph.Runs.Add(Run.FromChart(chart));
        var session = SessionWith(paragraph);

        session.Objects.RotateBy(new DocumentObjectTarget(0, 0), 20)
            .Applied.Should().BeTrue();

        chart.RotationAngle.Should().Be(10);
        session.Commands.Undo().Should().BeTrue();
        chart.RotationAngle.Should().Be(350);
    }

    [Fact]
    public void ShapeWrapAndRotation_UseCanonicalCommandsAndUndo()
    {
        var shape = new Shape(ShapeKind.Rectangle, 72, 36);
        var paragraph = new Paragraph();
        paragraph.Runs.Add(Run.FromShape(shape));
        var session = SessionWith(paragraph);
        var target = new DocumentObjectTarget(0, 0);

        session.Objects.SetWrap(target, ImageWrapping.Square).Applied.Should().BeTrue();
        shape.Placement.Should().NotBeNull();
        shape.Placement!.Wrapping.Should().Be(ImageWrapping.Square);

        session.Objects.SetRotation(target, 90, flipH: true, flipV: false)
            .Applied.Should().BeTrue();
        shape.RotationAngle.Should().Be(90);
        shape.FlipH.Should().BeTrue();
        shape.FlipV.Should().BeFalse();

        session.Commands.Undo().Should().BeTrue();
        shape.RotationAngle.Should().Be(0);
        shape.FlipH.Should().BeFalse();
        session.Commands.Undo().Should().BeTrue();
        shape.Placement.Wrapping.Should().Be(ImageWrapping.Inline);
    }

    [Fact]
    public void EmbeddedObjectSize_CanBeResizedAndUndone()
    {
        var embedded = EmbeddedObject.Create(
            new byte[] { 1, 2, 3 },
            "Excel.Sheet.12",
            widthPt: 96,
            heightPt: 96);
        var paragraph = new Paragraph();
        paragraph.Runs.Add(Run.FromEmbeddedObject(embedded));
        var session = SessionWith(paragraph);
        var target = new DocumentObjectTarget(0, 0);

        var result = session.Objects.SetSize(target, 200, 150);

        result.Applied.Should().BeTrue();
        result.Kind.Should().Be(DocumentObjectKind.EmbeddedObject);
        (embedded.WidthPt, embedded.HeightPt).Should().Be((200, 150));

        session.Commands.Undo().Should().BeTrue();
        (embedded.WidthPt, embedded.HeightPt).Should().Be((96, 96));
        session.Commands.CanUndo.Should().BeFalse();
    }

    [Fact]
    public void EmbeddedObjectWrapPositionAndRotation_StayUnsupportedWithoutPollutingUndo()
    {
        // Sibling no-regression check: EmbeddedObject now resolves (so it can be resized), but it
        // carries no FloatingPlacement/RotationAngle, so wrap/position/rotation must keep declining
        // rather than pushing an inert no-op onto the undo stack (those commands don't override
        // IDocumentCommand.HasEffect, so a "successful" no-op Apply would otherwise still be undoable).
        var embedded = EmbeddedObject.Create(
            new byte[] { 1, 2, 3 },
            "Excel.Sheet.12",
            widthPt: 96,
            heightPt: 96);
        var paragraph = new Paragraph();
        paragraph.Runs.Add(Run.FromEmbeddedObject(embedded));
        var session = SessionWith(paragraph);
        var target = new DocumentObjectTarget(0, 0);

        session.Objects.SetWrap(target, ImageWrapping.Square).Applied.Should().BeFalse();
        session.Objects
            .SetPosition(target, 10, 20, HorizontalAnchor.Column, VerticalAnchor.Paragraph)
            .Applied.Should().BeFalse();
        session.Objects.SetRotation(target, 90, flipH: true, flipV: false).Applied.Should().BeFalse();

        session.Commands.CanUndo.Should().BeFalse();
    }

    private static DocumentEditingSession SessionWith(Paragraph paragraph)
    {
        var document = new TextDocument();
        document.Blocks.Add(paragraph);
        var session = new DocumentEditingSession();
        session.LoadDocument(document);
        return session;
    }
}

public sealed class DocumentObjectEditingOwnershipSourceTests
{
    private static readonly string[] MigratedCommandTypes =
    [
        "SetImageSizeCommand",
        "SetImageAltTextCommand",
        "SetImageRotationCommand",
        "SetImageCropCommand",
        "SetImageAdjustCommand",
        "SetImageBorderCommand",
        "SetImageEffectCommand",
        "SetImageRecolorCommand",
        "SetImageArtisticEffectCommand",
        "SetImageStyleCommand",
        "ResetImageSizeCommand",
        "SetImagePositionCommand",
        "NudgeImagePositionCommand",
        "SetShapeKindCommand",
        "SetShapeCustomGeometryCommand",
        "MoveShapeEditPointCommand",
        "SetShapeFillCommand",
        "SetShapeOutlineCommand",
        "SetShapeSizeCommand",
        "SetShapeAltTextCommand",
        "SetShapeTextDirectionCommand",
        "SetShapeTextParagraphAlignmentCommand",
        "ApplyShapeStyleCommand",
        "SetShapeExtendedFillCommand",
        "SetShapeEffectsCommand",
        "SetShapePositionCommand",
        "SetChartKindCommand",
        "SetChartStyleCommand",
        "SetChartColorSchemeCommand",
        "SetChartQuickLayoutCommand",
        "SetChartLegendCommand",
        "SetChartTitleCommand",
        "SetChartAxisTitlesCommand",
        "ReplaceChartDataCommand",
        "SetSmartArtLayoutCommand",
        "SetSmartArtColorCommand",
        "SetSmartArtStyleCommand",
        "MutateSmartArtStructureCommand",
        "ReplaceSmartArtContentCommand",
        "SetFloatingPositionCommand",
        "SetFloatingSizeCommand",
        "SetFloatingWrapCommand",
        "SetFloatingRotationCommand",
        "SetDrawingGroupChildPositionCommand",
        "SetDrawingGroupChildSizeCommand",
        "SetDrawingGroupChildRotationCommand",
        "ChangeDrawingGroupChildZOrderCommand",
        "ChangeZOrderCommand",
        "GroupFloatingObjectsCommand",
        "UngroupFloatingObjectsCommand",
        "ArrangeFloatingObjectsCommand"
    ];

    [Fact]
    public void Renderers_ResolveNativeTargetsButDoNotConstructMigratedObjectCommands()
    {
        var wpf = ReadSource("freew", "FreeW.App.Host", "Editing", "DocumentView.cs");
        var avalonia = ReadSource("freew", "FreeW.App.Avalonia", "Editing", "DocumentView.cs");
        var coordinator = ReadSource(
            "freew",
            "FreeW.App.Presentation",
            "Editing",
            "DocumentObjectEditingCoordinator.cs");

        foreach (var renderer in new[] { wpf, avalonia })
        {
            renderer.Should().Contain("_editingSession.Objects");
            renderer.Should().Contain("ObjectEdits.");
            foreach (var commandType in MigratedCommandTypes)
                renderer.Should().NotContain($"new {commandType}(");
        }

        coordinator.Should().Contain("public sealed class DocumentObjectEditingCoordinator");
        coordinator.Should().Contain("_session.Commands.Execute(command)");
        coordinator.Should().Contain("new SetImageCropCommand(");
        coordinator.Should().Contain("new SetShapeFillCommand(");
        coordinator.Should().Contain("new SetChartKindCommand(");
        coordinator.Should().Contain("new SetSmartArtLayoutCommand(");
        coordinator.Should().Contain("new SetFloatingRotationCommand(");

        avalonia.Should().Contain("new SetShapeTextRunCommand(");
        avalonia.Should().Contain("TryGetShapeTextTarget(");
        wpf.Should().Contain("SelectedImageLocation()");
        wpf.Should().Contain("SelectedShapeLocation()");
    }

    private static string ReadSource(params string[] parts)
    {
        var root = TestWorkspaceFileLocator.FindDirectoryContainingFileFromBaseDirectory("FreeW.slnx");
        return File.ReadAllText(parts.Aggregate(root, Path.Combine));
    }
}
