using System.Text.Json;
using FreeW.App.Presentation.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Presentation.Tests.Editing;

public sealed class ListKindConversionMarkerTests
{
    [Theory]
    [InlineData(false, ListKind.Number)]
    [InlineData(true, ListKind.Number)]
    [InlineData(false, ListKind.Bullet)]
    [InlineData(true, ListKind.Bullet)]
    public void CrossKindConversionUsesTheRequestedMarkerAndPreservesRawStoryDataAndOwnerHistory(bool note, ListKind requested)
    {
        var originalKind = requested == ListKind.Number ? ListKind.Bullet : ListKind.Number;
        var document = CreateDocument(note, originalKind); var owner = new DocumentEditingSession(); owner.LoadDocument(document);
        var editor = owner;
        if (note)
        {
            var projection = TextDocument.CreateEmpty(); projection.DefaultRun = document.DefaultRun; projection.DefaultParagraph = document.DefaultParagraph;
            projection.Styles.Clear(); foreach (var (id, style) in document.Styles) projection.Styles[id] = new DocumentStyle(style);
            editor = new DocumentEditingSession(); editor.BindNoteDocument(projection, owner, 47, footnote: true);
            editor.Document.Should().NotBeSameAs(document);
            editor.Document.Blocks[0].Should().BeSameAs(document.Footnotes[47].Content[0]);
        }
        Paragraph[] Accepted() => note ? document.Footnotes[47].Content.ToArray() : document.Blocks.Cast<Paragraph>().ToArray();
        var source = Accepted(); var before = Snapshot(source); var raw = Raw(source); var unrelated = Unrelated(document, note);
        var importedMarkers = Markers(source);
        importedMarkers.Select(marker => marker.MarkerText).Should().Equal(originalKind == ListKind.Bullet ? new[] { "–", "–" } : new[] { "c)", "d)" });
        owner.Commands.CanUndo.Should().BeFalse(); editor.Commands.CanRedo.Should().BeFalse();

        editor.Paragraphs.ToggleListKind([0, 1], requested).Should().BeTrue();
        Accepted().Select(paragraph => paragraph.Formatting.ListKind).Should().Equal(requested, requested);
        Raw(Accepted()).Should().Be(raw, "list conversion must preserve raw run text, fields, character styles and the note-side reference mark");
        Unrelated(document, note).Should().Be(unrelated);
        Snapshot(editor.Document.Blocks.Cast<Paragraph>()).Should().Be(Snapshot(Accepted()));
        owner.Commands.CanUndo.Should().BeTrue(); editor.Commands.CanUndo.Should().BeTrue(); owner.Commands.CanRedo.Should().BeFalse();
        var after = Snapshot(Accepted()); var convertedMarkers = Markers(Accepted());

        // Run all ownership/history controls before the visible-marker target assertion. A stale
        // marker pattern must not conceal whether conversion mutated runs or lost the note history.
        owner.Commands.Undo().Should().BeTrue(); Snapshot(Accepted()).Should().Be(before);
        Snapshot(editor.Document.Blocks.Cast<Paragraph>()).Should().Be(before);
        Markers(Accepted()).Select(marker => marker.MarkerText).Should().Equal(importedMarkers.Select(marker => marker.MarkerText));
        owner.Commands.CanUndo.Should().BeFalse(); editor.Commands.CanRedo.Should().BeTrue();
        owner.Commands.Redo().Should().BeTrue(); Snapshot(Accepted()).Should().Be(after);
        Raw(Accepted()).Should().Be(raw); Unrelated(document, note).Should().Be(unrelated);
        Snapshot(editor.Document.Blocks.Cast<Paragraph>()).Should().Be(after);
        owner.Commands.CanUndo.Should().BeTrue(); editor.Commands.CanRedo.Should().BeFalse();
        if (note)
        {
            var marker = Accepted()[0].Runs[0]; marker.Text.Should().BeEmpty();
            marker.NoteReferenceMark.Should().Be(NoteReferenceMarkKind.Footnote);
            marker.StyleId.Should().Be("NoteMarkerCharacter"); marker.Formatting.Should().Be(MarkerFormat);
        }

        convertedMarkers.Select(marker => marker.Kind).Should().Equal(requested, requested);
        convertedMarkers.Select(marker => marker.NumberValue).Should().Equal(requested == ListKind.Number ? new int?[] { 1, 2 } : new int?[] { null, null });
        convertedMarkers.Select(marker => marker.MarkerText).Should().Equal(requested == ListKind.Number ? new[] { "1.", "2." } : new[] { "•", "•" },
            "cross-kind conversion must not render the previous kind's imported glyph or placeholder pattern");
    }

