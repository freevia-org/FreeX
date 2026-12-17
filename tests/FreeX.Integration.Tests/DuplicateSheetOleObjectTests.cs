using System.IO;
using FluentAssertions;
using FreeX.Core.Commands;
using FreeX.Core.IO;
using FreeX.Core.Model;

namespace FreeX.Integration.Tests;

public sealed class DuplicateSheetOleObjectTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void DuplicateSheet_PreservesIndependentOleAndMixedOrderThroughUndoAndSave(bool loadFirst)
    {
        var workbook = new Workbook("OleCopy");
        var sheet = workbook.AddSheet("Source");
        var shape = new DrawingShapeModel
        {
            Anchor = new CellAddress(sheet.Id, 1, 1), Width = 60, Height = 30
        };
        sheet.DrawingShapes.Add(shape);
        var preview = Convert.FromBase64String(
            "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+/p9sAAAAASUVORK5CYII=");
        var ole = new OleObjectModel
        {
            ProgId = OlePackagePayloadBuilder.ProgId,
            FileName = "sample.dat",
            EmbeddedPackageBytes = OlePackagePayloadBuilder.Create("sample.dat", "sample.dat", [1, 2, 3]),
            PreviewImageBytes = preview,
            PreviewContentType = "image/png",
            DisplayAsIcon = true,
            Anchor = new DrawingAnchorRange(new DrawingAnchorPoint(1, 0, 1, 0), new DrawingAnchorPoint(3, 0, 3, 0))
        };
        sheet.OleObjects.Add(ole);
        sheet.DrawingObjectZOrder.Add(new DrawingObjectZOrderEntry(SelectionPaneObjectKind.OleObject, ole.Id));
        sheet.DrawingObjectZOrder.Add(new DrawingObjectZOrderEntry(SelectionPaneObjectKind.Shape, shape.Id));
        var adapter = new XlsxFileAdapter();
        if (loadFirst)
        {
            using var initial = new MemoryStream();
            adapter.Save(workbook, initial);
            initial.Position = 0;
            workbook = adapter.Load(initial);
            XlsxFileAdapter.TryPrepareLoadedPackageSnapshotForEdit(workbook, out var reason).Should().BeTrue(reason);
            sheet = workbook.Sheets[0];
            ole = sheet.OleObjects.Should().ContainSingle().Subject;
        }

        var sourceOrder = DrawingObjectZOrder.GetNormalizedOrder(sheet).Select(e => e.Kind).ToArray();
        var ctx = new TestCommandContext(workbook);
        var duplicate = new DuplicateSheetCommand(sheet.Id, "Copy");
        duplicate.Apply(ctx).Success.Should().BeTrue();
        var copy = workbook.Sheets[1];
        var copiedOle = copy.OleObjects.Should().ContainSingle().Subject;
        copiedOle.Id.Should().NotBe(ole.Id);
        copiedOle.Anchor.Should().Be(ole.Anchor);
        DrawingObjectZOrder.GetNormalizedOrder(copy).Select(e => e.Kind)
            .Should().Equal(sourceOrder);
        copiedOle.IsVisible = false;
        ole.IsVisible.Should().BeTrue();
        copiedOle.PreviewImageBytes.Should().NotBeNullOrEmpty();
        ole.PreviewImageBytes.Should().NotBeNullOrEmpty();
        if (!loadFirst)
        {
            copiedOle.EmbeddedPackageBytes.Should().NotBeNullOrEmpty();
            copiedOle.EmbeddedPackageBytes.Should().NotBeSameAs(ole.EmbeddedPackageBytes);
        }
        if (copiedOle.PreviewImageBytes is { Length: > 0 } copiedPreview &&
            ole.PreviewImageBytes is { Length: > 0 } sourcePreview)
        {
            copiedPreview.Should().NotBeSameAs(sourcePreview);
            copiedPreview[0] ^= 1;
            sourcePreview[0].Should().Be(preview[0]);
            copiedPreview[0] ^= 1;
        }
        copiedOle.IsVisible = true;
        using (var saved = new MemoryStream())
        {
            adapter.Save(workbook, saved);
            saved.Position = 0;
            var reloaded = adapter.Load(saved);
            reloaded.Sheets.Should().HaveCount(2);
            reloaded.Sheets[0].OleObjects.Should().ContainSingle();
            reloaded.Sheets[1].OleObjects.Should().ContainSingle();
            var savedSourceOrder = DrawingObjectZOrder.GetNormalizedOrder(reloaded.Sheets[0]).Select(e => e.Kind).ToArray();
            DrawingObjectZOrder.GetNormalizedOrder(reloaded.Sheets[1]).Select(e => e.Kind)
                .Should().Equal(savedSourceOrder);
        }
        duplicate.Revert(ctx);
        workbook.Sheets.Should().ContainSingle();
        duplicate.Apply(ctx).Success.Should().BeTrue();
        workbook.Sheets[1].OleObjects.Should().ContainSingle().Which.Id.Should().NotBe(ole.Id);
    }
}
