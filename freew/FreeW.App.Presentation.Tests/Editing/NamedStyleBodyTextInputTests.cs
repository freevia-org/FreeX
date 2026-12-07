using FreeW.App.Presentation.Editing;

namespace FreeW.App.Presentation.Tests.Editing;

public sealed class NamedStyleBodyTextInputTests
{
    [Theory]
    [InlineData(false, false)] [InlineData(false, true)]
    [InlineData(true, false)] [InlineData(true, true)]
    public void NormalBodyCoordinatorPublishesTheLinkAndLazyDefinitionTogether(bool existing, bool tracked)
    {
        var document = Source(existing, out var paragraph); document.TrackRevisions = tracked;
        var session = new DocumentEditingSession(() => "Captured author", () => "2026-12-07T10:00:00Z"); session.LoadDocument(document);
        var before = session.Commands.GetCommittedState(); var published = 0;
        session.Changed += () =>
        {
            if (++published != 1) return;
            document.Styles.Should().ContainKey("Strong"); paragraph.Runs.Single(run => run.Text == "TYPED").StyleId.Should().Be("Strong");
        };
        session.Body.TryApplyTextInput(new(new(0, 4), new(0, 4)),
            new("TYPED", tracked, RunFormatting.Default with { Italic = true }, InheritHyperlink: false,
                Hyperlink: new("https://example.test/typed", null, "Typed target"), CharacterStyleId: "Strong"), out var result).Should().BeTrue();
        result.StyledInput.Should().NotBeNull(); result.StyledInput!.IsCurrent.Should().BeTrue(); result.Caret.Should().Be(new DocumentTextPosition(0, 9));
        var accepted = session.Commands.GetCommittedState(); var definition = document.Styles["Strong"];
        var run = paragraph.Runs.Single(run => run.Text == "TYPED"); run.StyleId.Should().Be("Strong"); run.Formatting.Italic.Should().BeTrue();
        run.HyperlinkUrl.Should().Be("https://example.test/typed"); run.HyperlinkTooltip.Should().Be("Typed target");
        run.Revision.Should().Be(tracked ? RevisionKind.Inserted : RevisionKind.None);
        run.RevisionAuthor.Should().Be(tracked ? "Captured author" : null);
        session.Commands.Undo().Should().BeTrue(); paragraph.PlainText.Should().Be("BASE"); document.Styles.ContainsKey("Strong").Should().Be(existing);
        session.Commands.GetCommittedState().Identity.Should().Be(before.Identity);
        session.Commands.Redo().Should().BeTrue(); paragraph.PlainText.Should().Be("BASETYPED"); document.Styles["Strong"].Should().BeSameAs(definition);
        session.Commands.GetCommittedState().Identity.Should().Be(accepted.Identity); published.Should().Be(3);
    }

    [Fact]
    public void StyledInputDoesNotReplaceSelectionsOrSeedOnEmptyInput()
    {
        var document = Source(false, out var paragraph); var session = new DocumentEditingSession(); session.LoadDocument(document);
        var before = session.Commands.GetCommittedState();
        session.Body.TryApplyTextInput(new(new(0, 0), new(0, 4)), new("X", false, CharacterStyleId: "Strong"), out _).Should().BeFalse();
        session.Body.TryApplyTextInput(new(new(0, 4), new(0, 4)), new("", false, CharacterStyleId: "Strong"), out _).Should().BeFalse();
        paragraph.PlainText.Should().Be("BASE"); document.Styles.Should().NotContainKey("Strong"); session.Commands.CanUndo.Should().BeFalse();
        session.Commands.GetCommittedState().Should().Be(before);
    }

    [Fact]
    public void RetiredBodyLeaseCannotSeedThroughTheNewCoordinatorInput()
    {
        var document = Source(false, out var paragraph); using var open = new OpenDocumentEditingSession(document);
        var session = new DocumentEditingSession(); var lease = open.AttachBodyView(session); lease.Dispose();
        Action input = () => session.Body.TryApplyTextInput(new(new(0, 4), new(0, 4)), new("X", false, CharacterStyleId: "Strong"), out _);
        input.Should().Throw<InvalidOperationException>(); paragraph.PlainText.Should().Be("BASE"); document.Styles.Should().NotContainKey("Strong");
    }

    [Fact]
    public void OrdinaryBodyPortDoesNotPretendANoteProjectionIsItsCanonicalCatalogOwner()
    {
        var document = Source(false, out var paragraph); document.Footnotes[7] = new Footnote(7) { Content = { new Paragraph("NOTE") } };
        using var open = new OpenDocumentEditingSession(document); var note = new DocumentEditingSession();
        using var lease = open.AttachNoteView(note, new TextDocument(), 7, true);
        note.Body.TryApplyTextInput(new(new(0, 4), new(0, 4)), new("X", false, CharacterStyleId: "Strong"), out _).Should().BeFalse();
        document.Footnotes[7].Content[0].PlainText.Should().Be("NOTE"); paragraph.PlainText.Should().Be("BASE");
        document.Styles.Should().NotContainKey("Strong"); note.Document.Styles.Should().NotContainKey("Strong");
    }
    private static TextDocument Source(bool existing, out Paragraph paragraph)
    {
        var document = new TextDocument(); document.Blocks.Add(paragraph = new Paragraph("BASE"));
        if (existing) document.Styles["Strong"] = BuiltInStyles.Find("Strong")!.Create(); return document;
    }
}
