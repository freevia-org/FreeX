using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Free.Shared.Ribbon;
using FreeW.App.Avalonia.Editing;
using FreeW.App.Presentation.Ribbon;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

public sealed class QuickStyleCatalogParityTests
{
    [Fact]
    public async Task Gallery_ListsFlaggedStylesAndRoutesCustomStyleWithoutRegisteredCommand()
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var document = TextDocument.CreateEmpty();
            document.Blocks[0] = new Paragraph("Example");
            var linked = StyleManager.CreateLinkedStyle(document, "Callout", "Normal",
                RunFormatting.Default, ParagraphFormatting.Default);
            var character = StyleManager.CreateStyle(document, "Code", null,
                RunFormatting.Default with { Bold = true }, ParagraphFormatting.Default, null, StyleType.Character);
            var hidden = StyleManager.CreateStyle(document, "Hidden", null,
                RunFormatting.Default, ParagraphFormatting.Default, quickFormat: false);
            var editor = new DocumentView();
            editor.LoadDocument(document);
            editor.MoveCaretToBlock(0, 0);

            var gallery = (StackPanel)DocumentStylesGallery.Build(editor, new RibbonCommandRegistry());
            var strip = (StackPanel)((ScrollViewer)((Border)gallery.Children[0]).Child!).Content!;
            var buttons = strip.Children.OfType<Button>().ToArray();
            buttons.Select(AutomationProperties.GetName).Should().Contain(["Callout", "Code"]);
            buttons.Select(AutomationProperties.GetName).Should().NotContain("Hidden");
            DocumentStylesGallery.GalleryEntries(document).Select(entry => entry.Id)
                .Should().NotContain(linked.LinkedStyleId!);
            document.Styles[hidden.Id].QuickFormat.Should().BeFalse();

            buttons.Single(button => AutomationProperties.GetName(button) == "Callout")
                .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            ((Paragraph)document.Blocks[0]).StyleId.Should().Be(linked.Id);
            editor.Undo();
            ((Paragraph)document.Blocks[0]).StyleId.Should().NotBe(linked.Id);

            editor.SetSelectionRangePublic(0, 0, 0, 7);
            buttons.Single(button => AutomationProperties.GetName(button) == "Code")
                .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            editor.GetCaretFormatting().Run.Bold.Should().BeTrue();
        });
        ran.Should().BeTrue();
    }

    [Fact]
    public async Task Gallery_ContextCommandsRespectBuiltInsAndAreUndoable()
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var document = TextDocument.CreateEmpty();
            document.Blocks[0] = new Paragraph("Example");
            var style = StyleManager.CreateStyle(document, "Callout", null,
                RunFormatting.Default, ParagraphFormatting.Default);
            var editor = new DocumentView();
            editor.LoadDocument(document);
            editor.MoveCaretToBlock(0, 0);
            editor.SetSelectionRangePublic(0, 0, 0, 7);
            editor.ToggleBold();

            var gallery = (StackPanel)DocumentStylesGallery.Build(editor, new RibbonCommandRegistry());
            var strip = (StackPanel)((ScrollViewer)((Border)gallery.Children[0]).Child!).Content!;
            var buttons = strip.Children.OfType<Button>().ToArray();
            var customMenu = buttons.Single(button => AutomationProperties.GetName(button) == "Callout").ContextMenu!;
            customMenu.Items.OfType<MenuItem>().Select(item => AutomationProperties.GetAutomationId(item))
                .Should().Equal(StyleGalleryPlanner.BuildContextMenu(document, style.Id).Select(item => item.AutomationId));
            var normalMenu = buttons.Single(button => AutomationProperties.GetName(button) == "Normal").ContextMenu!;
            normalMenu.Items.OfType<MenuItem>().Where(item => !item.IsEnabled).Should().HaveCount(2);

            DocumentStylesGallery.RunStyleCommand(editor, style.Id, StyleGalleryContextCommand.UpdateToMatchSelection)
                .GetAwaiter().GetResult();
            document.Styles[style.Id].Run.Bold.Should().BeTrue();
            editor.Undo();
            document.Styles[style.Id].Run.Bold.Should().BeFalse();

            DocumentStylesGallery.RunStyleCommand(editor, style.Id, StyleGalleryContextCommand.RemoveFromGallery)
                .GetAwaiter().GetResult();
            DocumentStylesGallery.GalleryEntries(document).Select(entry => entry.Id).Should().NotContain(style.Id);
            editor.Undo();
            DocumentStylesGallery.GalleryEntries(document).Select(entry => entry.Id).Should().Contain(style.Id);

            DocumentStylesGallery.RunStyleCommand(editor, style.Id, StyleGalleryContextCommand.Delete)
                .GetAwaiter().GetResult();
            document.Styles.Should().NotContainKey(style.Id);
            editor.Undo();
            document.Styles.Should().ContainKey(style.Id);
        });
        ran.Should().BeTrue();
    }
}
