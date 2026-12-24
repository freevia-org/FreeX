using FreeP.Core.IO;

namespace FreeP.App.Compositor.Tests;

public sealed class SpeakerNotesRichTextTests
{
    private static EditingSession CreateSession()
    {
        var presentation = new Presentation();
        var slide = new Slide();
        var notes = new TextBody();
        var paragraph = new Paragraph();
        paragraph.Runs.Add(new Run { Text = "Before " });
        paragraph.Runs.Add(new Run { Text = "link", Hyperlink = new Hyperlink { Url = "https://example.com/", Tooltip = "Read" } });
        paragraph.Runs.Add(new Run { Text = " " });
        paragraph.Runs.Add(new Run { Text = "7", Field = new FieldRun { FieldType = "slidenum", Id = "{12345678-1234-1234-1234-123456789012}" } });
        paragraph.Runs.Add(new Run { Text = " " });
        paragraph.Runs.Add(new Run
        {
            Text = "x+1",
            Math = new MathRunInfo
            {
                RawXml = "<a14:m xmlns:a14=\"http://schemas.microsoft.com/office/drawing/2010/main\" xmlns:m=\"http://schemas.openxmlformats.org/officeDocument/2006/math\"><m:oMath><m:r><m:t>x+1</m:t></m:r></m:oMath></a14:m>"
            }
        });
        paragraph.Runs.Add(new Run { Text = " after" });
        notes.Paragraphs.Add(paragraph);
        slide.Notes = notes;
        presentation.Slides.Add(slide);
        return new EditingSession(presentation, new PresentationCommandBus(presentation));
    }

    [Fact]
    public void AdjacentEditsPreserveRichRunsThroughUndoRedoAndPptx()
    {
        var session = CreateSession();
        session.SetCurrentSlideNotesText("Changed link 7 x+1 afterward");
        var runs = session.CurrentSlideNotes!.Paragraphs.Single().Runs;
        runs.Single(r => r.Hyperlink is not null).Hyperlink!.Url.Should().Be("https://example.com/");
        runs.Single(r => r.Field is not null).Field!.FieldType.Should().Be("slidenum");
        runs.Single(r => r.Math is not null).Text.Should().Be("x+1");

        session.Undo();
        session.CurrentSlideNotes!.Paragraphs.Single().Runs[0].Text.Should().Be("Before ");
        session.Redo();
        using var stream = new MemoryStream();
        PptxPackageWriter.Write(session.Presentation, stream);
        stream.Position = 0;
        var reopened = PptxPackageReader.Read(stream).Slides[0].Notes!.Paragraphs.Single().Runs;
        reopened.Single(r => r.Hyperlink is not null).Hyperlink!.Url.Should().Be("https://example.com/");
        reopened.Single(r => r.Field is not null).Field!.FieldType.Should().Be("slidenum");
        reopened.Single(r => r.Math is not null).Text.Should().Be("x+1");
    }

    [Fact]
    public void InlineObjectsSurviveAdjacentTypingAndAreNotDuplicated()
    {
        var session = CreateSession();
        var paragraph = session.CurrentSlideNotes!.Paragraphs.Single();
        paragraph.Runs.Insert(1, new Run { Text = "\uFFFC", InlineTable = new InlineTableInfo() });
        session.SetCurrentSlideNotesText("New Before \uFFFCLink".Replace("Link", "link", StringComparison.Ordinal) + " 7 x+1 after");
        session.SetCurrentSlideNotesText("New Before \uFFFClink 7 x+1 after!");
        var runs = session.CurrentSlideNotes!.Paragraphs.Single().Runs;
        runs.Count(r => r.InlineTable is not null).Should().Be(1);
        runs.Single(r => r.InlineTable is not null).Text.Should().Be("\uFFFC");
        PptxSaveWarnings.Describe(session.Presentation).Should()
            .Contain(message => message.Contains("Inline objects in speaker notes"));
        session.Undo();
        session.CurrentSlideNotes!.Paragraphs.Single().Runs.Count(r => r.InlineTable is not null).Should().Be(1);
    }

