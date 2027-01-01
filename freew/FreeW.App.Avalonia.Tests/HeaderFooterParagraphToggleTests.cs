using Avalonia;
using Avalonia.Input;
using FreeW.App.Avalonia.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

public sealed class HeaderFooterParagraphToggleTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Border_toggle_formats_selected_story_paragraphs_and_undoes(bool footer)
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var (document, view) = CreateView(footer);
            HeaderFooter Story() => (footer
                ? document.FinalSectionHeadersFooters.Footer
                : document.FinalSectionHeadersFooters.Header)!;
            Story().Paragraphs[0].Formatting = Story().Paragraphs[0].Formatting with
            {
                ShadingColorHex = "#123456",
                ShadingPattern = ShadingPattern.Pct25
            };
            view.PlaceCaretInHeaderFooter(footer, 0, 0);
            view.SimulateKeyForTest(Key.End, shift: true, control: true);
            var selected = view.SelectedText;

            view.ToggleParagraphBorder("#ABCDEF", 1.5);
            Assert.All(Story().Paragraphs, p => Assert.Equal(new ParagraphBorder("#ABCDEF", 1.5), p.Formatting.Border));
            Assert.Equal(ShadingPattern.Pct25, Story().Paragraphs[0].Formatting.ShadingPattern);
            Assert.Equal(selected, view.SelectedText);
            Assert.Null(((Paragraph)document.Blocks[0]).Formatting.Border);
            view.Undo();
            Assert.All(Story().Paragraphs, p => Assert.Null(p.Formatting.Border));
            Assert.Equal(ShadingPattern.Pct25, Story().Paragraphs[0].Formatting.ShadingPattern);
            view.Redo();
            Assert.All(Story().Paragraphs, p => Assert.NotNull(p.Formatting.Border));
            view.ToggleParagraphBorder();
            Assert.All(Story().Paragraphs, p => Assert.Null(p.Formatting.Border));
        });
        Assert.True(ran);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Shading_toggle_uses_selected_story_and_restores_patterns_on_undo(bool footer)
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var (document, view) = CreateView(footer);
            HeaderFooter Story() => (footer
                ? document.FinalSectionHeadersFooters.Footer
                : document.FinalSectionHeadersFooters.Header)!;
            Story().Paragraphs[0].Formatting = Story().Paragraphs[0].Formatting with
            {
                ShadingColorHex = "#123456",
                ShadingPattern = ShadingPattern.Pct50
            };
            view.PlaceCaretInHeaderFooter(footer, 0, 0);
            view.SimulateKeyForTest(Key.End, shift: true, control: true);
            var selected = view.SelectedText;

            view.ToggleParagraphShading("#ABCDEF");
            Assert.All(Story().Paragraphs, p => Assert.Equal("#ABCDEF", p.Formatting.ShadingColorHex));
            Assert.Equal(selected, view.SelectedText);
            Assert.Null(((Paragraph)document.Blocks[0]).Formatting.ShadingColorHex);
            view.Undo();
            Assert.Equal("#123456", Story().Paragraphs[0].Formatting.ShadingColorHex);
            Assert.Equal(ShadingPattern.Pct50, Story().Paragraphs[0].Formatting.ShadingPattern);
            Assert.Null(Story().Paragraphs[1].Formatting.ShadingColorHex);
            view.Redo();
            view.ToggleParagraphShading("#abcdef");
            Assert.All(Story().Paragraphs, p => Assert.Null(p.Formatting.ShadingColorHex));
        });
        Assert.True(ran);
    }

    [Fact]
    public async Task Protected_story_rejects_both_toggles()
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var (document, view) = CreateView(false);
            view.PlaceCaretInHeaderFooter(false, 0, 0);
            view.SetMarkedAsFinal(true);
            view.ToggleParagraphBorder();
            view.ToggleParagraphShading("#ABCDEF");
            Assert.All(document.FinalSectionHeadersFooters.Header!.Paragraphs, p =>
            {
                Assert.Null(p.Formatting.Border);
                Assert.Null(p.Formatting.ShadingColorHex);
            });
            Assert.False(view.CanUndo);
        });
        Assert.True(ran);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task Inherited_decoration_can_be_disabled_and_tracked(bool footer, bool shading)
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var (document, view) = CreateView(footer);
            var story = (footer ? document.FinalSectionHeadersFooters.Footer : document.FinalSectionHeadersFooters.Header)!;
            document.Styles["Decor"] = new DocumentStyle
            {
                Id = "Decor", Name = "Decor", Type = StyleType.Paragraph,
                Paragraph = ParagraphFormatting.Default with
                {
                    Border = new ParagraphBorder("#123456", 1),
                    ShadingColorHex = "#123456", ShadingPattern = ShadingPattern.Pct25
                }
            };
            var paragraph = story.Paragraphs[0];
            paragraph.StyleId = "Decor";
            document.TrackRevisions = true;
            view.PlaceCaretInHeaderFooter(footer, 0, 0);

            void Toggle()
            {
                if (shading) view.ToggleParagraphShading("#123456");
                else view.ToggleParagraphBorder();
            }

            Toggle();
            Assert.NotNull(paragraph.ParagraphFormatRevision);
            Assert.Equal(ParagraphFormatting.Default, paragraph.ParagraphFormatRevision!.PreviousParagraphFormatting);
            var off = FreeW.App.Presentation.DocumentView.DocumentParagraphFormattingResolver.Resolve(document, paragraph);
            if (shading) Assert.Null(off.ShadingColorHex);
            else Assert.Null(off.Border);
            Assert.NotNull(document.Styles["Decor"].Paragraph.Border);
            view.Undo();
            Assert.Null(paragraph.ParagraphFormatRevision);
            var restored = FreeW.App.Presentation.DocumentView.DocumentParagraphFormattingResolver.Resolve(document, paragraph);
            Assert.NotNull(restored.Border);
            Assert.Equal("#123456", restored.ShadingColorHex);
            view.Redo();
            Assert.NotNull(paragraph.ParagraphFormatRevision);
            Assert.True(view.RejectAllRevisions());
            Assert.Null(paragraph.ParagraphFormatRevision);
            restored = FreeW.App.Presentation.DocumentView.DocumentParagraphFormattingResolver.Resolve(document, paragraph);
            Assert.NotNull(restored.Border);
            Assert.Equal("#123456", restored.ShadingColorHex);

            Toggle();
            Toggle();
            var on = FreeW.App.Presentation.DocumentView.DocumentParagraphFormattingResolver.Resolve(document, paragraph);
            if (shading) Assert.Equal("#123456", on.ShadingColorHex);
            else Assert.NotNull(on.Border);
        });
        Assert.True(ran);
    }

    [Fact]
    public async Task Inherited_section_header_edits_the_owning_story()
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            var owner = new HeaderFooter("Shared header");
            var first = new Section(new PageSettings(), SectionBreakKind.NextPage)
            {
                HeadersFooters = new SectionHeadersFooters { Header = owner }
            };
            var second = new Section(new PageSettings(), SectionBreakKind.NextPage);
            document.Blocks.Add(new Paragraph("First") { SectionBreak = first });
            document.Blocks.Add(new Paragraph("Second") { SectionBreak = second });
            document.Blocks.Add(new Paragraph("Third"));
            var view = new DocumentView();
            view.LoadDocument(document);
            view.Measure(new Size(816, 4000));
            var inherited = view.HeaderFooterItemsFull.Where(item => item.Text == "Shared header").OrderBy(item => item.Y).Last();
            Assert.True(view.HitTestHeaderFooterForTest(new Point(inherited.X + 5, inherited.Y + 4)));
            view.ToggleParagraphBorder();
            Assert.NotNull(owner.Paragraphs[0].Formatting.Border);
            Assert.Null(second.HeadersFooters.Header);
            view.Undo();
            Assert.Null(owner.Paragraphs[0].Formatting.Border);
            view.Redo();
            Assert.NotNull(owner.Paragraphs[0].Formatting.Border);
            Assert.Null(second.HeadersFooters.Header);
        });
        Assert.True(ran);
    }

    private static (TextDocument Document, DocumentView View) CreateView(bool footer)
    {
        var document = TextDocument.CreateEmpty();
        document.Blocks.Clear();
        document.Blocks.Add(new Paragraph("Body"));
        var story = new HeaderFooter("First");
        story.Paragraphs.Add(new Paragraph("Second"));
        if (footer) document.FinalSectionHeadersFooters.Footer = story;
        else document.FinalSectionHeadersFooters.Header = story;
        var view = new DocumentView();
        view.LoadDocument(document);
        view.Measure(new Size(816, 4000));
        return (document, view);
    }
}
