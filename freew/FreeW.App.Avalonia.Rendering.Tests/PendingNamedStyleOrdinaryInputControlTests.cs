using System.Reflection;
using System.Text.Json;
using Avalonia;
using Avalonia.Headless;
using Avalonia.Input;
using FreeW.App.Avalonia.Editing;
using FreeW.App.Presentation.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Rendering.Tests;

/// <summary>Independent contrast: no character-style choice or pending insertion is made here.
/// The already-authored Strong source and the actual normal scalar input decide the result.</summary>
public sealed class PendingNamedStyleOrdinaryInputControlTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(EmbeddedFontSkiaApp).Assembly);

    [Theory]
    [InlineData("accepted-edit")]
    [InlineData("catalog-replacement")]
    public Task OrdinaryScalarInputBesideCurrentStrongHasNoPendingStyleAuthority(string shape) => Session.Dispatch(() =>
    {
        var source = DocumentEmbeddedFontTests.Document(); source.Blocks.Clear(); source.Styles.Clear(); source.TrackRevisions = false;
        BuiltInStyles.EnsureSeeded(source, "Strong");
        var paragraph = new Paragraph("BODY_BASE");
        paragraph.Runs.Add(new Run("FIRST", RunFormatting.Default with { Bold = true }) { StyleId = "Strong" });
        source.Blocks.Add(paragraph);
        source.Footnotes[7] = new Footnote(7) { Content = { new Paragraph("NOTE_BASE") } };
        source.Blocks.Add(new Paragraph { Runs = { new Run("References "), Run.FootnoteReference(7) } });
        using var open = new OpenDocumentEditingSession(source);
        using var editor = Editor(open); using var peer = Editor(open);
        AssertNoPending(editor); AssertNoPending(peer);
        if (shape == "accepted-edit")
        {
            peer.ApplyNamedStyle("Heading1").Should().Be("Heading1");
            paragraph.StyleId.Should().Be("Heading1"); peer.CanUndo.Should().BeTrue();
        }
        else
        {
            var prior = source.Styles["Strong"];
            source.Styles["Strong"] = new DocumentStyle(prior);
            source.Styles["Strong"].Should().NotBeSameAs(prior);
            source.Styles["Strong"].Run.Should().Be(prior.Run);
        }
        AssertNoPending(editor);
        paragraph.PlainText.Should().Be("BODY_BASEFIRST");
        var first = paragraph.Runs.Single(run => run.Text == "FIRST"); first.StyleId.Should().Be("Strong");
        var firstFormatting = first.Formatting; var paragraphStyle = paragraph.StyleId;
        var catalog = source.Styles.ToDictionary(pair => pair.Key, pair => pair.Value);
        var before = Snapshot(source); var beforeState = open.GetCommittedState();
        var transitions = new List<DocumentCommittedTransition>(); using var observe = open.ObserveCommittedTransitions(transitions.Add, _ => { });
        var input = new TextInputEventArgs { RoutedEvent = InputElement.TextInputEvent, Text = "SECOND" };
        editor.RaiseEvent(input); input.Handled.Should().BeTrue(); Layout(editor);
        AssertNoPending(editor);
        paragraph.PlainText.Should().Be("BODY_BASEFIRSTSECOND"); paragraph.StyleId.Should().Be(paragraphStyle);
        var combined = paragraph.Runs.Single(run => run.Text == "FIRSTSECOND");
        combined.StyleId.Should().Be("Strong", "the existing normal body input coalesces with its current left source run even without pending intent");
        combined.Formatting.Should().Be(firstFormatting); combined.Formatting.Bold.Should().BeTrue();
        DocumentRunFormattingResolver.Resolve(source, paragraph, combined).Bold.Should().BeTrue();
        source.Styles.Should().HaveCount(catalog.Count);
        foreach (var pair in catalog) source.Styles[pair.Key].Should().BeSameAs(pair.Value,
            "ordinary input cannot restore a retired or replaced catalog instance");
        transitions.Should().ContainSingle().Which.Kind.Should().Be(DocumentCommittedTransitionKind.HistoryCommit);
        var after = Snapshot(source); var acceptedState = open.GetCommittedState();
        acceptedState.Identity.Should().NotBe(beforeState.Identity);
        editor.Undo(); Snapshot(source).Should().Be(before); open.GetCommittedState().Identity.Should().Be(beforeState.Identity);
        editor.Redo(); Snapshot(source).Should().Be(after); open.GetCommittedState().Identity.Should().Be(acceptedState.Identity);
        foreach (var pair in catalog) source.Styles[pair.Key].Should().BeSameAs(pair.Value);
        AssertNoPending(editor); source.Footnotes[7].Content[0].PlainText.Should().Be("NOTE_BASE");
    }, CancellationToken.None);

    private static void AssertNoPending(DocumentView editor)
    {
        foreach (var name in new[] { "_pendingNamedStyle", "_pendingFontFormatting", "_pendingRunFmt" })
            typeof(DocumentView).GetField(name, BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(editor)
                .Should().BeNull("this independent control never chooses an insertion style or direct pending format");
    }
    private static DocumentView Editor(OpenDocumentEditingSession open)
    {
        var editor = new DocumentView(); editor.AttachDocument(open); Layout(editor);
        editor.FindNext("FIRST").Should().BeTrue(); editor.SelectedText.Should().Be("FIRST");
        var end = new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.End };
        editor.RaiseEvent(end); end.Handled.Should().BeTrue(); editor.SelectedText.Should().BeEmpty(); return editor;
    }
    private static string Snapshot(TextDocument source) => JsonSerializer.Serialize(new {
        Blocks = source.Blocks.Cast<object>().ToArray(), source.Footnotes,
        Styles = source.Styles.OrderBy(pair => pair.Key).ToArray() });
    private static void Layout(DocumentView editor) { editor.Measure(new Size(816, 1200)); editor.Arrange(new Rect(0, 0, 816, 1200)); }
}