    [Fact]
    public void EditingInsideFieldDropsOnlyTheModifiedPayload()
    {
        var session = CreateSession();
        session.SetCurrentSlideNotesText("Before link 88 x+1 after");
        var runs = session.CurrentSlideNotes!.Paragraphs.Single().Runs;
        runs.Should().NotContain(r => r.Field is not null);
        runs.Should().ContainSingle(r => r.Hyperlink is not null);
        runs.Should().ContainSingle(r => r.Math is not null);
    }

    [Fact]
    public void ParagraphInsertionKeepsRichRunsOnTheirOriginalText()
    {
        var session = CreateSession();
        session.SetCurrentSlideNotesText("New paragraph.\r\nBefore link 7 x+1 after");
        var paragraphs = session.CurrentSlideNotes!.Paragraphs;
        paragraphs.Should().HaveCount(2);
        paragraphs[0].Runs.Should().NotContain(r => r.Hyperlink is not null);
        paragraphs[1].Runs.Should().ContainSingle(r => r.Hyperlink is not null);
        paragraphs[1].Runs.Should().ContainSingle(r => r.Field is not null);
        paragraphs[1].Runs.Should().ContainSingle(r => r.Math is not null);
    }

    [Fact]
    public void InsertedTextDoesNotAcquireLinkOrDuplicateField()
    {
        var session = CreateSession();
        session.SetCurrentSlideNotesText("Before liXnk 7 x+1 after");
        var runs = session.CurrentSlideNotes!.Paragraphs.Single().Runs;
        runs.Single(r => r.Text == "X").Hyperlink.Should().BeNull();
        runs.Should().ContainSingle(r => r.Field is not null);
        string.Concat(runs.Select(r => r.Text)).Should().Be("Before liXnk 7 x+1 after");
    }

    [Fact]
    public void DeletingFirstIdenticalWordKeepsTheSecondLink()
    {
        var session = CreateSession();
        var paragraph = session.CurrentSlideNotes!.Paragraphs.Single();
        paragraph.Runs.Clear();
        paragraph.Runs.Add(new Run { Text = "word", Hyperlink = new Hyperlink { Url = "https://first.example/" } });
        paragraph.Runs.Add(new Run { Text = "word", Hyperlink = new Hyperlink { Url = "https://second.example/" } });
        var pane = new PresentationNotesPaneSession(() => session);
        pane.ApplyText("word", 0);
        session.CurrentSlideNotes!.Paragraphs.Single().Runs.Single().Hyperlink!.Url
            .Should().Be("https://second.example/");
        session.Undo();
        session.CurrentSlideNotes!.Paragraphs.Single().Runs.Should().HaveCount(2);
        session.Redo();
        session.CurrentSlideNotes!.Paragraphs.Single().Runs.Single().Hyperlink!.Url
            .Should().Be("https://second.example/");
    }

    [Fact]
    public void CoalescedDeletionAndAppendPreserveTheSurvivingLinkThroughPptx()
    {
        var session = CreateSession();
        var paragraph = session.CurrentSlideNotes!.Paragraphs.Single();
        paragraph.Runs.Clear();
        paragraph.Runs.Add(new Run { Text = "word", Hyperlink = new Hyperlink { Url = "https://first.example/" } });
        paragraph.Runs.Add(new Run { Text = "word", Hyperlink = new Hyperlink { Url = "https://second.example/" } });
        var pane = new PresentationNotesPaneSession(() => session);
        pane.ApplyText("word", 0);
        pane.ApplyText("word!", 5);
        session.Undo();
        session.CurrentSlideNotes!.Paragraphs.Single().Runs.Should().HaveCount(2);
        session.Redo();
        session.CurrentSlideNotes!.Paragraphs.Single().Runs.Single(r => r.Hyperlink is not null)
            .Hyperlink!.Url.Should().Be("https://second.example/");
        using var stream = new MemoryStream();
        PptxPackageWriter.Write(session.Presentation, stream);
        stream.Position = 0;
        var runs = PptxPackageReader.Read(stream).Slides[0].Notes!.Paragraphs.Single().Runs;
        runs.Single(r => r.Hyperlink is not null).Hyperlink!.Url.Should().Be("https://second.example/");
    }