    [Theory]
    [InlineData(ListKind.Number)]
    [InlineData(ListKind.Bullet)]
    public void MixedSelectionKeepsCompatibleAuthoredMarkersWhileConvertingTheOtherKind(ListKind requested)
    {
        var document = CreateDocument(false, requested);
        var paragraphs = document.Blocks.Cast<Paragraph>().ToArray(); var first = paragraphs[0]; var second = paragraphs[1];
        var other = requested == ListKind.Number ? ListKind.Bullet : ListKind.Number;
        second.Formatting = second.Formatting with
        {
            ListKind = other, ListMarkerText = other == ListKind.Bullet ? "–" : "%1)",
            ListNumberFormat = other == ListKind.Bullet ? ListNumberFormat.Decimal : ListNumberFormat.LowerLetter,
            ListStartOverride = null,
        };
        var firstFormatting = first.Formatting; var before = Snapshot(paragraphs); var raw = Raw(paragraphs);
        var owner = new DocumentEditingSession(); owner.LoadDocument(document);
        owner.Paragraphs.ToggleListKind([0, 1], requested).Should().BeTrue();
        first.Formatting.Should().Be(firstFormatting, "the already-compatible imported marker remains authored as it was");
        Raw(paragraphs).Should().Be(raw); var after = Snapshot(paragraphs); var markers = Markers(paragraphs);
        owner.Commands.Undo().Should().BeTrue(); Snapshot(paragraphs).Should().Be(before); owner.Commands.CanUndo.Should().BeFalse();
        owner.Commands.Redo().Should().BeTrue(); Snapshot(paragraphs).Should().Be(after); Raw(paragraphs).Should().Be(raw);
        markers.Select(marker => marker.MarkerText).Should().Equal(requested == ListKind.Number ? new[] { "c)", "4." } : new[] { "–", "•" });
    }

