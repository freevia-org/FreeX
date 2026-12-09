using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Media;
using FreeW.App.Avalonia.Editing;
using FreeW.App.Presentation.Editing;
using FreeW.Core.Model;
using ModelRun = FreeW.Core.Model.Run;
using Paint = FreeW.App.Avalonia.Rendering.Tests.BodyTableGlyphPdfSaveTests;

namespace FreeW.App.Avalonia.Rendering.Tests;

public sealed class LiveNoteSelectAllTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(EmbeddedFontSkiaApp).Assembly);
    private static readonly Color FieldColor = Color.Parse("#602B80");

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task BothSelectAllApisUseTheWholeLiveDateDisplayWithoutEditingItsCachedSource(bool textApi) => Run(() =>
    {
        using var fixture = new Fixture(empty: false);
        var paragraph = fixture.Paragraph!; var field = paragraph.Runs.Single();
        var before = fixture.Owner.GetCommittedState(); var changes = 0;
        fixture.Owner.Changed += () => changes++;
        // Observe the actual live field display, rather than assuming a clock value or cached TARGET length.
        var painted = Paint.Capture(fixture.View.Render, FieldColor);
        painted.Runs.Should().OnlyContain(run => run.Glyphs.Length > 0);
        var displayed = painted.Text;
        displayed.Should().NotBeNullOrEmpty(); displayed.Should().NotBe("TARGET");
        displayed.Length.Should().NotBe(field.Text.Length, "the fixture distinguishes resolved and cached endpoints");
        fixture.View.Focus().Should().BeTrue();
        if (textApi) fixture.View.SelectAllText(); else fixture.View.SelectAll();
        fixture.View.SelectedText.Should().Be(displayed, "both endpoints cover the actual resolved atomic field");
        paragraph.PlainText.Should().Be("TARGET"); paragraph.Runs.Should().ContainSingle().Which.Should().BeSameAs(field);
        field.FieldKind.Should().Be(RunFieldKind.Date); field.FieldLocked.Should().BeFalse();
        fixture.View.Document.Blocks.Should().ContainSingle().Which.Should().BeSameAs(paragraph);
        fixture.Document.Footnotes[7].Content.Should().ContainSingle().Which.Should().BeSameAs(paragraph);
        fixture.Body.SelectedText.Should().Be("BODY_TRAP");
        fixture.Owner.GetCommittedState().Should().Be(before); changes.Should().Be(0);
        fixture.View.CanUndo.Should().BeFalse(); fixture.View.CanRedo.Should().BeFalse();
    });

    [Fact]
    public Task RetiredNoteOwnerCannotUseTheOldProjectedParagraphAsASelectAllTarget() => Run(() =>
    {
        using var fixture = new Fixture(empty: false);
        var original = fixture.Paragraph!;
        var replacement = new Paragraph { Runs = { new ModelRun("TARGET", original.Runs[0].Formatting)
            { FieldKind = RunFieldKind.Date } } };
        fixture.Document.Footnotes[7] = new Footnote(7) { Content = { replacement } };
        var changes = 0; fixture.Owner.Changed += () => changes++;
        fixture.View.SelectAllText(); fixture.View.SelectedText.Should().BeEmpty();
        fixture.View.SelectAll(); fixture.View.SelectedText.Should().BeEmpty();
        fixture.View.Document.Blocks.Should().ContainSingle().Which.Should().BeSameAs(original);
        fixture.Document.Footnotes[7].Content.Should().ContainSingle().Which.Should().BeSameAs(replacement);
        original.PlainText.Should().Be("TARGET"); replacement.PlainText.Should().Be("TARGET");
        fixture.Body.SelectedText.Should().Be("BODY_TRAP"); changes.Should().Be(0);
        fixture.View.CanUndo.Should().BeFalse(); fixture.View.CanRedo.Should().BeFalse();
    });

    [Fact]
    public Task SelectingAnEmptyLiveNoteDoesNotMaterializeCanonicalContentOrHistory() => Run(() =>
    {
        using var fixture = new Fixture(empty: true);
        var placeholder = fixture.View.Document.Blocks.Single();
        var before = fixture.Owner.GetCommittedState(); var changes = 0;
        fixture.Owner.Changed += () => changes++;
        fixture.View.SelectAllText(); fixture.View.SelectedText.Should().BeEmpty();
        fixture.View.SelectAll(); fixture.View.SelectedText.Should().BeEmpty();
        fixture.Document.Footnotes[7].Content.Should().BeEmpty();
        fixture.View.Document.Blocks.Should().ContainSingle().Which.Should().BeSameAs(placeholder);
        ((Paragraph)placeholder).Runs.Should().BeEmpty();
        fixture.Body.SelectedText.Should().Be("BODY_TRAP");
        fixture.Owner.GetCommittedState().Should().Be(before); changes.Should().Be(0);
        fixture.View.CanUndo.Should().BeFalse(); fixture.View.CanRedo.Should().BeFalse();
    });

    private sealed class Fixture : IDisposable
    {
        internal readonly TextDocument Document;
        internal readonly OpenDocumentEditingSession Owner;
        internal readonly DocumentView Body;
        internal readonly DocumentView View;
        internal readonly Paragraph? Paragraph;
        private readonly Window _window;
        internal Fixture(bool empty)
        {
            Document = DocumentEmbeddedFontTests.Document(); Document.Blocks.Clear();
            Document.Blocks.Add(new Paragraph("BODY_TRAP"));
            Document.Blocks.Add(new Paragraph { Runs = { ModelRun.FootnoteReference(7) } });
            var note = new Footnote(7); Document.Footnotes[7] = note;
            if (!empty)
            {
                Paragraph = new Paragraph { Runs = { new ModelRun("TARGET",
                    DocumentEmbeddedFontTests.Formatting() with { ColorHex = "602B80" })
                    { FieldKind = RunFieldKind.Date } } };
                note.Content.Add(Paragraph);
            }
            Owner = new OpenDocumentEditingSession(Document);
            Body = new DocumentView(); Body.AttachDocument(Owner); Layout(Body);
            Body.FindNext("BODY_TRAP").Should().BeTrue();
            View = new DocumentView(); View.AttachNoteDocument(new TextDocument(), Owner, 7, true, "1");
            _window = new Window { Content = View, Width = 816, Height = 1200 };
            _window.Show(); Layout(View);
        }
        public void Dispose() { _window.Close(); View.Dispose(); Body.Dispose(); Owner.Dispose(); }
    }

    private static Task Run(Action action) => Session.Dispatch(action, CancellationToken.None);
    private static void Layout(DocumentView view)
    { view.Measure(new Size(816, 1200)); view.Arrange(new Rect(0, 0, 816, 1200)); }
}
