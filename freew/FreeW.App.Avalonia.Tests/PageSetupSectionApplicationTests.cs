using FreeW.App.Avalonia.Editing;
using FreeW.App.Presentation.Dialogs;
using FreeW.Core.IO;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

public sealed class PageSetupSectionApplicationTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AppliesToChosenSectionsAndRestoresGeometryAndStartOnUndo(bool wholeDocument)
    {
        Assert.True(await HeadlessUiThread.Run(() =>
        {
            var (view, document) = CreateView();
            var sections = document.Sections;
            Assert.Equal(SectionBreakKind.OddPage, view.CurrentSectionStart());
            Assert.Equal(30, view.CurrentSectionPageSettings().MarginLeftPt);
            var result = Result();
            view.ApplyPageSetup(result, wholeDocument);
            Assert.Equal(wholeDocument ? 44 : 20, sections[0].Page.MarginLeftPt);
            Assert.Equal(44, sections[1].Page.MarginLeftPt);
            Assert.Equal(wholeDocument ? 44 : 40, sections[2].Page.MarginLeftPt);
            Assert.Equal(SectionBreakKind.Continuous, sections[0].BreakKind);
            Assert.Equal(wholeDocument ? SectionBreakKind.Continuous : SectionBreakKind.EvenPage, sections[1].BreakKind);
            Assert.Equal(3, sections[1].Page.ColumnCount);
            Assert.True(document.Page.DifferentOddEvenPages);

            using var stream = new MemoryStream();
            DocxWriter.Write(document, stream);
            stream.Position = 0;
            var reopened = DocxReader.Read(stream).Sections;
            Assert.Equal(44, reopened[1].Page.MarginLeftPt, 1);
            Assert.Equal(SectionBreakKind.Continuous, reopened[0].BreakKind);
            Assert.Equal(wholeDocument ? SectionBreakKind.Continuous : SectionBreakKind.EvenPage, reopened[1].BreakKind);

            view.Undo();
            Assert.Equal(new double[] { 20, 30, 40 }, sections.Select(s => s.Page.MarginLeftPt));
            Assert.Equal(SectionBreakKind.OddPage, sections[0].BreakKind);
            Assert.Equal(SectionBreakKind.EvenPage, sections[1].BreakKind);
            Assert.False(document.Page.DifferentOddEvenPages);
            Assert.False(view.CanUndo);
            view.Redo();
            Assert.Equal(44, sections[1].Page.MarginLeftPt);
            Assert.Equal(SectionBreakKind.Continuous, sections[0].BreakKind);
        }));
    }

    [Fact]
    public async Task WholeDocumentGeometryPreservesOtherSectionStartsWhenUnchanged()
    {
        Assert.True(await HeadlessUiThread.Run(() =>
        {
            var (view, document) = CreateView();
            view.ApplyPageSetup(Result() with { SectionStart = SectionBreakKind.OddPage }, wholeDocument: true);
            Assert.Equal(SectionBreakKind.OddPage, document.Sections[0].BreakKind);
            Assert.Equal(SectionBreakKind.EvenPage, document.Sections[1].BreakKind);
            Assert.All(document.Sections, section => Assert.Equal(44, section.Page.MarginLeftPt));
        }));
    }

    [Fact]
    public async Task ProtectedDocumentRejectsPageSetupWithoutHistory()
    {
        Assert.True(await HeadlessUiThread.Run(() =>
        {
            var (view, document) = CreateView();
            view.SetProtection(ProtectionMode.ReadOnly);
            view.ApplyPageSetup(Result(), wholeDocument: true);
            Assert.Equal(new double[] { 20, 30, 40 }, document.Sections.Select(s => s.Page.MarginLeftPt));
            Assert.Equal(SectionBreakKind.OddPage, document.Sections[0].BreakKind);
            Assert.False(document.Page.DifferentOddEvenPages);
            Assert.False(view.CanUndo);
        }));
    }

    private static PageSetupDialogResult Result() => new(
        MarginTopPt: 72, MarginBottomPt: 72, MarginLeftPt: 44, MarginRightPt: 72,
        GutterPt: 0, Landscape: false, MirrorMargins: false, WidthPt: 612, HeightPt: 792,
        SectionStart: SectionBreakKind.Continuous, DifferentFirstPage: false, DifferentOddEvenPages: true,
        HeaderDistancePt: 36, FooterDistancePt: 36, VerticalAlignment: PageVerticalAlignment.Top);

    private static (DocumentView View, TextDocument Document) CreateView()
    {
        var document = TextDocument.CreateEmpty();
        document.Blocks.Clear();
        document.Page.MarginLeftPt = 40;
        var first = new Paragraph("first")
        {
            SectionBreak = new Section(new PageSettings { MarginLeftPt = 20 }, SectionBreakKind.OddPage)
        };
        var second = new Paragraph("second")
        {
            SectionBreak = new Section(new PageSettings { MarginLeftPt = 30, ColumnCount = 3 }, SectionBreakKind.EvenPage)
        };
        document.Blocks.Add(first);
        document.Blocks.Add(second);
        document.Blocks.Add(new Paragraph("third"));
        var view = new DocumentView();
        view.LoadDocument(document);
        view.SetSelectionRangePublic(1, 0, 1, 0);
        return (view, document);
    }
}