    [Theory]
    [InlineData(false, ListKind.Number)]
    [InlineData(true, ListKind.Number)]
    [InlineData(false, ListKind.Bullet)]
    [InlineData(true, ListKind.Bullet)]
    public void MultiLevelToFlatConversionDoesNotReviveDormantForeignMarkers(bool note, ListKind requested)
    {
        var originalKind = requested == ListKind.Number ? ListKind.Bullet : ListKind.Number;
        var document = CreateDocument(note, originalKind);
        document.MultiLevelList.SetNumberFormat(0, ListNumberFormat.UpperRoman);
        document.MultiLevelList.SetLevelText(0, "(%1)");
        document.MultiLevelList.SetNumberFormat(1, ListNumberFormat.LowerLetter);
        document.MultiLevelList.SetLevelText(1, "%1/%2:");
        var owner = new DocumentEditingSession(); owner.LoadDocument(document);
        var editor = owner;
        if (note)
        {
            var projection = TextDocument.CreateEmpty(); projection.DefaultRun = document.DefaultRun; projection.DefaultParagraph = document.DefaultParagraph;
            projection.Styles.Clear(); foreach (var (id, style) in document.Styles) projection.Styles[id] = new DocumentStyle(style);
            projection.MultiLevelList.SetNumberFormats(document.MultiLevelList.NumberFormats);
            projection.MultiLevelList.SetLevelTexts(document.MultiLevelList.LevelTexts);
            editor = new DocumentEditingSession(); editor.BindNoteDocument(projection, owner, 47, footnote: true);
            editor.Document.Blocks[0].Should().BeSameAs(document.Footnotes[47].Content[0]);
        }
        Paragraph[] Accepted() => note ? document.Footnotes[47].Content.ToArray() : document.Blocks.Cast<Paragraph>().ToArray();
        string Resources() => JsonSerializer.Serialize(new { owner = document.MultiLevelList, projection = editor.Document.MultiLevelList });
        var before = Snapshot(Accepted()); var raw = Raw(Accepted()); var unrelated = Unrelated(document, note); var resources = Resources();
        var dormantMarkers = Accepted().Select(paragraph => paragraph.Formatting.ListMarkerText).ToArray();
        var dormantFormats = Accepted().Select(paragraph => paragraph.Formatting.ListNumberFormat).ToArray();

        // Same-kind toggling off and re-enabling a plain paragraph retain its authored dormant data.
        editor.Paragraphs.ToggleListKind([0, 1], originalKind).Should().BeTrue();
        Accepted().Select(paragraph => paragraph.Formatting.ListKind).Should().Equal(ListKind.None, ListKind.None);
        Accepted().Select(paragraph => paragraph.Formatting.ListMarkerText).Should().Equal(dormantMarkers);
        Accepted().Select(paragraph => paragraph.Formatting.ListNumberFormat).Should().Equal(dormantFormats);
        var off = Snapshot(Accepted());
        editor.Paragraphs.ToggleListKind([0, 1], originalKind).Should().BeTrue();
        Accepted().Select(paragraph => paragraph.Formatting.ListMarkerText).Should().Equal(dormantMarkers);
        Accepted().Select(paragraph => paragraph.Formatting.ListNumberFormat).Should().Equal(dormantFormats);
        owner.Commands.Undo().Should().BeTrue(); Snapshot(Accepted()).Should().Be(off);
        owner.Commands.Undo().Should().BeTrue(); Snapshot(Accepted()).Should().Be(before);
        owner.Commands.CanUndo.Should().BeFalse(); Raw(Accepted()).Should().Be(raw); Resources().Should().Be(resources);

        editor.Paragraphs.ToggleListKind([0, 1], ListKind.MultiLevel).Should().BeTrue();
        Accepted().Select(paragraph => paragraph.Formatting.ListKind).Should().Equal(ListKind.MultiLevel, ListKind.MultiLevel);
        Accepted().Select(paragraph => paragraph.Formatting.ListMarkerText).Should().Equal(dormantMarkers);
        Accepted().Select(paragraph => paragraph.Formatting.ListNumberFormat).Should().Equal(dormantFormats);
        Markers(Accepted(), document.MultiLevelList).Select(marker => marker.MarkerText).Should().Equal("(I)", "(II)");
        var multilevel = Snapshot(Accepted());
        editor.Paragraphs.ToggleListKind([0, 1], requested).Should().BeTrue();
        Accepted().Select(paragraph => paragraph.Formatting.ListKind).Should().Equal(requested, requested);
        var after = Snapshot(Accepted()); var convertedMarkers = Markers(Accepted(), document.MultiLevelList);
        Raw(Accepted()).Should().Be(raw); Resources().Should().Be(resources); Unrelated(document, note).Should().Be(unrelated);
        Snapshot(editor.Document.Blocks.Cast<Paragraph>()).Should().Be(after);

        // Both actual gestures belong to the owner's sole history, including a bound note projection.
        owner.Commands.Undo().Should().BeTrue(); Snapshot(Accepted()).Should().Be(multilevel);
        Snapshot(editor.Document.Blocks.Cast<Paragraph>()).Should().Be(multilevel);
        Markers(Accepted(), document.MultiLevelList).Select(marker => marker.MarkerText).Should().Equal("(I)", "(II)");
        Resources().Should().Be(resources); Raw(Accepted()).Should().Be(raw);
        owner.Commands.Undo().Should().BeTrue(); Snapshot(Accepted()).Should().Be(before);
        owner.Commands.CanUndo.Should().BeFalse(); editor.Commands.CanRedo.Should().BeTrue();
        owner.Commands.Redo().Should().BeTrue(); Snapshot(Accepted()).Should().Be(multilevel);
        owner.Commands.Redo().Should().BeTrue(); Snapshot(Accepted()).Should().Be(after);
        Snapshot(editor.Document.Blocks.Cast<Paragraph>()).Should().Be(after);
        Raw(Accepted()).Should().Be(raw); Resources().Should().Be(resources); Unrelated(document, note).Should().Be(unrelated);
        owner.Commands.CanUndo.Should().BeTrue(); editor.Commands.CanRedo.Should().BeFalse();
        if (note)
        {
            var marker = Accepted()[0].Runs[0]; marker.Text.Should().BeEmpty();
            marker.NoteReferenceMark.Should().Be(NoteReferenceMarkKind.Footnote);
            marker.StyleId.Should().Be("NoteMarkerCharacter"); marker.Formatting.Should().Be(MarkerFormat);
        }

        convertedMarkers.Select(marker => marker.Kind).Should().Equal(requested, requested);
        convertedMarkers.Select(marker => marker.MarkerText).Should().Equal(requested == ListKind.Number ? new[] { "1.", "2." } : new[] { "•", "•" },
            "flat conversion must not reactivate the previous kind's marker after multilevel ignored it");
        Accepted().Select(paragraph => paragraph.Formatting.ListMarkerText).Should().Equal(new string?[] { null, null });
        Accepted().Select(paragraph => paragraph.Formatting.ListNumberFormat).Should().Equal(ListNumberFormat.Decimal, ListNumberFormat.Decimal);
    }

