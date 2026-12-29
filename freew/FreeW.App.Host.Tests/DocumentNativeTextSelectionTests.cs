using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using FreeW.App.Host.Editing;

namespace FreeW.App.Host.Tests;

public sealed class DocumentNativeTextSelectionTests
{
    [StaFact]
    public void Native_text_pattern_selects_a_subrange_without_replacing_document_text()
    {
        var document = TextDocument.CreateEmpty();
        document.Blocks.Clear();
        document.Blocks.Add(new Paragraph("Alpha beta gamma"));
        var view = new DocumentView();
        view.LoadModel(document);

        var peer = UIElementAutomationPeer.CreatePeerForElement(view);
        var provider = peer.GetPattern(PatternInterface.Text).Should().BeAssignableTo<ITextProvider>().Subject;
        var range = provider.DocumentRange.FindText("beta", backward: false, ignoreCase: false);
        range.Should().NotBeNull();
        range!.Select();
        provider.GetSelection().Should().ContainSingle().Which.GetText(-1).Should().Be("beta");
        ((Paragraph)document.Blocks[0]).PlainText.Should().Be("Alpha beta gamma");
    }
}
