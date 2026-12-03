using FreeW.App.Presentation.DocumentView;
using FreeW.Core.Model;

namespace FreeW.App.Presentation.Tests.DocumentView;

public sealed class DocumentNoteTextProjectionTests
{
    [Theory]
    [InlineData(DocumentNoteRegionKind.Footnotes)]
    [InlineData(DocumentNoteRegionKind.Endnotes)]
    public void RowsExposeCanonicalNoteParagraphAndRunReferencesWithoutSyntheticLabelText(DocumentNoteRegionKind kind)
    {
        var document = Source();
        var content = document.Footnotes[1].Content;
        if (kind == DocumentNoteRegionKind.Endnotes)
        {
            document.Endnotes[1] = new Endnote(1);
            document.Endnotes[1].Content.AddRange(content);
            document.Footnotes.Remove(1);
        }
        var region = kind == DocumentNoteRegionKind.Footnotes
            ? DocumentNoteRegionPlanner.BuildFootnoteRegion(document, [1], 1, 200)
            : DocumentNoteRegionPlanner.BuildEndnoteRegion(document, [1], 1, 200, false);

        var row = Assert.Single(region.Rows);
        var projection = row.TextProjection!;
        Assert.NotNull(projection);
        Assert.Equal(kind, projection.Kind);
        Assert.Equal(1, projection.NoteId);
        if (kind == DocumentNoteRegionKind.Footnotes) Assert.Same(document.Footnotes[1], projection.SourceFootnote);
        else Assert.Same(document.Endnotes[1], projection.SourceEndnote);
        Assert.Equal("1", row.Label);
        Assert.Equal(DocumentNoteRegionPlanner.ResolveVisiblePlainText(document, content), row.Text);
        Assert.Equal(row.Text, row.TextRange!.Text);
        Assert.Same(projection, row.TextRange.Projection);
        Assert.Same(content[0], projection.Paragraphs[0].SourceParagraph);
        Assert.Same(content[0].Runs[0], projection.Spans[0].SourceRun);
        Assert.Equal(0, projection.Spans[0].RunIndex);
    }

    [Fact]
    public void EffectiveFormattingCapturesParagraphAndCharacterStylesWithoutChangingRawFormatting()
    {
        var document = Source();
        document.DefaultRun = document.DefaultRun with { FontFamily = "Default Face", FontSizePt = 11 };
        document.Styles["Note"] = new DocumentStyle { Id = "Note", Name = "Note",
            Run = new RunFormatting { FontSizePt = 16, Italic = true } };
        document.Styles["Emphasis"] = new DocumentStyle { Id = "Emphasis", Name = "Emphasis", Type = StyleType.Character,
            Run = new RunFormatting { Underline = true } };
        var paragraph = document.Footnotes[1].Content[0];
        paragraph.StyleId = "Note";
        var run = paragraph.Runs[0]; run.StyleId = "Emphasis";
        run.Formatting = new RunFormatting { Bold = true, ColorHex = "123456", CharacterSpacingPt = 2 };
        var raw = run.Formatting;

        var projection = DocumentNoteTextProjection.Create(document, 1, DocumentNoteRegionKind.Footnotes);
        var span = projection.Spans.First(value => ReferenceEquals(value.SourceRun, run));
        Assert.Equal("Default Face", span.EffectiveFormatting.FontFamily);
        Assert.Equal(16, span.EffectiveFormatting.FontSizePt);
        Assert.True(span.EffectiveFormatting.Bold && span.EffectiveFormatting.Italic && span.EffectiveFormatting.Underline);
        Assert.Equal(2, span.EffectiveFormatting.CharacterSpacingPt);
        Assert.Same(raw, run.Formatting);
        Assert.Null(run.Formatting.FontSizePt);
        Assert.False(run.Formatting.Italic);
        Assert.Equal("Emphasis", run.StyleId);
    }

