using System.Reflection;
using System.Text.Json;
using Avalonia;
using Avalonia.Headless;
using Avalonia.Threading;
using Free.Shared.Ribbon;
using FreeW.App.Avalonia.Editing;
using FreeW.App.Presentation.Editing;
using FreeW.App.Presentation.Ribbon;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Rendering.Tests;

public sealed class HeaderFooterPromptAffinityTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(EmbeddedFontSkiaApp).Assembly);

    public static IEnumerable<object[]> PromptCases =>
        from footer in new[] { false, true }
        from change in new[] { "current", "body", "other-slot", "cancel", "rebind", "retire", "protection", "final", "replace-slot", "in-place-text", "in-place-format", "in-place-metadata", "section-path", "complex-current", "complex-body", "resource" }
        select new object[] { footer, change };

    [Theory]
    [MemberData(nameof(PromptCases))]
    public Task PromptRetainsItsOriginalOwnerSlotAndCurrentEditPermission(bool footer, string change) => Session.Dispatch<bool>(async () =>
    {
        var a = Document("A"); var b = Document("B");
        if (change.StartsWith("complex-", StringComparison.Ordinal))
            SetSlot(a, footer, HeaderFooter.FromOrderedBlocks(Slot(a, footer)!.Paragraphs));
        if (change == "resource") Slot(a, footer)!.Paragraphs[0].Runs[0].CommentId = 7;
        using var openA = new OpenDocumentEditingSession(a); using var openB = new OpenDocumentEditingSession(b);
        using var origin = new DocumentView(); using var peer = new DocumentView();
        origin.AttachDocument(openA); peer.AttachDocument(openA); Layout(origin); Layout(peer);
        origin.InsertText("history"); origin.Undo(); origin.CanRedo.Should().BeTrue();
        var answer = new TaskCompletionSource<string?>(); var asked = 0;
        var oldSlot = Slot(a, footer)!;
        var registry = Registry(origin, (requestedFooter, initial) =>
        {
            requestedFooter.Should().Be(footer); initial.Should().Be(oldSlot.PlainText);
            asked++; return answer.Task;
        });
        registry.TryGet(new RibbonCommandId(footer ? "freew.footer" : "freew.header"), out var command).Should().BeTrue();
        command!.Execute(RibbonCommandContext.Empty); asked.Should().Be(1);
        answer.Task.IsCompleted.Should().BeFalse();

        switch (change)
        {
            case "body": case "complex-body": peer.InsertText("peer body"); break;
            case "other-slot": peer.ApplyHeaderFooterText(!footer, "independent opposite slot"); break;
            case "rebind": origin.AttachDocument(openB); Layout(origin); break;
            case "retire": origin.Dispose(); break;
            case "protection": peer.SetProtection(ProtectionMode.ReadOnly); origin.IsEditingLocked.Should().BeTrue(); break;
            case "final": peer.SetMarkedAsFinal(true); origin.IsEditingLocked.Should().BeTrue(); break;
            case "replace-slot": SetSlot(a, footer, new HeaderFooter { Paragraphs = { new Paragraph("peer replacement") } }); openA.RecordExternalMutation(); peer.InvalidateAfterExternalMutation(); break;
            case "in-place-text": oldSlot.Paragraphs[0].Runs[0].Text = "peer inline edit"; openA.RecordExternalMutation(); peer.InvalidateAfterExternalMutation(); break;
            case "in-place-format": oldSlot.Paragraphs[0].Runs[0].Formatting = oldSlot.Paragraphs[0].Runs[0].Formatting with { Bold = true }; openA.RecordExternalMutation(); peer.InvalidateAfterExternalMutation(); break;
            case "in-place-metadata": oldSlot.Paragraphs[1].Runs[0].FieldLocked = true; openA.RecordExternalMutation(); peer.InvalidateAfterExternalMutation(); break;
            case "section-path": ((Paragraph)a.Blocks[0]).SectionBreak = new Section(new PageSettings(), SectionBreakKind.NextPage); openA.RecordExternalMutation(); peer.InvalidateAfterExternalMutation(); break;
            case "resource": a.Comments[7].Content[0].Runs[0].Text = "peer accepted resource edit"; openA.RecordExternalMutation(); peer.InvalidateAfterExternalMutation(); break;
        }
        var aBefore = JsonSerializer.Serialize(a); var bBefore = JsonSerializer.Serialize(b);
        var opposite = Slot(a, !footer); var bodyBefore = JsonSerializer.Serialize(a.Blocks);
        var oldBefore = JsonSerializer.Serialize(oldSlot); var stateA = openA.GetCommittedState(); var stateB = openB.GetCommittedState();
        var undo = origin.CanUndo; var redo = origin.CanRedo; var selection = origin.SelectedText;
        var receipts = new List<DocumentCommittedTransition>(); var refreshes = 0;
        using var observation = openA.ObserveCommittedTransitions(receipts.Add, _ => { });
        peer.DocumentChanged += () => refreshes++;
        answer.SetResult(change == "cancel" ? null : "accepted prompt");
        await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);

        var accepted = change is "current" or "body" or "other-slot" or "complex-current";
        if (accepted)
        {
            Slot(a, footer)!.PlainText.Should().Contain("accepted prompt");
            Slot(a, footer)!.Paragraphs.SelectMany(p => p.Runs).Should().Contain(r => r.FieldKind == RunFieldKind.PageNumber);
            receipts.Should().ContainSingle().Which.Kind.Should().Be(DocumentCommittedTransitionKind.ExternalMutation);
            openA.GetCommittedState().Identity.Should().NotBe(stateA.Identity); refreshes.Should().Be(1);
            Slot(a, !footer).Should().BeSameAs(opposite);
            JsonSerializer.Serialize(a.Blocks).Should().Be(bodyBefore);
            a.Comments[7].PlainText.Should().Be("resource sentinel");
        }
        else
        {
            JsonSerializer.Serialize(a).Should().Be(aBefore, "a delayed result must not overwrite a changed or inaccessible source");
            JsonSerializer.Serialize(oldSlot).Should().Be(oldBefore, "a detached original slot is not an alternate write target");
            receipts.Should().BeEmpty(); openA.GetCommittedState().Identity.Should().Be(stateA.Identity); refreshes.Should().Be(0);
        }
        JsonSerializer.Serialize(b).Should().Be(bBefore); openB.GetCommittedState().Identity.Should().Be(stateB.Identity);
        origin.CanUndo.Should().Be(undo); origin.CanRedo.Should().Be(redo); origin.SelectedText.Should().Be(selection);
        return true;
    }, CancellationToken.None);

    [Theory]
    [InlineData(false, false)] [InlineData(false, true)]
    [InlineData(true, false)] [InlineData(true, true)]
    public Task DirectPromptResultCannotBypassCurrentCanonicalEditingPermission(bool footer, bool final) => Session.Dispatch(() =>
    {
        var document = Document("direct"); using var open = new OpenDocumentEditingSession(document);
        using var origin = new DocumentView(); using var peer = new DocumentView();
        origin.AttachDocument(open); peer.AttachDocument(open); Layout(origin); Layout(peer);
        if (final) peer.SetMarkedAsFinal(true); else peer.SetProtection(ProtectionMode.ReadOnly);
        origin.IsEditingLocked.Should().BeTrue(); var before = JsonSerializer.Serialize(document); var state = open.GetCommittedState();
        var receipts = new List<DocumentCommittedTransition>(); using var observation = open.ObserveCommittedTransitions(receipts.Add, _ => { });
        origin.ApplyHeaderFooterText(footer, "must refuse");
        JsonSerializer.Serialize(document).Should().Be(before); receipts.Should().BeEmpty(); open.GetCommittedState().Identity.Should().Be(state.Identity);
    }, CancellationToken.None);

    private static TextDocument Document(string label)
    {
        var document = DocumentEmbeddedFontTests.Document(); document.Blocks.Clear(); document.Blocks.Add(new Paragraph(label + " body"));
        HeaderFooter Story(string text) => new() { Paragraphs = { new Paragraph(text), new Paragraph { Runs = { new Run("page-cache") { FieldKind = RunFieldKind.PageNumber } } } } };
        document.Header = Story(label + " header"); document.Footer = Story(label + " footer");
        document.Comments[7] = new Comment(7, "resource sentinel");
        document.Blocks.Add(new Paragraph { Runs = { new Run("independent resource anchor") { CommentId = 7 } } }); return document;
    }
    private static HeaderFooter? Slot(TextDocument document, bool footer) => footer ? document.Footer : document.Header;
    private static void SetSlot(TextDocument document, bool footer, HeaderFooter value) { if (footer) document.Footer = value; else document.Header = value; }
    private static void Layout(DocumentView view) { view.Measure(new Size(816, 1200)); view.Arrange(new Rect(0, 0, 816, 1200)); }
    private static RibbonCommandRegistry Registry(DocumentView view, Func<bool, string, Task<string?>> ask)
    {
        var ports = new FreeWRibbonHostExecutionPorts(
            Open: () => { }, Save: () => { }, Cut: () => { }, Copy: () => { }, Paste: () => { }, Backstage: () => { }, NewDocument: () => { },
            ToggleNavigationPane: () => { }, ToggleReviewingPane: () => { }, ToggleRevealFormatting: () => { }, OpenFindReplaceDialog: () => { },
            SetPrintLayout: () => { }, SetWebLayout: () => { }, SetDraftView: () => { }, OpenFontDialog: () => { }, OpenParagraphDialog: () => { },
            OpenPageSetupDialog: () => { }, ToggleOrientation: () => { }, ApplyMarginPreset: _ => { }, ApplyPaperSize: _ => { }, InsertPicture: () => { },
            OpenWordCountDialog: () => { }, ApplyZoom: (_, _) => { }, AskHeaderFooterText: ask);
        // Invoke the shipping registry without enabling the separate host-test support assembly contract.
        var type = typeof(DocumentView).Assembly.GetType("FreeW.App.Avalonia.Ribbon.FreeWAvaloniaRibbonCommands", throwOnError: true)!;
        return (RibbonCommandRegistry)type.GetMethod("Build", BindingFlags.Public | BindingFlags.Static, null,
            new[] { typeof(DocumentView), typeof(FreeWRibbonHostExecutionPorts) }, null)!.Invoke(null, new object[] { view, ports })!;
    }
}
