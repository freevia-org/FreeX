using System.IO.Compression;
using System.Xml.Linq;
using FreeW.App.Presentation.DocumentView;
using FreeW.App.Presentation.Editing;
using FreeW.Core.IO;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Rendering.Tests;

public sealed partial class BodyPreeditLifecycleBoundaryTests
{
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public Task SelectedStyleOnlyBodyClearHonorsTrackingAndKeepsCanonicalReviewHistory(bool track, bool suppressFormatting) => Run(() =>
    {
        using var fixture = new Fixture(text: "DROPTAIL", selection: "TAIL", configure: document =>
        {
            var raw = DocumentEmbeddedFontTests.Formatting() with
                { LanguageTag = "en-US", ColorHex = "#602B80", Italic = false, Underline = false };
            document.DefaultRun = raw; document.DefaultParagraph = ParagraphFormatting.Default;
            document.TrackRevisions = track; document.DoNotTrackFormatting = suppressFormatting;
            document.Styles.Clear();
            document.Styles["Normal"] = new DocumentStyle
                { Id = "Normal", Name = "Normal", Type = StyleType.Paragraph, IsDefault = true, Run = raw };
            document.Styles["CaseUnderline"] = new DocumentStyle
                { Id = "CaseUnderline", Name = "Case Underline", Type = StyleType.Character, Run = new() { Underline = true } };
            document.Styles["DefaultParagraphFont"] = new DocumentStyle
            {
                Id = "DefaultParagraphFont", Name = "Default Paragraph Font", Type = StyleType.Character,
                IsDefault = true, Run = RunFormatting.Default,
            };
            var sourceParagraph = document.Paragraphs.Single(); sourceParagraph.StyleId = "Normal";
            sourceParagraph.Formatting = ParagraphFormatting.Default; sourceParagraph.Runs.Clear();
            sourceParagraph.Runs.Add(new FreeW.Core.Model.Run("DROP", raw));
            sourceParagraph.Runs.Add(new FreeW.Core.Model.Run("TAIL", RunFormatting.Default) { StyleId = "CaseUnderline" });
        });
        var paragraph = fixture.Document.Paragraphs.Single(); var originalRuns = paragraph.Runs.ToArray();
        var prefixFormat = originalRuns[0].Formatting; var paragraphFormat = paragraph.Formatting;
        var markFormat = paragraph.MarkFormatting; var defaultRun = fixture.Document.DefaultRun;
        var defaultParagraph = fixture.Document.DefaultParagraph; var catalog = StyledCatalog(fixture.Document);
        var styles = fixture.Document.Styles.ToArray(); var before = Snapshot(fixture.Document);
        var initial = fixture.File.Editing.GetCommittedState(); var saved = fixture.File.SavedIdentity;
        var transitions = new List<DocumentCommittedTransition>(); var faults = new List<DocumentCommittedObserverFault>();
        using var observe = fixture.File.Editing.ObserveCommittedTransitions(transitions.Add, faults.Add);
        originalRuns[1].Formatting.Should().BeSameAs(RunFormatting.Default);
        originalRuns[1].StyleId.Should().Be("CaseUnderline"); originalRuns[1].FormatRevision.Should().BeNull();
        DocumentRunFormattingResolver.Resolve(fixture.Document, paragraph, originalRuns[1]).Underline.Should().BeTrue();
        fixture.View.TrackChangesEnabled.Should().Be(track); fixture.Document.DoNotTrackFormatting.Should().Be(suppressFormatting);
        AssertSelectionAndOwners(); TrackingClearExport(fixture.Document, cleared: false, expectedRevision: null); fixture.AssertUntouched();

        // Exactly one real public selected BODY gesture, with no pending named-style intent or IME route.
        fixture.View.ClearFormatting(); Layout(fixture.View);
        var clearRun = StyledRunAt(paragraph, 4); var clearStyle = clearRun.StyleId;
        var clearRevision = clearRun.FormatRevision; var shouldTrack = track && !suppressFormatting;
        AssertCleared(); AssertSelectionAndOwners();
        var clearState = fixture.File.Editing.GetCommittedState(); var clearSource = Snapshot(fixture.Document);
        clearState.Identity.Should().NotBe(initial.Identity); fixture.File.SavedIdentity.Should().Be(saved);
        fixture.File.IsDirty.Should().BeTrue(); fixture.View.CanUndo.Should().BeTrue(); fixture.View.CanRedo.Should().BeFalse();
        transitions.Select(value => value.Kind).Should().Equal(DocumentCommittedTransitionKind.HistoryCommit); faults.Should().BeEmpty();
        TrackingClearExport(fixture.Document, cleared: true, expectedRevision: clearRevision);

        if (shouldTrack)
        {
            clearRevision.Should().NotBeNull(); clearRevision!.PreviousStyleId.Should().Be("CaseUnderline");
            clearRevision.PreviousFormatting.Should().Be(RunFormatting.Default);
            var entry = fixture.View.Revisions.Should().ContainSingle().Which;
            entry.Kind.Should().Be(RevisionEntryKind.Formatting); entry.Run.Should().BeSameAs(clearRun);
            fixture.View.RejectRevision(entry).Should().BeTrue(); Layout(fixture.View);
            var rejected = fixture.File.Editing.GetCommittedState();
            AssertOriginalRole(); Snapshot(fixture.Document).Should().Be(before);
            rejected.Identity.Should().NotBe(clearState.Identity); fixture.File.IsDirty.Should().BeTrue();
            TrackingClearExport(fixture.Document, cleared: false, expectedRevision: null);

            fixture.View.Undo(); Layout(fixture.View); AssertCleared(); AssertSelectionAndOwners();
            StyledRunAt(paragraph, 4).Should().BeSameAs(clearRun); clearRun.StyleId.Should().Be(clearStyle);
            clearRun.FormatRevision.Should().BeSameAs(clearRevision); Snapshot(fixture.Document).Should().Be(clearSource);
            fixture.File.Editing.GetCommittedState().Identity.Should().Be(clearState.Identity);
            UndoClear(); RedoClear();
            fixture.View.Redo(); Layout(fixture.View); AssertOriginalRole(); AssertSelectionAndOwners();
            fixture.File.Editing.GetCommittedState().Identity.Should().Be(rejected.Identity); fixture.File.IsDirty.Should().BeTrue();
            fixture.File.SavedIdentity.Should().Be(saved); TrackingClearExport(fixture.Document, cleared: false, expectedRevision: null);
            transitions.Select(value => value.Kind).Should().Equal(DocumentCommittedTransitionKind.HistoryCommit,
                DocumentCommittedTransitionKind.HistoryCommit, DocumentCommittedTransitionKind.Undo,
                DocumentCommittedTransitionKind.Undo, DocumentCommittedTransitionKind.Redo, DocumentCommittedTransitionKind.Redo);
        }
        else
        {
            clearRevision.Should().BeNull(); fixture.View.Revisions.Should().BeEmpty();
            UndoClear(); RedoClear();
            transitions.Select(value => value.Kind).Should().Equal(DocumentCommittedTransitionKind.HistoryCommit,
                DocumentCommittedTransitionKind.Undo, DocumentCommittedTransitionKind.Redo);
        }
        fixture.View.CanUndo.Should().BeTrue(); fixture.View.CanRedo.Should().BeFalse(); faults.Should().BeEmpty();

        void UndoClear()
        {
            fixture.View.Undo(); Layout(fixture.View); AssertOriginalRole(); AssertSelectionAndOwners();
            paragraph.Runs.Should().Equal(originalRuns); Snapshot(fixture.Document).Should().Be(before);
            fixture.File.Editing.GetCommittedState().Identity.Should().Be(initial.Identity);
            fixture.File.SavedIdentity.Should().Be(saved); fixture.File.IsDirty.Should().BeFalse();
            fixture.View.CanUndo.Should().BeFalse(); fixture.View.CanRedo.Should().BeTrue();
            TrackingClearExport(fixture.Document, cleared: false, expectedRevision: null);
        }

        void RedoClear()
        {
            fixture.View.Redo(); Layout(fixture.View); AssertCleared(); AssertSelectionAndOwners();
            StyledRunAt(paragraph, 4).Should().BeSameAs(clearRun); clearRun.StyleId.Should().Be(clearStyle);
            clearRun.FormatRevision.Should().BeSameAs(clearRevision); Snapshot(fixture.Document).Should().Be(clearSource);
            fixture.File.Editing.GetCommittedState().Identity.Should().Be(clearState.Identity);
            fixture.File.SavedIdentity.Should().Be(saved); fixture.File.IsDirty.Should().BeTrue();
            TrackingClearExport(fixture.Document, cleared: true, expectedRevision: clearRevision);
        }

        void AssertCleared()
        {
            var run = StyledRunAt(paragraph, 4);
            (run.StyleId is null or "DefaultParagraphFont").Should().BeTrue("the old style link must be removed without inventing a replacement style");
            run.Formatting.Should().Be(RunFormatting.Default);
            DocumentRunFormattingResolver.Resolve(fixture.Document, paragraph, run).Underline.Should().BeFalse();
            if (shouldTrack)
            {
                run.FormatRevision.Should().NotBeNull(); run.FormatRevision!.PreviousStyleId.Should().Be("CaseUnderline");
                run.FormatRevision.PreviousFormatting.Should().Be(RunFormatting.Default);
            }
            else { run.FormatRevision.Should().BeNull(); fixture.View.Revisions.Should().BeEmpty(); }
        }

        void AssertOriginalRole()
        {
            var run = StyledRunAt(paragraph, 4); run.StyleId.Should().Be("CaseUnderline");
            run.Formatting.Should().Be(RunFormatting.Default); run.FormatRevision.Should().BeNull();
            DocumentRunFormattingResolver.Resolve(fixture.Document, paragraph, run).Underline.Should().BeTrue();
            fixture.View.Revisions.Should().BeEmpty();
        }

        void AssertSelectionAndOwners()
        {
            fixture.View.Document.Should().BeSameAs(fixture.Document); fixture.File.Editing.Document.Should().BeSameAs(fixture.Document);
            fixture.Document.Paragraphs.Single().Should().BeSameAs(paragraph); paragraph.PlainText.Should().Be("DROPTAIL");
            var selection = fixture.View.GetSelectionRichSnapshot(); selection.Document.Should().BeSameAs(fixture.Document);
            var span = selection.Ranges.Should().ContainSingle().Which;
            span.Paragraph.Should().BeSameAs(paragraph); span.StartOffset.Should().Be(4); span.EndOffset.Should().Be(8);
            fixture.View.SelectedText.Should().Be("TAIL"); paragraph.StyleId.Should().Be("Normal");
            paragraph.Formatting.Should().BeSameAs(paragraphFormat); paragraph.MarkFormatting.Should().BeSameAs(markFormat);
            fixture.Document.DefaultRun.Should().BeSameAs(defaultRun); fixture.Document.DefaultParagraph.Should().BeSameAs(defaultParagraph);
            fixture.Document.TrackRevisions.Should().Be(track); fixture.Document.DoNotTrackFormatting.Should().Be(suppressFormatting);
            StyledCatalog(fixture.Document).Should().Be(catalog); StyledCatalogOwners(fixture.Document, styles);
            for (var offset = 0; offset < 4; offset++)
            {
                var prefix = StyledRunAt(paragraph, offset); prefix.StyleId.Should().BeNull();
                prefix.Formatting.Should().BeSameAs(prefixFormat); prefix.FormatRevision.Should().BeNull();
            }
        }
    });