    [Fact]
    public void UnhintedEditDoesNotDiscardLaterNativeEditIdentity()
    {
        var session = CreateSession();
        var runs = session.CurrentSlideNotes!.Paragraphs.Single().Runs;
        runs.Clear();
        runs.Add(new Run { Text = "word", Hyperlink = new Hyperlink { Url = "https://first.example/" } });
        runs.Add(new Run { Text = "word", Hyperlink = new Hyperlink { Url = "https://second.example/" } });
        session.SetCurrentSlideNotesText("wordword!");
        new PresentationNotesPaneSession(() => session).ApplyText("word!", 0);
        session.CurrentSlideNotes!.Paragraphs.Single().Runs.Single(r => r.Hyperlink is not null)
            .Hyperlink!.Url.Should().Be("https://second.example/");
    }

    [Fact]
    public void CrLfInsideFieldUsesNormalizedOffsetsWithoutChangingPayload()
    {
        var session = CreateSession();
        var runs = session.CurrentSlideNotes!.Paragraphs.Single().Runs;
        runs.Clear();
        runs.Add(new Run { Text = "first\r\nsecond", Field = new FieldRun { FieldType = "custom" } });
        runs.Add(new Run { Text = " after" });
        var pane = new PresentationNotesPaneSession(() => session);
        var text = PresentationNotesPaneSession.FormatText(session.CurrentSlideNotes) + "!";
        pane.ApplyText(text, text.Length);
        session.CurrentSlideNotes!.Paragraphs.Single().Runs.Single(r => r.Field is not null)
            .Text.Should().Be("first\r\nsecond");
    }

    [Fact]
    public void LargeReplacementRetainsUniqueRichAnchor()
    {
        var session = CreateSession();
        var runs = session.CurrentSlideNotes!.Paragraphs.Single().Runs;
        runs.Clear();
        runs.Add(new Run { Text = new string('a', 1200) });
        runs.Add(new Run { Text = "LINK", Hyperlink = new Hyperlink { Url = "https://example.com/" } });
        runs.Add(new Run { Text = new string('b', 1200) });
        session.SetCurrentSlideNotesText(new string('c', 1200) + "LINK" + new string('d', 1200));
        session.CurrentSlideNotes!.Paragraphs.Single().Runs.Single(r => r.Hyperlink is not null)
            .Text.Should().Be("LINK");
    }

    [Fact]
    public void LargeReplacementDoesNotUseRelocatedPlainTextAsAnAnchor()
    {
        var session = CreateSession();
        var runs = session.CurrentSlideNotes!.Paragraphs.Single().Runs;
        runs.Clear();
        runs.Add(new Run { Text = "plainunique" });
        runs.Add(new Run { Text = "LINK", Hyperlink = new Hyperlink { Url = "https://example.com/" } });
        runs.Add(new Run { Text = new string('a', 1200) });
        session.SetCurrentSlideNotesText(new string('b', 1200) + "LINKplainunique");
        session.CurrentSlideNotes!.Paragraphs.Single().Runs.Single(r => r.Hyperlink is not null)
            .Text.Should().Be("LINK");
    }

    [Fact]
    public void InvalidNativeHintDoesNotPreventLaterIdentityTracking()
    {
        var session = CreateSession();
        var runs = session.CurrentSlideNotes!.Paragraphs.Single().Runs;
        runs.Clear();
        runs.Add(new Run { Text = "word", Hyperlink = new Hyperlink { Url = "https://first.example/" } });
        runs.Add(new Run { Text = "word", Hyperlink = new Hyperlink { Url = "https://second.example/" } });
        var pane = new PresentationNotesPaneSession(() => session);
        pane.ApplyTextChange("wordword!", 100, 0, 1);
        pane.ApplyTextChange("word!", 0, 4, 0);
        session.CurrentSlideNotes!.Paragraphs.Single().Runs.Single(r => r.Hyperlink is not null)
            .Hyperlink!.Url.Should().Be("https://second.example/");
    }

