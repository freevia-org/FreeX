using Avalonia;
using Avalonia.Headless;
using Avalonia.Input;
using FreeW.App.Avalonia.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

public sealed class HeaderFooterProofingLanguageTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(FreeWHeadlessApp).Assembly);

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public Task ProofingAppliesToStoryTextAndUndoes(bool footer, bool select) => Session.Dispatch(() =>
    {
        var document = TextDocument.CreateEmpty();
        var paragraph = new Paragraph("alpha beta");
        var story = new HeaderFooter { Paragraphs = { paragraph } };
        if (footer) document.Footer = story; else document.Header = story;
        var view = new DocumentView();
        view.LoadDocument(document);
        view.Measure(new Size(900, 2000));
        view.PlaceCaretInHeaderFooter(footer, 0, select ? 0 : 2);
        if (select)
            for (var i = 0; i < 5; i++)
                view.RaiseKeyDownForContextMenuTests(new KeyEventArgs
                {
                    Key = Key.Right, KeyModifiers = KeyModifiers.Shift, RoutedEvent = DocumentView.KeyDownEvent
                });

        view.SetProofingLanguage("fr-FR");
        var languages = paragraph.Runs.SelectMany(r => r.Text.Select(_ => r.Formatting.LanguageTag)).ToArray();
        Assert.All(languages.Take(5), language => Assert.Equal("fr-FR", language));
        Assert.All(languages.Skip(5), language => Assert.Null(language));
        view.Undo();
        Assert.All(paragraph.Runs, run => Assert.Null(run.Formatting.LanguageTag));
        Assert.False(view.CanUndo);
    }, CancellationToken.None);
}
