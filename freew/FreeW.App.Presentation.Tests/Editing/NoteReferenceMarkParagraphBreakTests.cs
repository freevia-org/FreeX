using System.Text.Json;
using FreeW.App.Presentation.Editing;
using FreeW.Core.Model;
using Xunit.Abstractions;

namespace FreeW.App.Presentation.Tests.Editing;

public sealed class NoteReferenceMarkParagraphBreakTests(ITestOutputHelper output)
{
    [Theory]
    [InlineData(NoteReferenceMarkKind.Footnote)]
    [InlineData(NoteReferenceMarkKind.Endnote)]
    public void OrdinaryBodySplitRefusesTypedAtomicMarkerWithoutRewritingSourceOrHistory(NoteReferenceMarkKind kind)
    {
        var ordinary = new TextDocument(); ordinary.Blocks.Add(new Paragraph("ab"));
        var ordinarySession = new DocumentEditingSession(); ordinarySession.LoadDocument(ordinary);
        Assert.True(ordinarySession.TryInsertBodyParagraphBreak(Range(1), out var ordinaryResult));
        Assert.Equal(new DocumentTextPosition(1, 0), ordinaryResult.Caret);
        Assert.Equal(new[] { "a", "b" }, ordinary.Blocks.Cast<Paragraph>().Select(paragraph => paragraph.PlainText));
        Assert.True(ordinarySession.Commands.CanUndo);
        var fixture = MarkerOnly(kind);

        var applied = fixture.Session.TryInsertBodyParagraphBreak(Range(0), out var result);
        Observe(fixture, new { applied, result });

        // This API owns ordinary body text only. The actual note draft uses the separate
        // source-preserving story split, rather than broadening every generic atomic edit.
        Assert.False(applied);
        AssertUnchanged(fixture);
    }

    [Theory]
    [InlineData(NoteReferenceMarkKind.Footnote)]
    [InlineData(NoteReferenceMarkKind.Endnote)]
    public void OrdinaryBodyReplacementRefusesTypedAtomicMarkerWithoutRewritingSourceOrHistory(NoteReferenceMarkKind kind)
    {
        var ordinary = new TextDocument(); ordinary.Blocks.Add(new Paragraph("ab"));
        var ordinarySession = new DocumentEditingSession(); ordinarySession.LoadDocument(ordinary);
        Assert.True(ordinarySession.TryReplaceBodyText(Range(1), "X", RunFormatting.Default, out _));
        Assert.Equal("aXb", Assert.IsType<Paragraph>(Assert.Single(ordinary.Blocks)).PlainText);
        Assert.True(ordinarySession.Commands.CanUndo);
        var fixture = MarkerOnly(kind);

        var applied = fixture.Session.TryReplaceBodyText(Range(0), "X", fixture.Mark, out var result);
        Observe(fixture, new { applied, result });

        Assert.False(applied);
        AssertUnchanged(fixture);
    }

    private static DocumentTextRange Range(int offset) => new(new(0, offset), new(0, offset));

    private sealed record Fixture(TextDocument Document, DocumentEditingSession Session, Paragraph Source,
        Run Marker, RunFormatting Mark, RunFormatting MarkerFormat, NoteReferenceMarkKind Kind);

    private static Fixture MarkerOnly(NoteReferenceMarkKind kind)
    {
        var mark = RunFormatting.Default with
        { FontFamily = "Carlito", FontSizePt = 20, ColorHex = "#235F91" };
        var markerFormat = RunFormatting.Default with
        { FontFamily = "Carlito", FontSizePt = 7, ColorHex = "#602B80", VerticalAlign = VerticalAlign.Superscript };
        var marker = new Run(string.Empty, markerFormat)
        { NoteReferenceMark = kind, StyleId = "MarkerCharacter" };
        var source = new Paragraph { MarkFormatting = mark }; source.Runs.Add(marker);
        var document = new TextDocument(); document.Blocks.Add(source);
        var session = new DocumentEditingSession(); session.LoadDocument(document);
        Assert.False(session.Commands.CanUndo);
        return new(document, session, source, marker, mark, markerFormat, kind);
    }

    private static void AssertUnchanged(Fixture fixture)
    {
        Assert.Same(fixture.Source, Assert.Single(fixture.Document.Blocks));
        Assert.Same(fixture.Marker, Assert.Single(fixture.Source.Runs));
        Assert.Empty(fixture.Source.PlainText); Assert.Same(fixture.Mark, fixture.Source.MarkFormatting);
        Assert.Empty(fixture.Marker.Text); Assert.Same(fixture.MarkerFormat, fixture.Marker.Formatting);
        Assert.Equal("MarkerCharacter", fixture.Marker.StyleId); Assert.Equal(fixture.Kind, fixture.Marker.NoteReferenceMark);
        Assert.False(fixture.Session.Commands.CanUndo); Assert.False(fixture.Session.Commands.CanRedo);
    }

    private void Observe(Fixture fixture, object result) => output.WriteLine(JsonSerializer.Serialize(new
    {
        result, fixture.Session.Commands.CanUndo, fixture.Session.Commands.CanRedo,
        paragraphs = fixture.Document.Blocks.OfType<Paragraph>().Select(paragraph => new
        {
            paragraph.PlainText, paragraph.MarkFormatting,
            runs = paragraph.Runs.Select(run => new { run.Text, run.Formatting, run.StyleId, run.NoteReferenceMark }),
        }),
    }));
}
