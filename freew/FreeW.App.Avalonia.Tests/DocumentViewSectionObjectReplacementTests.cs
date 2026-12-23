using Avalonia;
using FreeW.App.Avalonia.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

public sealed class DocumentViewSectionObjectReplacementTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Replacing_a_whole_field_with_a_section_break_is_undoable(bool multiParagraph)
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var doc = TextDocument.CreateEmpty();
            doc.Blocks.Clear();
            var first = new Paragraph("Alpha");
            first.Runs.Add(Run.DateField("DATE"));
            doc.Blocks.Add(first);
            if (multiParagraph) doc.Blocks.Add(new Paragraph("dropOmega"));
            else first.Runs.Add(new Run("Omega"));
            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(900, 4000));
            view.SetBodySelectionForTest(0, 5, multiParagraph ? 1 : 0, multiParagraph ? 4 : 9);
            view.InsertSectionBreak(SectionBreakKind.Continuous);
            Assert.Equal("Alpha", ((Paragraph)doc.Blocks[0]).PlainText);
            Assert.Equal("Omega", ((Paragraph)doc.Blocks[1]).PlainText);
            Assert.DoesNotContain(doc.Blocks.OfType<Paragraph>().SelectMany(p => p.Runs),
                run => run.FieldKind == RunFieldKind.Date);
            view.Undo();
            Assert.Same(first, doc.Blocks[0]);
            Assert.Single(first.Runs, run => run.FieldKind == RunFieldKind.Date);
        });
        Assert.True(ran);
    }

    [Theory]
    [InlineData(ContentControlLockMode.Unlocked, true, true)]
    [InlineData(ContentControlLockMode.Unlocked, false, false)]
    [InlineData(ContentControlLockMode.ControlLocked, true, false)]
    [InlineData(ContentControlLockMode.ControlAndContentLocked, true, false)]
    public async Task Only_a_whole_deletable_control_can_be_replaced(
        ContentControlLockMode mode, bool whole, bool expected)
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var doc = TextDocument.CreateEmpty();
            doc.Blocks.Clear();
            var control = new ContentControl(ContentControlKind.RichText, LockMode: mode);
            var paragraph = new Paragraph("A");
            paragraph.Runs.Add(new Run("BC") { Control = control });
            paragraph.Runs.Add(new Run("DE") { Control = control });
            paragraph.Runs.Add(new Run("F"));
            doc.Blocks.Add(paragraph);
            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(900, 4000));
            view.SetBodySelectionForTest(0, 1, 0, whole ? 5 : 3);
            view.InsertSectionBreak(SectionBreakKind.Continuous);
            if (expected)
            {
                Assert.Equal("A", ((Paragraph)doc.Blocks[0]).PlainText);
                Assert.Equal("F", ((Paragraph)doc.Blocks[1]).PlainText);
                view.Undo();
            }
            Assert.Same(paragraph, Assert.Single(doc.Blocks));
        });
        Assert.True(ran);
    }
}
