using Avalonia;
using Avalonia.Headless;
using FreeW.App.Avalonia.Editing;
using FreeW.Core.Model;
using Xunit.Abstractions;

namespace FreeW.App.Avalonia.Rendering.Tests;

/// <summary>
/// Authored model marks survive a fresh public LoadDocument, independently of any dialog pending cache.
/// The separate no-run shape case identifies public entry capability before testing the typing seed.
/// These tests do not claim a DOCX round trip or physical input.
/// </summary>
public sealed class PersistedEmptyMarkStoryTypingTests(ITestOutputHelper output)
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(EmbeddedFontSkiaApp).Assembly);
    private const string StyleId = "EmptyMarkSourceStyle";
    private static readonly RunFormatting StaleRun = DocumentEmbeddedFontTests.Formatting() with
    {
        ColorHex = "#1565C0", KerningMinSizePt = 8,
        TextEffects = new RunTextEffects { Reflection = "<raw-reflection source='empty-run'/>" },
    };
    private static readonly RunFormatting Mark = DocumentEmbeddedFontTests.Formatting() with
    {
        FontSizePt = 20, ColorHex = "#7632A4", LanguageTag = "en-GB", NoProof = true,
        CharacterSpacingPt = .25, KerningMinSizePt = 0,
        TextEffects = new RunTextEffects { Shadow = "<raw-shadow source='paragraph-mark'/>" }.WithContextualAlternates(true),
    };

    [Theory]
    [InlineData("body", false)]
    [InlineData("body", true)]
    [InlineData("cell", false)]
    [InlineData("cell", true)]
    [InlineData("header-root", false)]
    [InlineData("header-root", true)]
    [InlineData("nested-footer-cell", false)]
    [InlineData("nested-footer-cell", true)]
    [InlineData("shape", true)]
    public Task FreshLoadTypingUsesAuthoredEmptyMarkRatherThanAnEmptyRunOrPendingCache(string surface, bool hasEmptyRun) => Run(() =>
    {
        var source = Create(surface, hasEmptyRun);
        AssertAuthoredSource(source, hasEmptyRun);
        using var view = Load(source.Document);
        output.WriteLine("stage=fresh-load-authored-source"); AssertAuthoredSource(source, hasEmptyRun);
        output.WriteLine("stage=public-caret-entry surface={0} hasEmptyRun={1}", surface, hasEmptyRun);
        Enter(view, source);
        source.Current().Runs.Should().Equal(source.OriginalRuns, "entry must not author source runs");
        view.CanUndo.Should().BeFalse();
        AssertTypingAndHistory(view, source);
    });

    [Fact]
    public Task ValidNoRunShapeParagraphCanEnterWithoutAuthoringRunsBeforeMarkBasedTyping() => Run(() =>
    {
        var source = Create("shape", hasEmptyRun: false);
        AssertAuthoredSource(source, hasEmptyRun: false);
        using var view = Load(source.Document);
        output.WriteLine("stage=fresh-load-authored-source"); AssertAuthoredSource(source, hasEmptyRun: false);
        view.SelectFloating(0, 1);
        output.WriteLine("stage=public-no-run-shape-entry; later typing assertions are conditional on this assertion passing");
        view.EnterSelectedShapeTextEditing().Should().BeTrue("a valid authored empty shape paragraph is an editable text target");
        source.Current().Runs.Should().BeEmpty("entering text mode must not materialize a synthetic authored run");
        view.CanUndo.Should().BeFalse();
        AssertTypingAndHistory(view, source);
    });

    private void AssertAuthoredSource(Source source, bool hasEmptyRun)
    {
        output.WriteLine("stage=authored-mark-source surface={0} hasEmptyRun={1}", source.Surface, hasEmptyRun);
        var paragraph = source.Current();
        paragraph.PlainText.Should().BeEmpty();
        paragraph.MarkFormatting.Should().Be(Mark);
        paragraph.MarkFormatting!.FontSizePt.Should().Be(20);
        paragraph.MarkFormatting.TextEffects.GetContextualAlternates().Should().BeTrue();
        paragraph.Runs.Should().HaveCount(hasEmptyRun ? 1 : 0);
        if (hasEmptyRun) paragraph.Runs.Single().Formatting.Should().Be(StaleRun);
        paragraph.StyleId.Should().Be(StyleId); paragraph.BookmarkNames.Should().Equal("EmptyMarkSource");
        source.Story?.EnsureValidStructure();
    }

    private void AssertTypingAndHistory(DocumentView view, Source source)
    {
        var mark = source.Current().MarkFormatting;
        var defaults = source.Document.DefaultRun;
        var style = source.Document.Styles[StyleId].Run;
        var outer = source.Surface == "body" ? null : source.Document.Blocks[0] as Paragraph;
        var outerFormats = outer?.Runs.Select(run => run.Formatting).ToArray();
        var roots = source.Story?.OrderedBlocks!.ToArray();
        var aliases = source.Story?.Paragraphs.ToArray();
        var wrapper = source.Current().BlockContentControl;
        output.WriteLine("stage=real-public-InsertText surface={0}", source.Surface);
        view.InsertText("X");
        source.Current().PlainText.Should().Be("X");
        var inserted = source.Current().Runs.Single(run => run.Text == "X");
        output.WriteLine("stage=inserted-raw-font actualSize={0}", inserted.Formatting.FontSizePt);
        inserted.Formatting.FontSizePt.Should().Be(20);
        output.WriteLine("stage=inserted-raw-calt");
        inserted.Formatting.TextEffects.GetContextualAlternates().Should().BeTrue();
        output.WriteLine("stage=unrelated-raw-format-and-source-ownership");
        inserted.Formatting.Should().Be(Mark, "unrelated raw mark attributes must accompany the inserted text");
        source.Current().MarkFormatting.Should().Be(mark); source.Current().BlockContentControl.Should().Be(wrapper);
        source.Current().StyleId.Should().Be(StyleId); source.Current().BookmarkNames.Should().Equal("EmptyMarkSource");
        source.Document.DefaultRun.Should().Be(defaults); source.Document.Styles[StyleId].Run.Should().Be(style);
        if (outer is not null) outer.Runs.Select(run => run.Formatting).Should().Equal(outerFormats!);
        AssertCanonicalOwners(source, roots, aliases);
        output.WriteLine("stage=undo");
        view.Undo(); source.Current().PlainText.Should().BeEmpty(); source.Current().MarkFormatting.Should().Be(mark);
        source.Current().Runs.Should().HaveCount(source.OriginalRuns.Length);
        source.Current().Runs.Select(run => run.Formatting).Should().Equal(Enumerable.Repeat(StaleRun, source.OriginalRuns.Length));
        view.CanUndo.Should().BeFalse("the only source mutation was typing");
        AssertCanonicalOwners(source, roots, aliases);
        output.WriteLine("stage=redo");
        view.Redo(); source.Current().PlainText.Should().Be("X");
        source.Current().Runs.Single(run => run.Text == "X").Formatting.Should().Be(Mark);
        source.Current().MarkFormatting.Should().Be(mark); AssertCanonicalOwners(source, roots, aliases);
    }

    private static void AssertCanonicalOwners(Source source, Block[]? roots, Paragraph[]? aliases)
    {
        if (source.Story is not { } story) return;
        story.EnsureValidStructure(); story.OrderedBlocks.Should().Equal(roots!); story.Paragraphs.Should().Equal(aliases!);
        story.Paragraphs.Should().Contain(source.Paragraph, "the original source paragraph stays in its canonical story owner");
    }

    private sealed record Source(string Surface, TextDocument Document, Paragraph Paragraph,
        Shape? Shape, HeaderFooter? Story, int FlatIndex, Run[] OriginalRuns)
    {
        internal Paragraph Current() => Shape is null ? Paragraph : Shape.TextParagraphs[0];
    }

    private static Source Create(string surface, bool hasEmptyRun)
    {
        var document = DocumentEmbeddedFontTests.Document(); document.Blocks.Clear();
        document.Styles[StyleId] = new DocumentStyle { Id = StyleId, Name = "Empty mark source style", Run = StaleRun };
        var paragraph = new Paragraph { MarkFormatting = Mark, StyleId = StyleId };
        paragraph.BookmarkNames.Add("EmptyMarkSource");
        if (hasEmptyRun) paragraph.Runs.Add(new Run(string.Empty, StaleRun));
        HeaderFooter? story = null; Shape? shape = null; var flat = 0;
        if (surface == "body") document.Blocks.Add(paragraph);
        else
        {
            var outer = Text("outer source"); document.Blocks.Add(outer);
            if (surface == "cell") document.Blocks.Add(TableWith(paragraph));
            else if (surface == "shape")
            {
                shape = new Shape(ShapeKind.TextBox, 144, 108, "#FFFFFF")
                { Placement = new FloatingPlacement { Wrapping = ImageWrapping.InFront } };
                shape.TextParagraphs.Add(paragraph); outer.Runs.Add(new Run(shape.PlainText, StaleRun) { Shape = shape });
            }
            else
            {
                // The envelope is part of the valid source graph before ordered ownership is captured.
                paragraph.BlockContentControl = new(BlockContentControlKind.RichText, Tag: "Empty mark owner", LockMode: ContentControlLockMode.ControlLocked);
                if (surface == "header-root") story = HeaderFooter.FromOrderedBlocks(new Block[] { paragraph });
                else
                {
                    var table = TableWith(Text("before nested")); var cell = table.Rows[0].Cells[0];
                    cell.NestedTables.Add(TableWith(paragraph)); cell.NestedTableParagraphOffsets.Add(1); cell.Paragraphs.Add(Text("after nested"));
                    story = HeaderFooter.FromOrderedBlocks(new Block[] { table }); flat = 1;
                }
                if (surface == "header-root") document.Header = story;
                else document.Footer = story;
            }
        }
        return new(surface, document, paragraph, shape, story, flat, paragraph.Runs.ToArray());
    }

    private static void Enter(DocumentView view, Source source)
    {
        switch (source.Surface)
        {
            case "cell": view.PlaceCaretInCell(1, 0, 0, 0, 0); view.CellCaretInfo.Should().NotBeNull(); break;
            case "header-root":
            case "nested-footer-cell":
                view.PlaceCaretInHeaderFooter(source.Surface == "nested-footer-cell", source.FlatIndex, 0);
                view.HeaderFooterCaretInfo!.Value.ParaIdx.Should().Be(source.FlatIndex); break;
            case "shape":
                view.SelectFloating(0, 1); view.EnterSelectedShapeTextEditing().Should().BeTrue(); break;
        }
    }
    private static DocumentView Load(TextDocument document)
    {
        var view = new DocumentView(); view.LoadDocument(document);
        view.Measure(new Size(816, 1200)); view.Arrange(new Rect(0, 0, 816, 1200)); return view;
    }
    private static Table TableWith(Paragraph paragraph)
    { var table = Table.Create(1, 1); table.Rows[0].Cells[0].Paragraphs.Clear(); table.Rows[0].Cells[0].Paragraphs.Add(paragraph); return table; }
    private static Paragraph Text(string value) => new() { Runs = { new Run(value, StaleRun) } };
    private static Task Run(Action action) => Session.Dispatch(action, CancellationToken.None);
}