    [Theory]
    [InlineData(false, "9")]
    [InlineData(true, "{ PAGE }")]
    public void ExistingCachedFieldAndHiddenVisibilityPoliciesRemainExact(bool codeVisible, string fieldText)
    {
        var document = TextDocument.CreateEmpty();
        document.Styles["HiddenParagraph"] = new DocumentStyle { Id = "HiddenParagraph", Name = "HiddenParagraph",
            Run = new RunFormatting { Hidden = true } };
        var paragraph = new Paragraph();
        var field = new Run("9") { FieldKind = RunFieldKind.PageNumber, FieldCodeVisible = codeVisible };
        var hidden = new Run("secret") { Formatting = new RunFormatting { Hidden = true } };
        paragraph.Runs.Add(field); paragraph.Runs.Add(hidden);
        var hiddenParagraph = new Paragraph("hidden paragraph") { StyleId = "HiddenParagraph" };
        document.Footnotes[1] = new Footnote(1);
        document.Footnotes[1].Content.AddRange([paragraph, hiddenParagraph]);

        var projection = DocumentNoteTextProjection.Create(document, 1, DocumentNoteRegionKind.Footnotes);
        Assert.Equal(fieldText + Environment.NewLine, projection.Text);
        Assert.Equal(DocumentNoteRegionPlanner.ResolveVisiblePlainText(document, document.Footnotes[1].Content), projection.Text);
        Assert.Same(hidden, projection.Spans.First(span => span.Kind == DocumentNoteTextSpanKind.Hidden).SourceRun);
        Assert.Equal("secret".Length, projection.Spans.First(span => ReferenceEquals(span.SourceRun, hidden)).SourceLengthUtf16);
        Assert.All(projection.Spans.Where(span => span.Kind == DocumentNoteTextSpanKind.Hidden), span => Assert.Empty(span.DisplayText));
        var fieldSpan = projection.Spans[0];
        Assert.Equal(DocumentNoteTextSpanKind.FieldDisplay, fieldSpan.Kind);
        Assert.True(fieldSpan.IsAtomic);
        Assert.Equal(1, fieldSpan.SourceLengthUtf16);
        Assert.Equal("9", field.Text);
    }

    [Fact]
    public void SlicingAFieldDisplayRetainsTheFullAtomicSourceRangeWithoutInventingAnInteriorOffset()
    {
        var document = TextDocument.CreateEmpty();
        var paragraph = new Paragraph();
        var field = new Run("7") { FieldKind = RunFieldKind.PageNumber, FieldCodeVisible = true };
        paragraph.Runs.Add(field); document.Footnotes[1] = new Footnote(1); document.Footnotes[1].Content.Add(paragraph);
        var projection = DocumentNoteTextProjection.Create(document, 1, DocumentNoteRegionKind.Footnotes);

        var range = projection.Slice(2, 4);
        var span = Assert.Single(range.Spans);
        Assert.Equal("PAGE", range.Text);
        Assert.Equal("PAGE", span.DisplayText);
        Assert.Same(field, span.SourceRun);
        Assert.Equal(0, span.SourceStartUtf16);
        Assert.Equal(1, span.SourceLengthUtf16);
        Assert.False(span.HasOneToOneSourceMapping);
        Assert.True(span.IsAtomic);
        Assert.Equal("7", field.Text);
    }

    [Fact]
    public void RepeatedTextAndUtf16RangesMapToTheActualLaterRun()
    {
        var document = TextDocument.CreateEmpty();
        var paragraph = new Paragraph();
        var first = new Run("same "); var second = new Run("😀same");
        paragraph.Runs.AddRange([first, second]);
        document.Footnotes[1] = new Footnote(1); document.Footnotes[1].Content.Add(paragraph);
        var projection = DocumentNoteTextProjection.Create(document, 1, DocumentNoteRegionKind.Footnotes);

        var range = projection.Slice(7, 4);
        var span = Assert.Single(range.Spans);
        Assert.Equal("same", range.Text);
        Assert.Same(second, span.SourceRun);
        Assert.Same(paragraph, span.SourceParagraph);
        Assert.Equal(1, span.RunIndex);
        Assert.Equal(2, span.SourceStartUtf16);
        Assert.Equal(4, span.SourceLengthUtf16);
        Assert.Equal(7, span.DisplayStartUtf16);
        Assert.True(span.HasOneToOneSourceMapping);
    }

    [Fact]
    public void ParagraphSeparatorsEmptyParagraphsTabsAndSoftBreaksRemainDistinct()
    {
        var document = Source();
        var projection = DocumentNoteTextProjection.Create(document, 1, DocumentNoteRegionKind.Footnotes);

        Assert.Equal("  echo \techo { PAGE }\r\n echo  " + Environment.NewLine + Environment.NewLine + "echo\tlast", projection.Text);
        Assert.Equal(3, projection.Paragraphs.Count);
        Assert.Equal(0, projection.Paragraphs[1].DisplayLengthUtf16);
        Assert.Equal(20, projection.Paragraphs[1].EffectiveMarkFormatting.FontSizePt);
        Assert.Equal(2, projection.Spans.Count(span => span.Kind == DocumentNoteTextSpanKind.ParagraphBreak));
        Assert.All(projection.Spans.Where(span => span.Kind == DocumentNoteTextSpanKind.ParagraphBreak), span =>
        { Assert.Null(span.SourceRun); Assert.Equal(Environment.NewLine, span.DisplayText); });
        Assert.Contains(projection.Spans, span => span.Kind == DocumentNoteTextSpanKind.SoftBreak && span.DisplayText == "\r\n");
        Assert.Contains(projection.Spans, span => span.Kind == DocumentNoteTextSpanKind.Tab && span.DisplayText == "\t");
        Assert.All(projection.Spans.Where(span => span.Kind != DocumentNoteTextSpanKind.ParagraphBreak), span => Assert.NotNull(span.SourceRun));
    }

