using Avalonia;
using FreeW.App.Avalonia.Editing;
using FreeW.App.Presentation.Dialogs;
using FreeW.App.Presentation.Ribbon;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

public sealed class HeaderFooterMultilevelListTests
{
    [Theory]
    [InlineData(HeaderFooterSlotKind.Header)]
    [InlineData(HeaderFooterSlotKind.Footer)]
    public async Task DefinitionAppliesToSelectedStoryAndUndoesAsOneEdit(HeaderFooterSlotKind slot)
    {
        Assert.True(await HeadlessUiThread.Run(() =>
        {
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            var body = new Paragraph("Body");
            document.Blocks.Add(body);
            var story = new HeaderFooter("First");
            story.Paragraphs.Add(new Paragraph("Second")
            {
                Formatting = ParagraphFormatting.Default with { ListLevel = 1 }
            });
            HeaderFooterDialogPlanner.SetSlot(document.FinalSectionHeadersFooters, slot, story);
            var view = new DocumentView();
            view.LoadDocument(document);
            view.Measure(new Size(900, 3000));
            view.EditHeaderFooterSlot(slot);
            view.SelectAll();
            var formats = MultiLevelListFormat.DecimalNumberFormats.ToArray();
            formats[0] = ListNumberFormat.UpperRoman;
            formats[1] = ListNumberFormat.LowerLetter;

            view.ApplyMultiLevelListDefinition(new MultilevelListDefinition(2, 4, 7, formats));

            Assert.Equal(ListKind.MultiLevel, story.Paragraphs[0].Formatting.ListKind);
            Assert.Equal(4, story.Paragraphs[0].Formatting.ListStartOverride);
            Assert.Equal(7, story.Paragraphs[1].Formatting.ListStartOverride);
            Assert.Equal(ListNumberFormat.UpperRoman, document.MultiLevelList.NumberFormats[0]);
            Assert.Equal(ListKind.None, body.Formatting.ListKind);
            view.Undo();
            Assert.All(story.Paragraphs, p => Assert.Equal(ListKind.None, p.Formatting.ListKind));
            Assert.Equal(ListNumberFormat.Decimal, document.MultiLevelList.NumberFormats[0]);
            view.Redo();
            Assert.Equal(7, story.Paragraphs[1].Formatting.ListStartOverride);
            Assert.Equal(ListNumberFormat.UpperRoman, document.MultiLevelList.NumberFormats[0]);
        }));
    }

    [Fact]
    public async Task ProtectedStoryDoesNotChangeDocumentOrNumberFormats()
    {
        Assert.True(await HeadlessUiThread.Run(() =>
        {
            var document = TextDocument.CreateEmpty();
            var story = new HeaderFooter("Header");
            document.FinalSectionHeadersFooters.Header = story;
            var view = new DocumentView();
            view.LoadDocument(document);
            view.Measure(new Size(900, 3000));
            view.EditHeaderFooterSlot(HeaderFooterSlotKind.Header);
            view.SetProtection(ProtectionMode.ReadOnly);
            var formats = MultiLevelListFormat.DecimalNumberFormats.ToArray();
            formats[0] = ListNumberFormat.UpperRoman;

            view.ApplyMultiLevelListDefinition(new MultilevelListDefinition(2, 4, 7, formats));

            Assert.Equal(ListKind.None, story.Paragraphs[0].Formatting.ListKind);
            Assert.Equal(ListNumberFormat.Decimal, document.MultiLevelList.NumberFormats[0]);
        }));
    }
}