    private static void TrackingClearExport(TextDocument document, bool cleared, FormatRevision? expectedRevision)
    {
        XNamespace w = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
        var source = Snapshot(document);
        using var bytes = new MemoryStream(); DocxWriter.Write(document, bytes); bytes.Position = 0;
        using (var zip = new ZipArchive(bytes, ZipArchiveMode.Read, leaveOpen: true))
        {
            using var xmlInput = zip.GetEntry("word/document.xml")!.Open(); var xml = XDocument.Load(xmlInput);
            var target = xml.Descendants(w + "r").Single(element => (string?)element.Element(w + "t") == "TAIL");
            var properties = target.Element(w + "rPr"); var style = (string?)properties?.Element(w + "rStyle")?.Attribute(w + "val");
            if (cleared) (style is null or "DefaultParagraphFont").Should().BeTrue(); else style.Should().Be("CaseUnderline");
            var changes = xml.Descendants(w + "rPrChange").ToArray();
            changes.Should().HaveCount(expectedRevision is null ? 0 : 1);
            if (expectedRevision is not null)
            {
                var previous = changes[0].Element(w + "rPr")!;
                ((string?)previous.Element(w + "rStyle")?.Attribute(w + "val")).Should().Be("CaseUnderline");
                ((string?)changes[0].Attribute(w + "author")).Should().Be(expectedRevision.Author);
                ((string?)changes[0].Attribute(w + "date")).Should().Be(expectedRevision.DateXml);
            }
        }
        bytes.Position = 0; var fresh = DocxReader.Read(bytes); var paragraph = fresh.Paragraphs.Single();
        paragraph.PlainText.Should().Be("DROPTAIL"); var run = StyledRunAt(paragraph, 4);
        if (cleared) (run.StyleId is null or "DefaultParagraphFont").Should().BeTrue(); else run.StyleId.Should().Be("CaseUnderline");
        run.Formatting.Underline.Should().BeFalse(); run.Formatting.Italic.Should().BeFalse();
        DocumentRunFormattingResolver.Resolve(fresh, paragraph, run).Underline.Should().Be(!cleared);
        if (expectedRevision is null) run.FormatRevision.Should().BeNull();
        else
        {
            run.FormatRevision.Should().NotBeNull(); run.FormatRevision!.PreviousStyleId.Should().Be("CaseUnderline");
            run.FormatRevision.PreviousFormatting.Should().Be(RunFormatting.Default);
            run.FormatRevision.Author.Should().Be(expectedRevision.Author); run.FormatRevision.DateXml.Should().Be(expectedRevision.DateXml);
        }
        fresh.Styles["CaseUnderline"].Run.Underline.Should().BeTrue();
        fresh.Styles["DefaultParagraphFont"].Run.Underline.Should().BeFalse(); Snapshot(document).Should().Be(source);
    }
}
