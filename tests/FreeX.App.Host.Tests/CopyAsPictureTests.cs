using System.IO;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using FluentAssertions;
using Free.Shared.AppServices;
using Free.Shared.Ribbon;

namespace FreeX.App.Host.Tests;

public sealed class CopyAsPictureTests
{
    [Fact]
    public void HomeCopyDropdown_ExposesBothPictureCommands()
    {
        var copy = HomeRibbonDefinition.HomeTab()
            .Groups.Single(group => group.Id == "HomeClipboardGroup")
            .Controls.Single(control => control.CommandId.Value == "Copy");

        copy.Should().BeOfType<RibbonSplitButton>()
            .Which.Menu.Items.Should().Contain(item =>
                item.CommandId.HasValue && item.CommandId.Value.Value == "Copy as Picture (As Printed)")
            .And.Contain(item =>
                item.CommandId.HasValue && item.CommandId.Value.Value == "Copy as Picture (As Shown on Screen)");
        FreeXRibbonCommandCatalog.TryGet("Copy as Picture (As Printed)", out _).Should().BeTrue();
        FreeXRibbonCommandCatalog.TryGet("Copy as Picture (As Shown on Screen)", out _).Should().BeTrue();
        FreeXRibbonHandlerMap.Handlers.Should().ContainKey("Copy as Picture (As Shown on Screen)");
    }

    [Fact]
    public void PrintedBitmapRenderer_CompositesOnlyRequestedGridPagesVertically()
    {
        StaTestRunner.Run(() =>
        {
            var document = new FixedDocument();
            AddPage(document, width: 20, height: 12, Brushes.Red);
            AddPage(document, width: 24, height: 10, Brushes.Blue);

            var image = MainWindow.RenderPrintPagesAsCompositePng(document, gridPageCount: 2);

            image.Should().NotBeNull();
            image!.PixelWidth.Should().Be(24);
            image.PixelHeight.Should().Be(22);
            using var stream = new MemoryStream(image.PngBytes);
            var decoded = BitmapFrame.Create(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
            decoded.PixelWidth.Should().Be(24);
            decoded.PixelHeight.Should().Be(22);
        });
    }

    private static void AddPage(FixedDocument document, double width, double height, Brush fill)
    {
        var page = new FixedPage { Width = width, Height = height, Background = Brushes.White };
        page.Children.Add(new System.Windows.Shapes.Rectangle
        {
            Width = width,
            Height = height,
            Fill = fill,
        });
        var content = new PageContent();
        ((System.Windows.Markup.IAddChild)content).AddChild(page);
        document.Pages.Add(content);
    }
}