    private static RunFormatting TextFormat => RunFormatting.Default with { FontSizePt = 20, ColorHex = "#235F91" };
    private static RunFormatting MarkerFormat => RunFormatting.Default with { FontSizePt = 7, VerticalAlign = VerticalAlign.Superscript };
    private static TextDocument CreateDocument(bool note, ListKind originalKind)
    {
        var document = TextDocument.CreateEmpty(); document.Blocks.Clear();
        document.Styles.Add("SourceParagraph", new DocumentStyle { Id = "SourceParagraph", Name = "Source paragraph", Paragraph = ParagraphFormatting.Default });
        document.Styles.Add("NoteMarkerCharacter", new DocumentStyle { Id = "NoteMarkerCharacter", Name = "Note marker", Type = StyleType.Character, Run = MarkerFormat });
        document.Styles.Add("LiteralCharacter", new DocumentStyle { Id = "LiteralCharacter", Name = "Literal character", Type = StyleType.Character, Run = TextFormat });
        var paragraphs = new[] { Paragraph("first", note, originalKind, first: true), Paragraph("second", false, originalKind, first: false) };
        if (note)
        {
            var body = new Paragraph("BODY_SENTINEL "); body.Runs.Add(Run.FootnoteReference(47)); document.Blocks.Add(body);
            document.Footnotes.Add(47, new Footnote(47) { Content = { paragraphs[0], paragraphs[1] } });
            document.FootnoteNumbering.StartAt = 23; document.FootnoteNumbering.NumberFormat = NoteNumberFormat.Decimal;
        }
        else document.Blocks.AddRange(paragraphs);
        document.Footnotes.Add(900, new Footnote(900, "OTHER_NOTE_SENTINEL"));
        return document;
    }
    private static Paragraph Paragraph(string text, bool marker, ListKind originalKind, bool first)
    {
        var paragraph = new Paragraph { StyleId = "SourceParagraph", MarkFormatting = TextFormat,
            Formatting = ParagraphFormatting.Default with
            {
                ListKind = originalKind, ListLevel = 0,
                ListMarkerText = originalKind == ListKind.Bullet ? "–" : "%1)",
                ListNumberFormat = originalKind == ListKind.Bullet ? ListNumberFormat.Decimal : ListNumberFormat.LowerLetter,
                ListStartOverride = originalKind == ListKind.Number && first ? 3 : null,
                SpaceAfterPt = 14, SpaceAfterIsSet = true,
            } };
        if (marker) paragraph.Runs.Add(new Run(string.Empty, MarkerFormat) { NoteReferenceMark = NoteReferenceMarkKind.Footnote, StyleId = "NoteMarkerCharacter" });
        paragraph.Runs.Add(new Run(text, TextFormat) { StyleId = "LiteralCharacter", HyperlinkUrl = "https://example.invalid/literal" });
        paragraph.Runs.Add(new Run("cached-source") { FieldKind = RunFieldKind.PageNumber });
        return paragraph;
    }
    private static DocumentListMarkerPlan[] Markers(IEnumerable<Paragraph> paragraphs, MultiLevelListFormat? multilevel = null)
    {
        var sequence = new DocumentListMarkerSequencePlanner(multilevel?.NumberFormats, multilevel?.LevelTexts); return paragraphs.Select(sequence.Advance).ToArray();
    }
    private static string Snapshot(IEnumerable<Paragraph> paragraphs) => JsonSerializer.Serialize(paragraphs.ToArray());
    private static string Raw(IEnumerable<Paragraph> paragraphs) => JsonSerializer.Serialize(paragraphs.Select(paragraph => new
    { paragraph.StyleId, paragraph.MarkFormatting, runs = paragraph.Runs.ToArray(), bookmarks = paragraph.BookmarkBoundaries.ToArray() }).ToArray());
    private static string Unrelated(TextDocument document, bool note) => JsonSerializer.Serialize(new
    {
        body = note ? document.Blocks.Cast<Paragraph>().ToArray() : Array.Empty<Paragraph>(),
        unrelatedNote = document.Footnotes[900], document.DefaultRun, document.DefaultParagraph,
        document.FootnoteNumbering, document.MultiLevelList, styles = document.Styles.OrderBy(pair => pair.Key).ToArray(),
    });
}