    [Fact]
    public void CrLfBoundaryEditsKeepAdjacentLinkIdentity()
    {
        var session = CreateSession();
        var runs = session.CurrentSlideNotes!.Paragraphs.Single().Runs;
        runs.Clear();
        runs.Add(new Run { Text = "word", Hyperlink = new Hyperlink { Url = "https://first.example/" } });
        runs.Add(new Run { Text = "\r\n" });
        runs.Add(new Run { Text = "word", Hyperlink = new Hyperlink { Url = "https://second.example/" } });
        var pane = new PresentationNotesPaneSession(() => session);
        pane.ApplyTextChange("word\nword", 4, 1, 0);
        pane.ApplyTextChange("word", 0, 5, 0);
        session.CurrentSlideNotes!.Paragraphs.SelectMany(p => p.Runs).Single(r => r.Hyperlink is not null)
            .Hyperlink!.Url.Should().Be("https://second.example/");
    }

    [Fact]
    public void SmallReplacementRetainsUniqueMovedField()
    {
        var session = CreateSession();
        var runs = session.CurrentSlideNotes!.Paragraphs.Single().Runs;
        runs.Clear();
        runs.Add(new Run { Text = "AAAAAAAAAA" });
        runs.Add(new Run { Text = "X", Field = new FieldRun { FieldType = "custom" } });
        session.SetCurrentSlideNotesText("XAAAAAAAAAA");
        session.CurrentSlideNotes!.Paragraphs.Single().Runs.Single(r => r.Field is not null)
            .Text.Should().Be("X");
    }

    [Fact]
    public void CrLfAcrossRunsNormalizesAsOneBreak()
    {
        var session = CreateSession();
        var runs = session.CurrentSlideNotes!.Paragraphs.Single().Runs;
        runs.Clear();
        runs.Add(new Run { Text = "first\r" });
        runs.Add(new Run { Text = "\nsecond", Hyperlink = new Hyperlink { Url = "https://example.com/" } });
        var pane = new PresentationNotesPaneSession(() => session);
        pane.ApplyText("New first\r\nsecond", 4);
        var notes = session.CurrentSlideNotes!;
        SpeakerNotesTextEditPlannerTestText(notes).Should().Be("New first\nsecond");
        notes.Paragraphs.Single().Runs.Single(r => r.Hyperlink is not null)
            .Hyperlink!.Url.Should().Be("https://example.com/");
    }

    [Theory]
    [InlineData("first\nsecond", "first\r\nsecond")]
    [InlineData("first\r\nsecond", "first\nsecond")]
    public void EquivalentNewlinesDoNotCreateUndoEntries(string stored, string displayed)
    {
        var session = CreateSession();
        var runs = session.CurrentSlideNotes!.Paragraphs.Single().Runs;
        runs.Clear();
        runs.Add(new Run { Text = stored, Hyperlink = new Hyperlink { Url = "https://example.com/" } });
        var pane = new PresentationNotesPaneSession(() => session);
        pane.ApplyText(displayed).Changed.Should().BeFalse();
        session.Bus.CanUndo.Should().BeFalse();
        session.CurrentSlideNotes!.Paragraphs.Single().Runs.Single().Text.Should().Be(stored);
    }

