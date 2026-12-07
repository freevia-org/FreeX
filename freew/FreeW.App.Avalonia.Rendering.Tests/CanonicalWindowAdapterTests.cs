using Avalonia;
using Avalonia.Headless;
using FreeW.App.Avalonia.Editing;
using FreeW.App.Presentation.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Rendering.Tests;

public sealed class CanonicalWindowAdapterTests
{
    private static readonly HeadlessUnitTestSession Session = HeadlessUnitTestSession.GetOrStartForAssembly(typeof(EmbeddedFontSkiaApp).Assembly);
    private static TextDocument Document(string text) { var d = DocumentEmbeddedFontTests.Document(); d.Blocks.Clear(); d.Blocks.Add(new Paragraph(text)); return d; }
    private static void Layout(DocumentView view) { view.Measure(new Size(900, 1000)); view.Arrange(new Rect(0, 0, 900, 1000)); }

    [Fact]
    public Task ExistingSplitAdapterBindsTheCanonicalAuthorityAndSurvivesItsFirstRenderer() => Session.Dispatch(() =>
    {
        var d = Document("SOURCE"); using var owner = new OpenDocumentEditingSession(d);
        using var origin = new DocumentView(); using var split = new DocumentView(); origin.AttachDocument(owner); split.LoadSharedDocument(origin);
        Layout(origin); Layout(split); origin.FindNext("SOURCE").Should().BeTrue(); origin.InsertText("ACCEPTED"); origin.Dispose();
        owner.AttachedViewCount.Should().Be(1); split.IsEditingLocked.Should().BeFalse();
        split.FindNext("ACCEPTED").Should().BeTrue(); split.InsertText("PEER_EDIT"); d.PlainText.Should().Contain("PEER_EDIT");
        split.Undo(); d.PlainText.Should().Contain("ACCEPTED"); split.Undo(); d.PlainText.Should().Contain("SOURCE");
    }, CancellationToken.None);

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task ExistingNotesPaneAdapterBindsDirectlyAndSurvivesTheBodyRenderer(bool footnote) => Session.Dispatch(() =>
    {
        var d = Document("BODY"); if (footnote) d.Footnotes[7] = new Footnote(7, "NOTE"); else d.Endnotes[7] = new Endnote(7, "NOTE");
        using var owner = new OpenDocumentEditingSession(d); using var body = new DocumentView(); using var note = new DocumentView();
        body.AttachDocument(owner); note.LoadLiveNoteDocument(new TextDocument(), body, 7, footnote, "1"); Layout(note); body.Dispose();
        owner.AttachedViewCount.Should().Be(1); note.IsEditingLocked.Should().BeFalse();
        note.FindNext("NOTE").Should().BeTrue(); note.InsertText("EDITED_NOTE");
        var content = footnote ? d.Footnotes[7].Content : d.Endnotes[7].Content;
        content.Single().PlainText.Should().Contain("EDITED_NOTE"); ((Paragraph)d.Blocks[0]).PlainText.Should().Be("BODY");
        note.Undo(); (footnote ? d.Footnotes[7].Content : d.Endnotes[7].Content).Single().PlainText.Should().Contain("NOTE").And.NotContain("EDITED_NOTE");
    }, CancellationToken.None);

    [Fact]
    public Task FailedAttachmentRollbackRestoresOnlyTheSameCanonicalViewSelection() => Session.Dispatch(() =>
    {
        var d = Document("SELECT_TOKEN"); using var owner = new OpenDocumentEditingSession(d);
        using var view = new DocumentView(); view.AttachDocument(owner); Layout(view); view.FindNext("SELECT_TOKEN").Should().BeTrue();
        var rollback = view.CaptureDocumentAttachmentRollback(); using var candidate = new OpenDocumentEditingSession(Document("OTHER"));
        view.AttachDocument(candidate); Layout(view); rollback(); Layout(view);
        view.Document.Should().BeSameAs(d); view.SelectedText.Should().Be("SELECT_TOKEN"); owner.AttachedViewCount.Should().Be(1);
        candidate.AttachedViewCount.Should().Be(0); d.PlainText.Should().Contain("SELECT_TOKEN");
    }, CancellationToken.None);
}
