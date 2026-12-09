using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using FreeW.App.Avalonia.Editing;
using FreeW.App.Presentation.DocumentView;
using FreeW.App.Presentation.Editing;
using FreeW.Core.IO;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Rendering.Tests;

public sealed class SelectedStoryCharacterClearFormattingTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(EmbeddedFontSkiaApp).Assembly);

    [Theory]
    [InlineData("body-cell")]
    [InlineData("header")]
    [InlineData("footer-cell")]
    public Task SelectedStyleOnlyClearUsesTheActualStoryAndOneOwnerHistoryGesture(string surface) =>
        Session.Dispatch(() =>
        {
            using var fixture = new Fixture(surface);
            var document = fixture.Document; var view = fixture.View; var paragraph = fixture.Target;
            var originalRuns = paragraph.Runs.ToArray(); var paragraphFormat = paragraph.Formatting;
            var markFormat = paragraph.MarkFormatting; var styles = document.Styles.ToArray();
            var catalog = JsonSerializer.Serialize(styles); var before = Snapshot(document);
            var initial = fixture.Owner.GetCommittedState();
            fixture.AssertSourceAndSelection();
            originalRuns[1].Formatting.Should().BeSameAs(RunFormatting.Default);
            originalRuns[1].StyleId.Should().Be("CaseUnderline");
            DocumentRunFormattingResolver.Resolve(document, paragraph, originalRuns[1]).Underline.Should().BeTrue();
            DocumentRunFormattingResolver.Resolve(document, paragraph, originalRuns[0]).Underline.Should().BeFalse();
            view.CanUndo.Should().BeFalse(); view.CanRedo.Should().BeFalse();
            AssertExport(document, surface, cleared: false);
            Snapshot(document).Should().Be(before);
            fixture.Owner.GetCommittedState().Should().Be(initial);
            var transitions = new List<DocumentCommittedTransition>();
            var faults = new List<DocumentCommittedObserverFault>();
            using var observe = fixture.Owner.ObserveCommittedTransitions(transitions.Add, faults.Add);

            // There is no direct formatting to remove: the selected character-style link is the edit.
            view.ClearFormatting(); Layout(view);
            var selected = paragraph.Runs.Should().ContainSingle(run => run.Text == "TAIL").Which;
            AssertClearedStyle(selected.StyleId);
            selected.Formatting.Should().Be(RunFormatting.Default);
            DocumentRunFormattingResolver.Resolve(document, paragraph, selected).Underline.Should().BeFalse();
            AssertRetainedSource();
            transitions.Select(value => value.Kind).Should().Equal(DocumentCommittedTransitionKind.HistoryCommit);
            faults.Should().BeEmpty();
            var accepted = fixture.Owner.GetCommittedState(); accepted.Identity.Should().NotBe(initial.Identity);
            view.CanUndo.Should().BeTrue(); view.CanRedo.Should().BeFalse();
            var after = Snapshot(document); AssertExport(document, surface, cleared: true);

            view.Undo(); Layout(view);
            Snapshot(document).Should().Be(before); paragraph.Runs.Should().Equal(originalRuns);
            fixture.Owner.GetCommittedState().Identity.Should().Be(initial.Identity);
            view.CanUndo.Should().BeFalse(); view.CanRedo.Should().BeTrue();
            AssertRetainedSource(); AssertExport(document, surface, cleared: false);

            view.Redo(); Layout(view);
            Snapshot(document).Should().Be(after); AssertRetainedSource();
            fixture.Owner.GetCommittedState().Identity.Should().Be(accepted.Identity);
            view.CanUndo.Should().BeTrue(); view.CanRedo.Should().BeFalse();
            AssertExport(document, surface, cleared: true);
            transitions.Select(value => value.Kind).Should().Equal(DocumentCommittedTransitionKind.HistoryCommit,
                DocumentCommittedTransitionKind.Undo, DocumentCommittedTransitionKind.Redo);
            faults.Should().BeEmpty();

            void AssertRetainedSource()
            {
                fixture.AssertSourceAndSelection();
                paragraph.StyleId.Should().Be("Normal"); paragraph.Formatting.Should().BeSameAs(paragraphFormat);
                paragraph.MarkFormatting.Should().BeSameAs(markFormat);
                paragraph.Runs.Should().ContainSingle(run => run.Text == "LEFT").Which.Formatting.Should().BeSameAs(originalRuns[0].Formatting);
                paragraph.Runs.Should().ContainSingle(run => run.Text == "RIGHT").Which.Formatting.Should().BeSameAs(originalRuns[2].Formatting);
                JsonSerializer.Serialize(document.Styles.ToArray()).Should().Be(catalog);
                document.Styles.Keys.Should().Equal(styles.Select(pair => pair.Key));
                foreach (var pair in styles) document.Styles[pair.Key].Should().BeSameAs(pair.Value);
            }
        }, CancellationToken.None);

    [Fact]
    public Task SelectedEditableCellTextClearsBesideAnUnselectedLockedRun() => Session.Dispatch(() =>
    {
        using var fixture = new Fixture("body-cell", lockRight: true);
        var paragraph = fixture.Target; var view = fixture.View; var beforeRuns = paragraph.Runs.ToArray();
        var locked = beforeRuns[2].Control; locked.Should().NotBeNull();
        locked!.LockMode.Should().Be(ContentControlLockMode.ContentLocked);
        beforeRuns[1].Control.Should().BeNull(); beforeRuns[1].StyleId.Should().Be("CaseUnderline");
        view.IsEditingLocked.Should().BeFalse(); fixture.AssertSourceAndSelection();
        var before = Snapshot(fixture.Document); var initial = fixture.Owner.GetCommittedState();
        AssertExport(fixture.Document, "body-cell", cleared: false); view.CanUndo.Should().BeFalse();
        var transitions = new List<DocumentCommittedTransition>();
        using var observe = fixture.Owner.ObserveCommittedTransitions(transitions.Add, _ => { });

        view.ClearFormatting(); Layout(view);
        AssertClearedStyle(paragraph.Runs.Single(run => run.Text == "TAIL").StyleId);
        AssertKeptSibling(); var accepted = fixture.Owner.GetCommittedState();
        accepted.Identity.Should().NotBe(initial.Identity);
        transitions.Select(value => value.Kind).Should().Equal(DocumentCommittedTransitionKind.HistoryCommit);
        var after = Snapshot(fixture.Document); AssertExport(fixture.Document, "body-cell", cleared: true);
        using (var stream = new MemoryStream())
        {
            DocxWriter.Write(fixture.Document, stream); stream.Position = 0;
            Target(DocxReader.Read(stream), "body-cell").Runs.Single(run => run.Text == "RIGHT")
                .Control!.LockMode.Should().Be(ContentControlLockMode.ContentLocked);
        }
        view.Undo(); Layout(view); Snapshot(fixture.Document).Should().Be(before);
        paragraph.Runs.Should().Equal(beforeRuns); AssertKeptSibling();
        fixture.Owner.GetCommittedState().Identity.Should().Be(initial.Identity); view.CanUndo.Should().BeFalse();
        view.Redo(); Layout(view); Snapshot(fixture.Document).Should().Be(after); AssertKeptSibling();
        fixture.Owner.GetCommittedState().Identity.Should().Be(accepted.Identity); view.CanRedo.Should().BeFalse();
        transitions.Select(value => value.Kind).Should().Equal(DocumentCommittedTransitionKind.HistoryCommit,
            DocumentCommittedTransitionKind.Undo, DocumentCommittedTransitionKind.Redo);

        void AssertKeptSibling()
        {
            fixture.AssertSourceAndSelection();
            var right = paragraph.Runs.Single(run => run.Text == "RIGHT");
            right.Control.Should().BeSameAs(locked); right.Formatting.Should().BeSameAs(beforeRuns[2].Formatting);
            right.Control!.LockMode.Should().Be(ContentControlLockMode.ContentLocked);
        }
    }, CancellationToken.None);

    private static void AssertClearedStyle(string? style)
    {
        style.Should().NotBe("CaseUnderline", "ClearFormatting removes selected character-style effects");
        (style is null or "DefaultParagraphFont").Should().BeTrue("the existing neutral default is the only allowed alias");
    }

    private static void AssertExport(TextDocument source, string surface, bool cleared)
    {
        var before = Snapshot(source);
        using var stream = new MemoryStream(); DocxWriter.Write(source, stream); stream.Position = 0;
        var fresh = DocxReader.Read(stream); var paragraph = Target(fresh, surface);
        paragraph.PlainText.Should().Be("LEFTTAILRIGHT"); paragraph.StyleId.Should().Be("Normal");
        var selected = paragraph.Runs.Should().ContainSingle(run => run.Text == "TAIL").Which;
        if (cleared) AssertClearedStyle(selected.StyleId); else selected.StyleId.Should().Be("CaseUnderline");
        selected.Formatting.Underline.Should().BeFalse(); selected.Formatting.Italic.Should().BeFalse();
        DocumentRunFormattingResolver.Resolve(fresh, paragraph, selected).Underline.Should().Be(!cleared);
        paragraph.Runs.Should().ContainSingle(run => run.Text == "LEFT").Which.Formatting.ColorHex.Should().Be("#235F91");
        paragraph.Runs.Should().ContainSingle(run => run.Text == "RIGHT").Which.Formatting.Italic.Should().BeTrue();
        fresh.Styles["CaseUnderline"].Run.Underline.Should().BeTrue();
        fresh.Styles["DefaultParagraphFont"].Run.Underline.Should().BeFalse();
        fresh.Blocks[0].Should().BeOfType<Paragraph>().Which.PlainText.Should().Be("BODY_TRAP");
        Snapshot(source).Should().Be(before, "export cannot mutate the canonical source or its catalog");
    }

    private static Paragraph Target(TextDocument document, string surface) => surface switch
    {
        "body-cell" => ((Table)document.Blocks[1]).Rows[0].Cells[0].Paragraphs[0],
        "header" => document.Header!.Paragraphs[0],
        "footer-cell" => FooterTarget(document.Footer!),
        _ => throw new ArgumentOutOfRangeException(nameof(surface)),
    };

    private static Paragraph FooterTarget(HeaderFooter footer)
    {
        if (footer.OrderedBlocks is { } blocks)
            return ((Table)blocks.Single()).Rows[0].Cells[0].Paragraphs[0];
        // Public Read(Stream) uses the legacy single-table representation, with shared aliases.
        footer.Table.Should().NotBeNull();
        var paragraph = footer.Table!.Rows[0].Cells[0].Paragraphs[0];
        footer.Paragraphs.Should().ContainSingle().Which.Should().BeSameAs(paragraph);
        return paragraph;
    }

    private static string Snapshot(TextDocument document) => JsonSerializer.Serialize(new
    {
        body = document.Blocks.Cast<object>().ToArray(),
        headerParagraphs = document.Header!.Paragraphs.ToArray(),
        headerBlocks = document.Header.OrderedBlocks?.Cast<object>().ToArray(),
        footerParagraphs = document.Footer!.Paragraphs.ToArray(),
        footerBlocks = document.Footer.OrderedBlocks?.Cast<object>().ToArray(),
        styles = document.Styles.ToArray(), document.DefaultRun, document.DefaultParagraph, document.Page,
        document.Protection, document.MarkedAsFinal, document.TrackRevisions, document.Properties,
        fonts = document.EmbeddedFonts.SelectMany(font => new[] { font.Regular, font.Bold, font.Italic, font.BoldItalic }
            .Where(bytes => bytes is not null).Select(bytes => DocumentEmbeddedFontTests.Hash(bytes!))).ToArray(),
    });

    private static Table TableWith(Paragraph paragraph)
    {
        var table = Table.Create(1, 1); table.Rows[0].Cells[0].Paragraphs.Clear();
        table.Rows[0].Cells[0].Paragraphs.Add(paragraph); return table;
    }

    private static void Layout(DocumentView view)
    {
        view.Measure(new Size(816, 1200)); view.Arrange(new Rect(0, 0, 816, 1200));
    }

    private sealed class Fixture : IDisposable
    {
        internal TextDocument Document { get; }
        internal OpenDocumentEditingSession Owner { get; }
        internal DocumentView View { get; }
        internal Paragraph Target { get; }
        private Window Window { get; }
        private string Surface { get; }
        private Paragraph Body { get; }
        private FreeW.Core.Model.Run BodyRun { get; }
        private Table BodyTable { get; }
        private HeaderFooter Header { get; }
        private HeaderFooter Footer { get; }
        private string BodyBefore { get; }

        internal Fixture(string surface, bool lockRight = false)
        {
            Surface = surface;
            Document = DocumentEmbeddedFontTests.Document(); Document.Blocks.Clear(); Document.Properties.Clear();
            var raw = DocumentEmbeddedFontTests.Formatting() with { LanguageTag = "en-US", ColorHex = "#235F91" };
            Document.DefaultRun = raw; Document.DefaultParagraph = ParagraphFormatting.Default; Document.Styles.Clear();
            Document.Styles["Normal"] = new DocumentStyle
                { Id = "Normal", Name = "Normal", Type = StyleType.Paragraph, IsDefault = true, Run = raw };
            Document.Styles["DefaultParagraphFont"] = new DocumentStyle
                { Id = "DefaultParagraphFont", Name = "Default Paragraph Font", Type = StyleType.Character, IsDefault = true, Run = RunFormatting.Default };
            Document.Styles["CaseUnderline"] = new DocumentStyle
                { Id = "CaseUnderline", Name = "Case Underline", Type = StyleType.Character, Run = new() { Underline = true } };
            BodyRun = new("BODY_TRAP", raw with { Bold = true });
            Body = new Paragraph { StyleId = "Normal", Runs = { BodyRun } }; Document.Blocks.Add(Body);
            Target = new Paragraph { StyleId = "Normal", MarkFormatting = raw,
                Runs = { new FreeW.Core.Model.Run("LEFT", raw), new FreeW.Core.Model.Run("TAIL", RunFormatting.Default) { StyleId = "CaseUnderline" },
                    new FreeW.Core.Model.Run("RIGHT", raw with { Italic = true }) } };
            if (lockRight) Target.Runs[2].Control = new FreeW.Core.Model.ContentControl(
                ContentControlKind.PlainText, LockMode: ContentControlLockMode.ContentLocked);
            BodyTable = TableWith(surface == "body-cell" ? Target : new Paragraph("CELL_SENTINEL"));
            Document.Blocks.Add(BodyTable);
            Header = new HeaderFooter { Paragraphs = { surface == "header" ? Target : new Paragraph("HEADER_SENTINEL") } };
            Footer = surface == "footer-cell" ? HeaderFooter.FromOrderedBlocks(new Block[] { TableWith(Target) })
                : new HeaderFooter { Paragraphs = { new Paragraph("FOOTER_SENTINEL") } };
            Document.Header = Header; Document.Footer = Footer;
            BodyBefore = JsonSerializer.Serialize(Body);
            Owner = new OpenDocumentEditingSession(Document); View = new DocumentView(); View.AttachDocument(Owner);
            Window = new Window { Content = View, Width = 900, Height = 800 };
            try
            {
                Window.Show(); Layout(View); View.Focus().Should().BeTrue();
                View.FindNext("BODY_TRAP").Should().BeTrue(); View.SelectedText.Should().Be("BODY_TRAP");
                if (surface == "body-cell") View.PlaceCaretInCell(1, 0, 0, 0, 0);
                else View.PlaceCaretInHeaderFooter(surface == "footer-cell", 0, 0);
                View.FindNext("TAIL").Should().BeTrue(); Layout(View);
                AssertSourceAndSelection();
                double.IsFinite(View.CaretLeft).Should().BeTrue(); double.IsFinite(View.CaretTop).Should().BeTrue();
                View.CaretTop.Should().BeGreaterThan(0);
            }
            catch { Dispose(); throw; }
        }

        internal void AssertSourceAndSelection()
        {
            View.Document.Should().BeSameAs(Document); Owner.Document.Should().BeSameAs(Document);
            SelectedStoryCharacterClearFormattingTests.Target(Document, Surface).Should().BeSameAs(Target);
            View.SelectedText.Should().Be("TAIL"); Target.PlainText.Should().Be("LEFTTAILRIGHT");
            var snapshot = View.GetSelectionRichSnapshot(); snapshot.Document.Should().BeSameAs(Document);
            var range = snapshot.Ranges.Should().ContainSingle().Which;
            range.Paragraph.Should().BeSameAs(Target); range.StartOffset.Should().Be(4); range.EndOffset.Should().Be(8);
            Document.Blocks[0].Should().BeSameAs(Body); Body.Runs.Single().Should().BeSameAs(BodyRun);
            JsonSerializer.Serialize(Body).Should().Be(BodyBefore);
            Document.Blocks[1].Should().BeSameAs(BodyTable); Document.Header.Should().BeSameAs(Header); Document.Footer.Should().BeSameAs(Footer);
            if (Surface == "body-cell")
            { View.CellCaretInfo.Should().NotBeNull(); View.HeaderFooterCaretInfo.Should().BeNull(); }
            else
            {
                View.HeaderFooterCaretInfo.Should().NotBeNull(); View.CellCaretInfo.Should().BeNull();
                View.HeaderFooterCaretInfo!.Value.IsFooter.Should().Be(Surface == "footer-cell");
                if (Surface == "footer-cell") { Footer.OrderedBlocks.Should().ContainSingle(); Footer.EnsureValidStructure(); }
            }
        }

        public void Dispose()
        {
            try { Window.Close(); }
            finally { try { View.Dispose(); } finally { Owner.Dispose(); } }
        }
    }
}