    [Fact]
    public void InsertedEmptyParagraphUsesFollowingParagraphFormatting()
    {
        var session = CreateSession();
        var notes = new TextBody();
        notes.Paragraphs.Add(new Paragraph
        {
            Align = TextAlign.Left,
            Runs = { new Run { Text = "A" } }
        });
        notes.Paragraphs.Add(new Paragraph
        {
            Align = TextAlign.Right,
            Runs = { new Run { Text = "B" } }
        });
        session.SetCurrentSlideNotes(notes);

        var pane = new PresentationNotesPaneSession(() => session);
        pane.ApplySelectionText("A\n\nB", "A\nB", selectionStart: 1, selectionEnd: 1);

        session.CurrentSlideNotes!.Paragraphs.Should().HaveCount(3);
        session.CurrentSlideNotes!.Paragraphs[1].Align.Should().Be(TextAlign.Right);
        session.CurrentSlideNotes!.Paragraphs[2].Align.Should().Be(TextAlign.Right);
    }

    [Fact]
    public void SelectionChangeKeepsDistinctDuplicateLinkIdentity()
    {
        var session = CreateSession();
        var runs = session.CurrentSlideNotes!.Paragraphs.Single().Runs;
        runs.Clear();
        runs.Add(new Run { Text = "word", Hyperlink = new Hyperlink { Url = "https://first.example/" } });
        runs.Add(new Run { Text = "word", Hyperlink = new Hyperlink { Url = "https://middle.example/" } });
        runs.Add(new Run { Text = "word", Hyperlink = new Hyperlink { Url = "https://last.example/" } });

        new PresentationNotesPaneSession(() => session)
            .ApplySelectionText("wordnewword", "wordwordword", selectionStart: 4, selectionEnd: 8);

        var links = session.CurrentSlideNotes!.Paragraphs.Single().Runs
            .Where(run => run.Hyperlink is not null).Select(run => run.Hyperlink!.Url);
        links.Should().Equal("https://first.example/", "https://last.example/");
    }

    private static string SpeakerNotesTextEditPlannerTestText(TextBody notes) =>
        string.Join("\n", notes.Paragraphs.Select(p => string.Concat(p.Runs.Select(r => r.Text))))
            .Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');

    [Fact]
    public void MultilineAtomicRunSurvivesAdjacentEdit()
    {
        var session = CreateSession();
        var paragraph = session.CurrentSlideNotes!.Paragraphs.Single();
        paragraph.Runs.Clear();
        paragraph.Runs.Add(new Run { Text = "Before " });
        paragraph.Runs.Add(new Run { Text = "first\nsecond", Field = new FieldRun { FieldType = "custom" } });
        paragraph.Runs.Add(new Run { Text = " after" });
        var pane = new PresentationNotesPaneSession(() => session);
        pane.ApplyText("New Before first\nsecond after", 4);
        var runs = session.CurrentSlideNotes!.Paragraphs.Single().Runs;
        runs.Single(r => r.Field is not null).Text.Should().Be("first\nsecond");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TypingThenRevertingInsideAtomicRunRestoresPayload(bool editMath)
    {
        var session = CreateSession();
        var paragraph = session.CurrentSlideNotes!.Paragraphs.Single();
        paragraph.Runs.Single(r => r.Field is not null).Text = "123";
        var pane = new PresentationNotesPaneSession(() => session);
        var original = PresentationNotesPaneSession.FormatText(session.CurrentSlideNotes);
        var at = original.IndexOf(editMath ? "x+1" : "123", StringComparison.Ordinal) + 1;
        pane.ApplyText(original.Insert(at, "X"), at + 1);
        pane.ApplyText(original, at);
        var runs = session.CurrentSlideNotes!.Paragraphs.Single().Runs;
        runs.Should().ContainSingle(r => r.Field is not null);
        runs.Should().ContainSingle(r => r.Math is not null);
        session.Undo();
        session.CurrentSlideNotes!.Paragraphs.Single().Runs.Should().ContainSingle(r => r.Field is not null);
        session.Redo();
        using var stream = new MemoryStream();
        PptxPackageWriter.Write(session.Presentation, stream);
        stream.Position = 0;
        var reopened = PptxPackageReader.Read(stream).Slides[0].Notes!.Paragraphs.Single().Runs;
        reopened.Single(r => r.Field is not null).Text.Should().Be("123");
        reopened.Single(r => r.Math is not null).Text.Should().Be("x+1");
    }
}
