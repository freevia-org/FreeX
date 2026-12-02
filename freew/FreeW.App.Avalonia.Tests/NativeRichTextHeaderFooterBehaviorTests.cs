using System.IO;
using System.IO.Compression;
using System.Xml.Linq;
using Avalonia;
using Avalonia.Headless;
using Avalonia.Media;
using Free.Shared.Pdf;
using Free.Shared.Pdf.Skia;
using FreeW.App.Avalonia.Editing;
using FreeW.App.Avalonia.Pdf;
using FreeW.Core.IO;
using FreeW.App.Presentation.Dialogs;
using FreeW.App.Presentation.Ribbon;
using FreeW.Core.Model;
using DrawingGroup = Avalonia.Media.DrawingGroup;

namespace FreeW.App.Avalonia.Tests;

public sealed class NativeRichTextHeaderFooterBehaviorTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(FreeWHeadlessApp).Assembly);
    private const double DipPerPoint = 4d / 3;

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task ActualImportPaintsTheFixedGridBetweenItsRootParagraphsAndExportsTheirPaintedOrigins(bool strictControl) =>
        Session.Dispatch(() =>
        {
            using var input = Fixture();
            var document = strictControl
                ? DocxFileAdapter.Docx(HeaderFooterImportMode.StrictOrdered).Load(input)
                : DocxFileAdapter.Docx().Load(input);
            var story = document.Sections[0].HeadersFooters.Header!;
            story.HasOrderedBlocks.Should().BeTrue();
            var view = new DocumentView();
            view.LoadDocument(document);
            view.Measure(new Size(816, 14000));
            view.Arrange(new Rect(0, 0, 816, 14000));
            var items = view.HeaderFooterItemsFull;
            var left = items.Where(item => item.Text == "S0Left").OrderBy(item => item.Y).First();
            var page = PageFor(view, document, left.Y);
            var origin = view.RenderedPageOriginForTest(page);
            bool OnPage(double y) => y >= origin.Y && y < origin.Y + document.Page.HeightPt * DipPerPoint;
            var right = items.Single(item => item.Text == "S0Right" && OnPage(item.Y));
            var lead = items.Single(item => item.Text == "S0Lead" && OnPage(item.Y));
            var tail = items.Single(item => item.Text == "S0Tail" && OnPage(item.Y));
            right.Y.Should().BeApproximately(left.Y, 0.001);
            (right.X - left.X).Should().BeApproximately(180 * DipPerPoint, 0.01);
            lead.Y.Should().BeLessThan(left.Y);
            tail.Y.Should().BeGreaterThan(left.Y);

            var painted = Painted(view).ToArray();
            var content = view.BuildPdfContent();
            foreach (var label in new[] { "S0Lead", "S0Left", "S0Right", "S0Tail" })
            {
                var glyph = painted.Where(run => run.Text == label && OnPage(run.Origin.Y)).Should().ContainSingle().Which;
                var text = FlattenPdf(content.Pages[page].Ops).OfType<PdfText>()
                    .Should().ContainSingle(op => op.Text == label).Which;
                text.X.Should().BeApproximately((glyph.Origin.X - origin.X) / DipPerPoint, 0.01);
                text.Y.Should().BeApproximately(document.Page.HeightPt - (glyph.Origin.Y - origin.Y) / DipPerPoint, 0.01);
            }

            using var saved = new MemoryStream();
            FreeWAvaloniaPdfExport.Save(view, saved).Backend.Should().Be(PdfExportBackend.Skia);
            saved.Length.Should().BeGreaterThan(100);
            story.OrderedBlocks!.Should().HaveCount(3);
            story.EnsureValidStructure();
        }, CancellationToken.None);

    public static IEnumerable<object[]> Slots => Enumerable.Range(0, 6).Select(slot => new object[] { slot });
    public static IEnumerable<object[]> EditableControls => Enumerable.Range(0, 6).SelectMany(slot =>
        new[] { "unlocked", "sdtLocked" }.Select(mode => new object[] { slot, mode }));
    public static IEnumerable<object[]> ContentLocks => Enumerable.Range(0, 6).SelectMany(slot =>
        new[] { "contentLocked", "sdtContentLocked" }.Select(mode => new object[] { slot, mode }));

    [Theory]
    [MemberData(nameof(EditableControls))]
    public Task DefaultNativeCellHitEditUndoRedoAndSaveKeepTheWrapperAndExactSourceAlias(int slotIndex, string mode) =>
        Session.Dispatch(() =>
        {
            using var input = LockedFixture(slotIndex, mode);
            var document = DocxFileAdapter.Docx().Load(input);
            var slot = (HeaderFooterSlotKind)slotIndex;
            var story = HeaderFooterDialogPlanner.GetSlot(document.Sections[0].HeadersFooters, slot)!;
            var roots = story.OrderedBlocks!.ToArray();
            var wrapper = roots[0].BlockContentControl!;
            wrapper.LockMode.Should().Be(mode == "sdtLocked" ? ContentControlLockMode.ControlLocked : ContentControlLockMode.Unlocked);
            var cellParagraph = ((Table)roots[1]).Rows[0].Cells[0].Paragraphs[0];
            var view = View(document);
            var item = view.HeaderFooterItemsFull.Where(item => item.Text == $"S{slotIndex}Left").OrderBy(item => item.Y).First();
            view.HitTestHeaderFooterForTest(new Point(item.X + 1, item.Y + 3)).Should().BeTrue();
            var caret = view.HeaderFooterCaretInfo!.Value;
            caret.Slot.Should().Be(slot);
            caret.ParaIdx.Should().Be(1);
            var original = cellParagraph.PlainText;
            view.InsertText("X");
            var changed = original.Insert(caret.Offset, "X");
            cellParagraph.PlainText.Should().Be(changed);
            story.Paragraphs[1].Should().BeSameAs(cellParagraph);
            story.OrderedBlocks.Should().Equal(roots);
            story.OrderedBlocks!.Should().OnlyContain(block => ReferenceEquals(block.BlockContentControl, wrapper));
            view.CanUndo.Should().BeTrue();
            view.Undo(); cellParagraph.PlainText.Should().Be(original);
            story.Paragraphs[1].Should().BeSameAs(cellParagraph);
            view.Redo(); cellParagraph.PlainText.Should().Be(changed);
            Painted(view).Select(run => run.Text).Should().Contain(changed);
            view.BuildPdfContent().Pages.SelectMany(page => FlattenPdf(page.Ops)).OfType<PdfText>()
                .Should().Contain(text => text.Text == changed);
            using (var pdf = new MemoryStream())
                FreeWAvaloniaPdfExport.Save(view, pdf).Backend.Should().Be(PdfExportBackend.Skia);
            story.EnsureValidStructure();

            using var saved = new MemoryStream();
            DocxFileAdapter.Docx().Save(document, saved); saved.Position = 0;
            var reopened = DocxFileAdapter.Docx().Load(saved);
            var reopenedStory = HeaderFooterDialogPlanner.GetSlot(reopened.Sections[0].HeadersFooters, slot)!;
            reopenedStory.HasOrderedBlocks.Should().BeTrue();
            var reopenedRoots = reopenedStory.OrderedBlocks!;
            reopenedRoots.Select(block => block.GetType()).Should()
                .Equal(typeof(Paragraph), typeof(Table), typeof(Paragraph));
            var reopenedWrapper = reopenedRoots[0].BlockContentControl;
            reopenedWrapper!.Tag.Should().Be($"native-group-{slotIndex}");
            reopenedWrapper.LockMode.Should().Be(wrapper.LockMode);
            reopenedRoots.Should().OnlyContain(block => ReferenceEquals(block.BlockContentControl, reopenedWrapper));
            var reopenedCell = ((Table)reopenedRoots[1]).Rows[0].Cells[0].Paragraphs[0];
            reopenedCell.PlainText.Should().Be(changed);
            reopenedCell.Runs[0].Text = "independent";
            cellParagraph.PlainText.Should().Be(changed);
            story.Paragraphs[0].PlainText.Should().Be($"S{slotIndex}Lead");
            story.Paragraphs[2].PlainText.Should().Be($"S{slotIndex}Right");
            story.Paragraphs[3].PlainText.Should().Be($"S{slotIndex}Tail");
        }, CancellationToken.None);

    [Theory]
    [MemberData(nameof(ContentLocks))]
    public Task ImportedWrapperContentLockRefusesNativeCellMutationWithoutHistoryOrOwnershipChanges(int slotIndex, string mode) =>
        Session.Dispatch(() =>
        {
            using var input = LockedFixture(slotIndex, mode);
            var document = DocxFileAdapter.Docx().Load(input);
            var slot = (HeaderFooterSlotKind)slotIndex;
            var story = HeaderFooterDialogPlanner.GetSlot(document.Sections[0].HeadersFooters, slot)!;
            story.HasOrderedBlocks.Should().BeTrue();
            var roots = story.OrderedBlocks!.ToArray();
            var paragraphs = story.Paragraphs.ToArray();
            var wrapper = roots[0].BlockContentControl!;
            wrapper.LockMode.Should().Be(mode == "contentLocked"
                ? ContentControlLockMode.ContentLocked : ContentControlLockMode.ControlAndContentLocked);
            var view = View(document);
            var item = view.HeaderFooterItemsFull.Where(item => item.Text == $"S{slotIndex}Left").OrderBy(item => item.Y).First();
            view.HitTestHeaderFooterForTest(new Point(item.X + 1, item.Y + 3)).Should().BeTrue();
            var caret = view.HeaderFooterCaretInfo;
            var text = story.PlainText;
            var notifications = 0; view.DocumentChanged += () => notifications++;
            view.InsertText("blocked");
            story.PlainText.Should().Be(text);
            story.OrderedBlocks.Should().Equal(roots);
            story.Paragraphs.Should().Equal(paragraphs);
            story.OrderedBlocks.Should().OnlyContain(block => ReferenceEquals(block.BlockContentControl, wrapper));
            view.HeaderFooterCaretInfo.Should().Be(caret);
            view.CanUndo.Should().BeFalse();
            notifications.Should().Be(0);
            story.EnsureValidStructure();
            using var saved = new MemoryStream();
            DocxFileAdapter.Docx().Save(document, saved); saved.Position = 0;
            var read = HeaderFooterDialogPlanner.GetSlot(DocxFileAdapter.Docx().Load(saved).Sections[0].HeadersFooters, slot)!;
            read.OrderedBlocks![0].BlockContentControl!.LockMode.Should().Be(wrapper.LockMode);
            read.PlainText.Should().Be(text);
        }, CancellationToken.None);

    [Theory]
    [MemberData(nameof(Slots))]
    public Task ActualImportEditsEarlierOwnerThroughInheritanceAndExplicitUnlinkMakesAnIndependentNativeGroup(int slotIndex) =>
        Session.Dispatch(() =>
        {
            using var input = Fixture();
            var document = DocxFileAdapter.Docx().Load(input);
            var slot = (HeaderFooterSlotKind)slotIndex;
            var owner = HeaderFooterDialogPlanner.GetSlot(document.Sections[0].HeadersFooters, slot)!;
            var roots = owner.OrderedBlocks!.ToArray();
            HeaderFooterDialogPlanner.GetSlot(document.FinalSectionHeadersFooters, slot).Should().BeNull();
            var view = View(document);
            view.MoveCaretToBlockForTest(document.Blocks.Count - 1, 0);
            view.EditHeaderFooterSlot(slot);
            view.ActiveHeaderFooterSectionSlot.IsLinkedToPrevious.Should().BeTrue();
            view.HeaderFooterCaretInfo!.Value.SectionIndex.Should().Be(1, "the caret reports the displayed linked section while editing its earlier owner");
            view.InsertText("X"); owner.Paragraphs[0].PlainText.Should().Be($"XS{slotIndex}Lead");
            HeaderFooterDialogPlanner.GetSlot(document.FinalSectionHeadersFooters, slot).Should().BeNull();
            view.Undo(); owner.Paragraphs[0].PlainText.Should().Be($"S{slotIndex}Lead");
            view.ToggleHeaderFooterLinkToPrevious();
            var own = HeaderFooterDialogPlanner.GetSlot(document.FinalSectionHeadersFooters, slot)!;
            own.Should().NotBeSameAs(owner);
            own.HasOrderedBlocks.Should().BeTrue();
            own.OrderedBlocks!.Should().HaveCount(3);
            own.OrderedBlocks[0].BlockContentControl.Should().NotBeSameAs(roots[0].BlockContentControl);
            own.OrderedBlocks[0].BlockContentControl!.Tag.Should().Be($"native-group-{slotIndex}");
            view.InsertText("Y");
            own.Paragraphs[0].PlainText.Should().Be($"YS{slotIndex}Lead");
            owner.Paragraphs[0].PlainText.Should().Be($"S{slotIndex}Lead");
            using var saved = new MemoryStream();
            DocxFileAdapter.Docx().Save(document, saved); saved.Position = 0;
            var reopened = DocxFileAdapter.Docx().Load(saved);
            var earlier = HeaderFooterDialogPlanner.GetSlot(reopened.Sections[0].HeadersFooters, slot)!;
            var later = HeaderFooterDialogPlanner.GetSlot(reopened.FinalSectionHeadersFooters, slot)!;
            earlier.HasOrderedBlocks.Should().BeTrue(); later.HasOrderedBlocks.Should().BeTrue();
            earlier.Paragraphs[0].PlainText.Should().Be($"S{slotIndex}Lead");
            later.Paragraphs[0].PlainText.Should().Be($"YS{slotIndex}Lead");
            earlier.OrderedBlocks![0].BlockContentControl.Should().NotBeSameAs(later.OrderedBlocks![0].BlockContentControl);
            earlier.EnsureValidStructure(); later.EnsureValidStructure();
            view.Undo(); view.Undo();
            HeaderFooterDialogPlanner.GetSlot(document.FinalSectionHeadersFooters, slot).Should().BeNull();
            owner.OrderedBlocks.Should().Equal(roots);
            owner.EnsureValidStructure();
        }, CancellationToken.None);

    private static DocumentView View(TextDocument document)
    {
        var view = new DocumentView(); view.LoadDocument(document);
        view.Measure(new Size(816, 14000)); view.Arrange(new Rect(0, 0, 816, 14000));
        return view;
    }

    private static Stream LockedFixture(int slot, string mode)
    {
        using var source = Fixture();
        var result = new MemoryStream(); source.CopyTo(result); result.Position = 0;
        using (var zip = new ZipArchive(result, ZipArchiveMode.Update, leaveOpen: true))
        {
            var name = slot switch
            {
                0 => "header1", 1 => "footer1", 2 => "header2", 3 => "footer2", 4 => "header3", 5 => "footer3",
                _ => throw new ArgumentOutOfRangeException(nameof(slot)),
            };
            var entry = zip.GetEntry("word/" + name + ".xml")!;
            XDocument document;
            using (var input = entry.Open()) document = XDocument.Load(input);
            XNamespace w = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
            document.Descendants(w + "sdtPr").Single().Element(w + "lock")!.SetAttributeValue(w + "val", mode);
            entry.Delete(); using var output = zip.CreateEntry("word/" + name + ".xml").Open(); document.Save(output);
        }
        result.Position = 0; return result;
    }

    private static int PageFor(DocumentView view, TextDocument document, double y) =>
        Enumerable.Range(0, view.PageCount).Single(page => y >= view.RenderedPageOriginForTest(page).Y
            && y < view.RenderedPageOriginForTest(page).Y + document.Page.HeightPt * DipPerPoint);

    private static IEnumerable<PdfDrawOp> FlattenPdf(IEnumerable<PdfDrawOp> operations)
    {
        foreach (var op in operations)
            if (op is PdfClipGroup clip)
                foreach (var child in FlattenPdf(clip.Ops)) yield return child;
            else if (op is PdfOpacityGroup opacity)
                foreach (var child in FlattenPdf(opacity.Ops)) yield return child;
            else yield return op;
    }

    private static IEnumerable<(string Text, Point Origin)> Painted(DocumentView view)
    {
        var group = new DrawingGroup();
        using (var context = group.Open()) view.Render(context);
        return Flatten(group, Matrix.Identity).ToArray();
    }

    private static IEnumerable<(string Text, Point Origin)> Flatten(DrawingGroup group, Matrix parent)
    {
        var transform = (group.Transform?.Value ?? Matrix.Identity) * parent;
        foreach (var drawing in group.Children)
            if (drawing is DrawingGroup nested)
                foreach (var run in Flatten(nested, transform)) yield return run;
            else if (drawing is GlyphRunDrawing { GlyphRun: { } glyph })
                yield return (glyph.Characters.Span.ToString(), glyph.BaselineOrigin.Transform(transform));
    }

    private static Stream Fixture() => File.OpenRead(TestWorkspaceFileLocator.Find("freew", "FreeW.Core.IO.Tests",
        "Fixtures", "NativeHeaderFooterSdt", "unbound-richtext-six-slots.docx"));
}