    [Theory]
    [InlineData("estimated")]
    [InlineData("measured")]
    [InlineData("sequential")]
    public void EveryContinuationPathConservesDisplayCharactersAndCanonicalSourceRanges(string path)
    {
        var document = Source();
        var source = document.Footnotes[1];
        var expected = DocumentNoteRegionPlanner.ResolveVisiblePlainText(document, source.Content);
        var raw = source.Content.SelectMany(paragraph => paragraph.Runs).Select(run => (Run: run, run.Text, run.Formatting)).ToArray();
        IReadOnlyList<DocumentFootnoteContinuationPagePlan> pages;
        var requests = new List<DocumentFootnoteMeasureRequest>();
        if (path == "sequential")
            pages = DocumentNoteRegionPlanner.BuildSequentialFootnoteBands(document,
                Enumerable.Range(0, 100).Select(index => ((IReadOnlyList<int>)(index == 0 ? new[] { 1 } : Array.Empty<int>()), 23d, index + 1)).ToArray(), 80);
        else
        {
            var plan = path == "estimated"
                ? DocumentNoteRegionPlanner.BuildFootnoteContinuation(document, [1], 1, 80, 23, 23)
                : DocumentNoteRegionPlanner.BuildFootnoteContinuation(document, [1], 80, index => new(index, 12), request =>
                {
                    requests.Add(request);
                    var height = request.Fragments.Sum(fragment => fragment.Text.Length);
                    return new(height, 0, height);
                });
            Assert.Null(plan.Failure);
            pages = plan.Pages;
        }
        var fragments = pages.SelectMany(page => page.Fragments).ToArray();
        Assert.True(fragments.Length > 1);
        Assert.Equal(expected, string.Concat(fragments.Select(fragment => fragment.Text)));
        var offset = 0;
        foreach (var fragment in fragments)
        {
            var range = fragment.TextRange!; Assert.NotNull(range);
            Assert.Same(fragment.TextProjection, range.Projection);
            Assert.Same(source, range.Projection.SourceFootnote);
            Assert.Equal(offset, range.DisplayStartUtf16);
            Assert.Equal(fragment.Text, range.Text);
            Assert.Equal(fragment.Text, string.Concat(range.Spans.Select(span => span.DisplayText)));
            foreach (var span in range.Spans.Where(span => span.HasOneToOneSourceMapping))
                Assert.Equal(span.DisplayText, span.SourceRun!.Text.Substring(span.SourceStartUtf16, span.SourceLengthUtf16));
            offset += range.DisplayLengthUtf16;
        }
        Assert.Equal(expected.Length, offset);
        Assert.Single(fragments.Where(fragment => fragment.Label is not null));
        foreach (var request in requests)
            Assert.All(request.Fragments, fragment => Assert.Equal(fragment.Text, fragment.TextRange!.Text));
        foreach (var page in pages.Where(page => page.HasContent))
        {
            var region = DocumentNoteRegionPlanner.BuildFootnoteContinuationRegion(page, 80);
            for (var index = 0; index < region.Rows.Count; index++)
                Assert.Same(page.Fragments[index].TextRange, region.Rows[index].TextRange);
        }
        foreach (var value in raw) { Assert.Equal(value.Text, value.Run.Text); Assert.Same(value.Formatting, value.Run.Formatting); }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void EmptyNoteParagraphsPreserveTheirCanonicalOwnerAndAuthoredMark(bool emptyRun)
    {
        var document = TextDocument.CreateEmpty();
        var paragraph = new Paragraph { MarkFormatting = new RunFormatting { FontSizePt = 20, Italic = true } };
        if (emptyRun) paragraph.Runs.Add(new Run(string.Empty));
        document.Footnotes[1] = new Footnote(1); document.Footnotes[1].Content.Add(paragraph);
        var plan = DocumentNoteRegionPlanner.BuildFootnoteContinuation(document, [1], 80, index => new(index, 30), _ => new(20, 0, 20));
        var fragment = Assert.Single(Assert.Single(plan.Pages).Fragments);
        Assert.Empty(fragment.Text);
        var projected = Assert.Single(fragment.TextRange!.Paragraphs);
        Assert.Same(paragraph, projected.SourceParagraph);
        Assert.Equal(20, projected.EffectiveMarkFormatting.FontSizePt);
        Assert.True(projected.EffectiveMarkFormatting.Italic);
        Assert.Equal(emptyRun ? 1 : 0, paragraph.Runs.Count);
        if (emptyRun) Assert.Same(paragraph.Runs[0], Assert.Single(fragment.TextRange.Spans).SourceRun);
    }

    [Fact]
    public void CharacterStyleHiddenDoesNotSilentlyChangeTheEstablishedNoteVisibilityPolicy()
    {
        var document = TextDocument.CreateEmpty();
        document.Styles["CharacterHidden"] = new DocumentStyle { Id = "CharacterHidden", Name = "CharacterHidden", Type = StyleType.Character,
            Run = new RunFormatting { Hidden = true } };
        var paragraph = new Paragraph(); var run = new Run("legacy visible") { StyleId = "CharacterHidden" };
        paragraph.Runs.Add(run); document.Footnotes[1] = new Footnote(1); document.Footnotes[1].Content.Add(paragraph);
        var projection = DocumentNoteTextProjection.Create(document, 1, DocumentNoteRegionKind.Footnotes);
        Assert.Equal(DocumentNoteRegionPlanner.ResolveVisiblePlainText(document, [paragraph]), projection.Text);
        Assert.Equal("legacy visible", projection.Text);
        Assert.All(projection.Spans, span => { Assert.True(span.EffectiveFormatting.Hidden); Assert.NotEqual(DocumentNoteTextSpanKind.Hidden, span.Kind); });
    }

    [Fact]
    public void DocumentDefaultHiddenRetainsOnlyTheEstablishedStructuralParagraphSeparators()
    {
        var document = TextDocument.CreateEmpty();
        document.DefaultRun = document.DefaultRun with { Hidden = true };
        var note = new Footnote(1); document.Footnotes[1] = note;
        note.Content.AddRange([new Paragraph("first"), new Paragraph("second")]);
        var projection = DocumentNoteTextProjection.Create(document, 1, DocumentNoteRegionKind.Footnotes);
        Assert.Equal(Environment.NewLine, projection.Text);
        Assert.Equal(DocumentNoteRegionPlanner.ResolveVisiblePlainText(document, note.Content), projection.Text);
        Assert.Equal(2, projection.Spans.Count(span => span.Kind == DocumentNoteTextSpanKind.Hidden));
        Assert.Equal("first", note.Content[0].PlainText);
        Assert.Equal("second", note.Content[1].PlainText);
    }

    [Fact]
    public void CapturedDisplayAndFormattingStaySnapshotsWhileReferencesRemainCanonical()
    {
        var document = TextDocument.CreateEmpty();
        var paragraph = new Paragraph("before");
        var run = paragraph.Runs[0]; run.Formatting = new RunFormatting { FontSizePt = 16 };
        document.Footnotes[1] = new Footnote(1); document.Footnotes[1].Content.Add(paragraph);
        var projection = DocumentNoteTextProjection.Create(document, 1, DocumentNoteRegionKind.Footnotes);
        run.Text = "after"; run.Formatting = new RunFormatting { FontSizePt = 22 };

        var range = projection.Slice(0, 6);
        Assert.Equal("before", range.Text);
        Assert.Equal(16, Assert.Single(range.Spans).EffectiveFormatting.FontSizePt);
        Assert.Same(run, range.Spans[0].SourceRun);
        Assert.Equal("after", range.Spans[0].SourceRun!.Text);
        Assert.Equal(22, run.Formatting.FontSizePt);
        Assert.Equal("after", DocumentNoteTextProjection.Create(document, 1, DocumentNoteRegionKind.Footnotes).Text);
    }

    private static TextDocument Source()
    {
        var document = TextDocument.CreateEmpty(); var note = new Footnote(1); document.Footnotes[1] = note;
        var first = new Paragraph();
        first.Runs.Add(new Run("  echo \t") { Formatting = new RunFormatting { Bold = true } });
        first.Runs.Add(new Run("echo ") { Formatting = new RunFormatting { Italic = true } });
        first.Runs.Add(new Run("hidden") { Formatting = new RunFormatting { Hidden = true } });
        first.Runs.Add(new Run("1") { FieldKind = RunFieldKind.PageNumber, FieldCodeVisible = true });
        first.Runs.Add(new Run("\r\n echo  "));
        note.Content.Add(first);
        note.Content.Add(new Paragraph { MarkFormatting = new RunFormatting { FontSizePt = 20 } });
        note.Content.Add(new Paragraph("echo\tlast"));
        return document;
    }
}
