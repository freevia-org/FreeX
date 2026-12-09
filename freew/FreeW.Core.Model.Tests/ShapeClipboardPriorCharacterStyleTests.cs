namespace FreeW.Core.Model.Tests;

public sealed class ShapeClipboardPriorCharacterStyleTests
{
    private const string Prior = "PreviousCharacter";

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void PriorOnlyStyleDependencyIsCopiedOrExplicitlyRefusedWithoutMutation(bool missingDefinition)
    {
        var payload = new TextDocument(); payload.Styles.Clear();
        var paragraph = new Paragraph("COPIED");
        var revision = new FormatRevision(RunFormatting.Default with { Italic = true }, "Reviewer", "2026-01-02T03:04:05Z")
        { PreviousStyleId = Prior };
        paragraph.Runs[0].FormatRevision = revision; payload.Blocks.Add(paragraph);
        var definition = new DocumentStyle { Id = Prior, Name = "Previous character", Type = StyleType.Character,
            Run = RunFormatting.Default with { Underline = true } };
        if (!missingDefinition) payload.Styles.Add(Prior, definition);
        var catalog = payload.Styles.ToArray(); var sourceRun = paragraph.Runs[0];

        var accepted = ShapeClipboardStylePlanner.TryCloneClosure(payload, [paragraph], out var copied, out var reason);

        accepted.Should().Be(!missingDefinition);
        if (missingDefinition)
        {
            copied.Should().BeEmpty(); reason.Should().Contain(Prior);
        }
        else
        {
            reason.Should().BeNull(); var pair = copied.Should().ContainSingle().Which;
            pair.Key.Should().Be(Prior); pair.Value.Should().NotBeSameAs(definition);
            pair.Value.Run.Should().Be(definition.Run);
        }
        payload.Styles.Should().HaveCount(catalog.Length);
        foreach (var pair in catalog) payload.Styles[pair.Key].Should().BeSameAs(pair.Value);
        paragraph.Runs.Should().ContainSingle().Which.Should().BeSameAs(sourceRun);
        sourceRun.StyleId.Should().BeNull(); sourceRun.FormatRevision.Should().BeSameAs(revision);
        sourceRun.Text.Should().Be("COPIED");
    }

    [Fact]
    public void PasteTransfersPriorOnlyStyleInTheSameHistoryTransactionAndRestoresCatalogOnUndo()
    {
        var (document, shape, original, target) = Destination();
        var payload = Payload(document); var before = document.Styles.ToArray();
        var replacement = (Paragraph)payload.Blocks.Single();
        var revision = replacement.Runs[0].FormatRevision;
        var command = new PasteSourceBoundShapeTextParagraphsCommand(target, [replacement], payload);
        var bus = new DocumentCommandBus(new Context(document)); var initial = bus.GetCommittedState();
        document.Styles.ContainsKey(Prior).Should().BeFalse(); command.IsApplied.Should().BeFalse();

        bus.Execute(command);

        command.IsApplied.Should().BeTrue(); var accepted = bus.GetCommittedState();
        var current = shape.TextParagraphs.Should().ContainSingle().Which;
        current.PlainText.Should().Be("COPIED"); current.Runs[0].StyleId.Should().BeNull();
        current.Runs[0].FormatRevision.Should().Be(revision);
        var definition = document.Styles[Prior]; definition.Should().NotBeSameAs(payload.Styles[Prior]);
        definition.Run.Underline.Should().BeTrue();
        bus.Undo().Should().BeTrue(); command.IsApplied.Should().BeFalse();
        shape.TextParagraphs.Should().ContainSingle().Which.Should().BeSameAs(original);
        document.Styles.Should().HaveCount(before.Length);
        foreach (var pair in before) document.Styles[pair.Key].Should().BeSameAs(pair.Value);
        bus.GetCommittedState().Identity.Should().Be(initial.Identity);
        bus.Redo().Should().BeTrue(); shape.TextParagraphs[0].Should().BeSameAs(current);
        document.Styles[Prior].Should().BeSameAs(definition);
        bus.GetCommittedState().Identity.Should().Be(accepted.Identity);
        replacement.Runs[0].FormatRevision.Should().BeSameAs(revision);
        document.Paragraphs.Single().PlainText.Should().Be("BODY");
    }

    [Fact]
    public void ReplacementCannotSmuggleAnUnresolvedPriorStyleOutsideThePayloadClosure()
    {
        var (document, shape, original, target) = Destination();
        var payload = new TextDocument(); DocumentModelCloner.CopyShellBase(document, payload);
        payload.Theme = document.Theme; payload.ThemeScriptFonts = document.ThemeScriptFonts;
        payload.Blocks.Add(new Paragraph("PAYLOAD"));
        var replacement = new Paragraph("FORGED"); replacement.Runs[0].FormatRevision =
            new(RunFormatting.Default, null, null) { PreviousStyleId = Prior };
        var before = document.Styles.ToArray();

        PasteSourceBoundShapeTextParagraphsCommand.TryCreate(target, [replacement], payload,
            out var command, out var reason).Should().BeFalse();

        command.Should().BeNull(); reason.Should().Contain("unresolved style reference");
        shape.TextParagraphs.Should().ContainSingle().Which.Should().BeSameAs(original);
        document.Styles.Should().HaveCount(before.Length);
        foreach (var pair in before) document.Styles[pair.Key].Should().BeSameAs(pair.Value);
        document.Paragraphs.Single().PlainText.Should().Be("BODY");
    }

    private static TextDocument Payload(TextDocument destination)
    {
        var payload = new TextDocument(); DocumentModelCloner.CopyShellBase(destination, payload);
        payload.Theme = destination.Theme; payload.ThemeScriptFonts = destination.ThemeScriptFonts;
        payload.Styles[Prior] = new DocumentStyle { Id = Prior, Name = "Previous character", Type = StyleType.Character,
            Run = RunFormatting.Default with { Underline = true } };
        var paragraph = new Paragraph("COPIED"); paragraph.Runs[0].FormatRevision =
            new(RunFormatting.Default with { Italic = true }, "Reviewer", "2026-01-02T03:04:05Z") { PreviousStyleId = Prior };
        payload.Blocks.Add(paragraph); return payload;
    }

    private static (TextDocument Document, Shape Shape, Paragraph Original, ShapeTextSourceTarget Target) Destination()
    {
        var document = TextDocument.CreateEmpty(); document.Blocks.Clear(); document.Blocks.Add(new Paragraph("BODY"));
        var original = new Paragraph("ORIGINAL"); var shape = new Shape(ShapeKind.TextBox, 120, 80);
        shape.TextParagraphs.Add(original); var anchor = new Paragraph(); anchor.Runs.Add(Run.FromShape(shape));
        document.Header = new HeaderFooter { Paragraphs = { anchor } };
        return (document, shape, original, ShapeTextSourceTarget.ForHeaderFooter(document, 0, true,
            StoryHeaderFooterSlot.Header, 0, anchor, 0));
    }
    private sealed class Context(TextDocument document) : IDocumentCommandContext { public TextDocument Document => document; }
}
