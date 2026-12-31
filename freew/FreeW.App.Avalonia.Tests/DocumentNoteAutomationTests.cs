using System.Threading;
using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;
using Avalonia.Headless;
using FreeW.App.Avalonia.Editing;
using FreeW.App.Presentation.DocumentView;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

public sealed class DocumentNoteAutomationTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(FreeWHeadlessApp).Assembly);

    [Fact]
    public async Task Note_invoke_opens_the_matching_note_without_editing_the_document()
    {
        await Session.Dispatch(() =>
        {
            var document = TextDocument.CreateEmpty();
            document.Footnotes[9] = new Footnote(9, "Footnote body");
            document.Endnotes[9] = new Endnote(9, "Endnote body");
            var view = new DocumentView();
            view.LoadDocument(document);
            var activated = new List<(bool Footnote, int Id)>();
            var edits = 0;
            view.NoteReferenceActivated += (footnote, id) => activated.Add((footnote, id));
            view.DocumentChanged += () => edits++;

            var root = ControlAutomationPeer.CreatePeerForElement(view);
            var groups = root.GetChildren();
            var footnotes = groups.Single(peer => peer.GetAutomationId() == "story:footnotes");
            var endnotes = groups.Single(peer => peer.GetAutomationId() == "story:endnotes");
            Assert.Null(footnotes.GetProvider<IInvokeProvider>());
            Assert.Null(endnotes.GetProvider<IInvokeProvider>());
            var footnote = footnotes.GetChildren().Single();
            var endnote = endnotes.GetChildren().Single();
            Assert.Equal("footnotes:9", footnote.GetAutomationId());
            Assert.Equal("endnotes:9", endnote.GetAutomationId());
            footnote.GetProvider<IInvokeProvider>()!.Invoke();
            endnote.GetProvider<IInvokeProvider>()!.Invoke();
            Assert.Equal(new[] { (true, 9), (false, 9) }, activated);
            Assert.Equal(0, edits);
        }, CancellationToken.None);
    }

    [Fact]
    public async Task Missing_or_mismatched_notes_do_not_activate()
    {
        await Session.Dispatch(() =>
        {
            var document = TextDocument.CreateEmpty();
            document.Footnotes[2] = new Footnote(2, "Footnote");
            var view = new DocumentView();
            view.LoadDocument(document);
            var node = view.AutomationSemanticTree().ById["footnotes:2"];
            Assert.False(view.TryActivateAutomationNote(node)); // No host handler.
            var activated = 0;
            view.NoteReferenceActivated += (_, _) => activated++;
            Assert.False(view.TryActivateAutomationNote(node with { Id = "endnotes:2" }));
            Assert.False(view.TryActivateAutomationNote(node with { Id = "footnotes:02" }));
            Assert.False(view.TryActivateAutomationNote(node with { Id = "footnotes:404" }));
            Assert.False(view.TryActivateAutomationNote(node with { Kind = DocumentAccessibilityNodeKind.Footnotes }));
            document.Footnotes.Remove(2);
            Assert.False(view.TryActivateAutomationNote(node));
            Assert.Equal(0, activated);
        }, CancellationToken.None);
    }
}
