using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Interactivity;
using FreeW.App.Avalonia.Editing;
using FreeW.App.Presentation.ContextMenus;
using FreeW.App.Presentation.Proofing;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

public sealed class GrammarContextMenuTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(FreeWHeadlessApp).Assembly);

    [Fact]
    public Task ContextMenuPlacesGrammarActionsBeforeStandardEditorCommands() => Session.Dispatch(() =>
    {
        var fixture = View("She ate a apple");
        using var view = fixture.View;
        view.MoveCaretToBlockForTest(0, 8);
        view.CurrentProofingDiagnostic.Should().Match<ProofingDiagnostic>(item => item.Kind == ProofingDiagnosticKind.Grammar);

        view.OpenEditorContextMenuForTests();
        var items = view.ActiveContextMenuForTests!.Items.OfType<MenuItem>().ToArray();
        var tags = items.Select(item => item.Tag as string).ToArray();
        tags[0].Should().Be(ProofingContextMenuPlanner.GrammarRuleHeader);
        items[0].IsEnabled.Should().BeFalse();
        tags.Should().Contain(tag => tag != null
            && tag.StartsWith(ProofingContextMenuPlanner.GrammarReplacementPrefix, StringComparison.Ordinal));
        tags.Should().Contain(ProofingContextMenuPlanner.GrammarIgnoreOnce);
        tags.Should().Contain(ProofingContextMenuPlanner.GrammarIgnoreRule);
        Array.IndexOf(tags, FreeWContextMenuPlanner.EditorUndo).Should().BeGreaterThan(
            Array.IndexOf(tags, ProofingContextMenuPlanner.GrammarIgnoreRule));
    }, CancellationToken.None);

    [Fact]
    public Task GrammarSuggestionUsesTheUndoableBodyEditPath() => Session.Dispatch(() =>
    {
        var fixture = View("She ate a apple");
        using var view = fixture.View;
        var document = fixture.Document;
        view.MoveCaretToBlockForTest(0, 8);
        view.OpenEditorContextMenuForTests();

        ClickMenuCommand(view, ProofingContextMenuPlanner.GrammarReplacementPrefix + "0");

        document.Blocks.OfType<Paragraph>().Single().PlainText.Should().Be("She ate an apple");
        view.CanUndo.Should().BeTrue();
        view.Undo();
        document.Blocks.OfType<Paragraph>().Single().PlainText.Should().Be("She ate a apple");
        view.CanUndo.Should().BeFalse();
    }, CancellationToken.None);

    [Fact]
    public Task GrammarIgnoreOnceAndIgnoreRuleRemoveTheirVisibleIssue() => Session.Dispatch(() =>
    {
        const string text = "She ate a apple and he ate a egg and the the pear";
        var fixture = View(text);
        using var view = fixture.View;
        view.MoveCaretToBlockForTest(0, text.IndexOf("a apple", StringComparison.Ordinal));
        view.OpenEditorContextMenuForTests();
        ClickMenuCommand(view, ProofingContextMenuPlanner.GrammarIgnoreOnce);

        view.MoveCaretToBlockForTest(0, text.IndexOf("a apple", StringComparison.Ordinal));
        view.CurrentProofingDiagnostic.Should().BeNull();
        var secondIssue = text.IndexOf("a egg", StringComparison.Ordinal);
        view.MoveCaretToBlockForTest(0, secondIssue);
        view.CurrentProofingDiagnostic.Should().Match<ProofingDiagnostic>(item =>
            item.Kind == ProofingDiagnosticKind.Grammar && item.RuleId == GrammarRuleIds.IndefiniteArticle);

        view.OpenEditorContextMenuForTests();
        ClickMenuCommand(view, ProofingContextMenuPlanner.GrammarIgnoreRule);
        view.MoveCaretToBlockForTest(0, secondIssue);
        view.CurrentProofingDiagnostic.Should().BeNull();
        view.MoveCaretToBlockForTest(0, text.LastIndexOf("the", StringComparison.Ordinal));
        view.CurrentProofingDiagnostic.Should().Match<ProofingDiagnostic>(item =>
            item.Kind == ProofingDiagnosticKind.Grammar && item.RuleId == GrammarRuleIds.RepeatedWord);

        view.MoveCaretToBlockForTest(0, text.IndexOf("a apple", StringComparison.Ordinal));
        view.OpenEditorContextMenuForTests();
        view.ActiveContextMenuForTests!.Items.OfType<MenuItem>()
            .Select(item => item.Tag as string)
            .Should().NotContain(tag => tag != null
                && tag.StartsWith(ProofingContextMenuPlanner.GrammarReplacementPrefix, StringComparison.Ordinal));
    }, CancellationToken.None);

    [Fact]
    public Task HiddenGrammarUnderlineDoesNotOpenTheGrammarMenu() => Session.Dispatch(() =>
    {
        var document = TextDocument.CreateEmpty();
        document.Blocks.Clear();
        document.Blocks.Add(new Paragraph("She ate a apple"));
        document.HideGrammaticalErrors = true;
        using var view = new DocumentView();
        view.LoadDocument(document);
        view.Measure(new Size(900, 2000));
        view.MoveCaretToBlockForTest(0, 8);

        view.OpenEditorContextMenuForTests();

        view.ActiveContextMenuForTests!.Items.OfType<MenuItem>()
            .Select(item => item.Tag as string)
            .Should().NotContain(tag => tag != null
                && tag.StartsWith(ProofingContextMenuPlanner.GrammarReplacementPrefix, StringComparison.Ordinal));
    }, CancellationToken.None);

    [Fact]
    public Task HiddenSpellingUnderlineDoesNotSuppressAnOverlappingVisibleGrammarMenu() => Session.Dispatch(() =>
    {
        var fixture = View("teh teh");
        using var view = fixture.View;
        fixture.Document.HideSpellingErrors = true;
        view.MoveCaretToBlockForTest(0, 5);
        view.CurrentProofingDiagnostic.Should().Match<ProofingDiagnostic>(item =>
            item.Kind == ProofingDiagnosticKind.Spelling);

        view.OpenEditorContextMenuForTests();

        var tags = view.ActiveContextMenuForTests!.Items.OfType<MenuItem>()
            .Select(item => item.Tag as string)
            .ToArray();
        tags[0].Should().Be(ProofingContextMenuPlanner.GrammarRuleHeader);
        tags.Should().Contain(ProofingContextMenuPlanner.GrammarIgnoreOnce);
        tags.Should().NotContain(tag => tag != null
            && tag.StartsWith(FreeWContextMenuPlanner.EditorSpellingReplacementPrefix, StringComparison.Ordinal));
    }, CancellationToken.None);

    private static (DocumentView View, TextDocument Document) View(string text)
    {
        var document = TextDocument.CreateEmpty();
        document.Blocks.Clear();
        document.Blocks.Add(new Paragraph(text));
        document.HideGrammaticalErrors = false;
        var view = new DocumentView();
        view.LoadDocument(document);
        view.Measure(new Size(900, 2000));
        return (view, document);
    }

    private static void ClickMenuCommand(DocumentView view, string commandId)
    {
        var item = view.ActiveContextMenuForTests!.Items.OfType<MenuItem>()
            .Single(candidate => string.Equals(candidate.Tag as string, commandId, StringComparison.Ordinal));
        item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
    }
}
