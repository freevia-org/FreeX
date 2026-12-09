using System.Text.Json;
using Avalonia.Input.TextInput;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Rendering.Tests;

public sealed partial class BodyPreeditLifecycleBoundaryTests
{
    [Fact]
    public Task ClearedPromotedClientCannotPrepareLatePreeditAfterRawCharacterStyleChange() => Run(() =>
    {
        // Independent, already-authored literal appearance and caret for the first
        // visible draft. This is not a copy of the preedit projection algorithm.
        using var literal = new Fixture(text: "VISIBLETAIL", selection: "VISIBLE", configure: document =>
        {
            var raw = DocumentEmbeddedFontTests.Formatting() with { LanguageTag = "en-US", ColorHex = "#602B80" };
            document.DefaultRun = raw;
            document.Styles["Normal"] = new DocumentStyle { Id = "Normal", Name = "Normal", IsDefault = true, Run = raw };
            document.Paragraphs.Single().Runs.Single().Formatting = raw;
        });
        var expectedPaint = Capture(literal.View); var expectedCaret = Client(literal.View).CursorRectangle;
        literal.AssertUntouched();
        using var fixture = StyledFixture("plain");
        StyledSourcePreconditions(fixture, "plain");
        var old = Client(fixture.View);
        old.SupportsPreedit.Should().BeTrue(); (old is ITextCompositionClient).Should().BeTrue();
        var ordinaryPaint = Capture(fixture.View);
        old.SetPreeditText("VISIBLE", 7); Layout(fixture.View);
        AssertPaint(fixture.View, expectedPaint); AssertRectangle(old.CursorRectangle, expectedCaret);
        fixture.AssertUntouched();
        old.SetPreeditText(null); Layout(fixture.View);
        AssertPaint(fixture.View, ordinaryPaint); fixture.AssertUntouched();

        var paragraph = fixture.Document.Paragraphs.Single();
        var suffix = paragraph.Runs[1];
        suffix.StyleId = "CaseSmall"; // Deliberate public raw authoring; no DocumentChanged or client requery.
        // The baseline belongs AFTER that intentional mutation. In particular, do
        // not compare against Fixture.AssertUntouched's original plain snapshot.
        var source = Snapshot(fixture.Document); var rawSuffix = JsonSerializer.Serialize(suffix);
        var catalog = StyledCatalog(fixture.Document); var owners = fixture.Document.Styles.ToArray();
        var state = fixture.File.Editing.GetCommittedState(); var dirty = fixture.File.IsDirty;
        var saved = fixture.File.SavedIdentity;
        var transitions = new List<DocumentCommittedTransition>(); var faults = new List<DocumentCommittedObserverFault>();
        using var observe = fixture.File.Editing.ObserveCommittedTransitions(transitions.Add, faults.Add);

        // Critically, exercise the OLD direct callback before requesting a fresh
        // client: requery itself would retire the old promoted capability.
        old.SetPreeditText("LATE", 2); Layout(fixture.View);
        AssertPaint(fixture.View, ordinaryPaint);
        fixture.View.SelectedText.Should().Be("DROP");
        Snapshot(fixture.Document).Should().Be(source);
        JsonSerializer.Serialize(suffix).Should().Be(rawSuffix);
        paragraph.Runs[1].Should().BeSameAs(suffix);
        fixture.File.Editing.GetCommittedState().Should().Be(state);
        fixture.File.IsDirty.Should().Be(dirty); fixture.File.SavedIdentity.Should().Be(saved);
        transitions.Should().BeEmpty(); faults.Should().BeEmpty();

        var current = Client(fixture.View); current.Should().NotBeSameAs(old);
        current.SupportsPreedit.Should().BeFalse(); (current is ITextCompositionClient).Should().BeFalse();
        current.SurroundingText.Should().Be("DROPTAIL"); current.Selection.Should().Be(new TextSelection(0, 4));
        // old.SupportsPreedit is a constant descriptor, not a live permission bit.
        old.SetPreeditText("AGAIN", 2); Layout(fixture.View);
        AssertPaint(fixture.View, ordinaryPaint); Snapshot(fixture.Document).Should().Be(source);
        StyledCatalog(fixture.Document).Should().Be(catalog); StyledCatalogOwners(fixture.Document, owners);
        fixture.File.Editing.GetCommittedState().Should().Be(state);
        transitions.Should().BeEmpty(); faults.Should().BeEmpty();
        fixture.View.CanUndo.Should().BeFalse(); fixture.View.CanRedo.Should().BeFalse();
        StyledExport(fixture.Document, "DROP", "inherited-small");
    });
}
