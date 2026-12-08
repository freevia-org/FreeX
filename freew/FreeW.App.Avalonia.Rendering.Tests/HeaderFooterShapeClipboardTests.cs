using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Security.Cryptography;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Themes.Fluent;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Free.Shared.AppServices;
using FreeW.App.Avalonia.Editing;
using FreeW.App.Presentation.Editing;
using FreeW.App.Presentation.Options;
using FreeW.App.Presentation.Shell;
using FreeW.Core.IO;
using FreeW.Core.Model;
using ModelGroup = FreeW.Core.Model.DrawingGroup;
using ModelRun = FreeW.Core.Model.Run;

namespace FreeW.App.Avalonia.Rendering.Tests;

// Normal production shell routes. No detached LoadDocument, private caret/target injection,
// support switches, native clipboard access or invented completion of a blocked I/O route.
public sealed class HeaderFooterShapeClipboardTests
{
    private const string SourceDate = "2026-02-03T04:05:06Z";
    private static readonly HeadlessUnitTestSession Session = HeadlessUnitTestSession.GetOrStartForAssembly(typeof(EmbeddedFontSkiaApp).Assembly);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task NativeCopyPreservesOriginalPPrRunAndSelectedPilcrowMetadata(bool grouped) => InWindow("metadata", grouped, async fixture =>
    {
        fixture.SelectAllByKeys(); var view = fixture.View; var source = fixture.Shape.TextParagraphs.ToArray();
        source[0].ParagraphFormatRevision.Should().NotBeNull(); source[0].ParagraphFormatRevision!.PreviousStyle.Should().NotBeNull();
        source[0].MarkRevision.Should().Be(RevisionKind.Inserted); source[0].MarkFormatting.Should().NotBeNull();
        var ranges = view.GetSelectionRichSnapshot().Ranges; ranges.Should().HaveCount(2); ranges[0].IncludesParagraphMark.Should().BeTrue();
        var before = Snapshot(fixture.Document); var state = fixture.State;
        await fixture.Start("copy"); fixture.Clipboard.WriteCalls.Should().Be(1, "the real Copy route must transfer the admitted HF selection");
        var copied = Native(fixture.Clipboard.Written!); copied.Blocks.Should().HaveCount(2);
        var actual = copied.Blocks.Cast<Paragraph>().ToArray();
        AssertParagraphMetadata(actual[0], source[0]); AssertRuns(actual[0], source[0]); AssertRuns(actual[1], source[1]);
        copied.Styles.ContainsKey(source[0].StyleId!).Should().BeTrue();
        SamePayload(before, fixture.Document); fixture.State.Should().Be(state); fixture.AssertNoTransitions();
    });

    [Fact]
    public Task CopyOfAnEmptyParagraphBreakKeepsItsOriginalMarkFormattingAndRevision() => InWindow("empty-marks", false, async fixture =>
    {
        fixture.SelectAllByKeys(); fixture.View.SelectedText.Should().Be("\n");
        var source = fixture.Shape.TextParagraphs[0]; source.Runs.Should().BeEmpty(); source.MarkRevision.Should().Be(RevisionKind.Inserted);
        var before = Snapshot(fixture.Document); var state = fixture.State;
        await fixture.Start("copy"); fixture.Clipboard.WriteCalls.Should().Be(1);
        var copied = Native(fixture.Clipboard.Written!); copied.Blocks.Should().HaveCount(2, "the selected empty pilcrow and trailing empty fragment must survive");
        var first = copied.Blocks[0].Should().BeOfType<Paragraph>().Which; first.PlainText.Should().BeEmpty(); AssertParagraphMetadata(first, source);
        SamePayload(before, fixture.Document); fixture.State.Should().Be(state); fixture.AssertNoTransitions();
    });

    [Fact]
    public Task WholeAtomicFieldCopyKeepsTheOriginalCacheInstructionAndLock() => InWindow("field", false, async fixture =>
    {
        fixture.Place(0); Press(fixture.View, Key.End, KeyModifiers.Shift);
        var range = fixture.View.GetSelectionRichSnapshot().Ranges.Should().ContainSingle().Which;
        range.Paragraph.Should().BeSameAs(fixture.Shape.TextParagraphs[0]); range.StartOffset.Should().Be(0);
        range.EndOffset.Should().Be(range.Paragraph.PlainText.Length);
        var source = range.Paragraph.Runs.Should().ContainSingle().Which; source.FieldKind.Should().Be(RunFieldKind.PageNumber); source.FieldLocked.Should().BeTrue();
        var before = Snapshot(fixture.Document); var state = fixture.State;
        await fixture.Start("copy"); fixture.Clipboard.WriteCalls.Should().Be(1, "a whole field is a real atomic copy, not an empty raw-literal selection");
        fixture.Clipboard.Written!.Text.Should().Be(source.Text, "the current shape renderer displays this locked source cache");
        var copied = Native(fixture.Clipboard.Written!); var run = copied.Blocks.Cast<Paragraph>().Single().Runs.Should().ContainSingle().Which;
        JsonSerializer.Serialize(run).Should().Be(JsonSerializer.Serialize(source));
        SamePayload(before, fixture.Document); fixture.State.Should().Be(state); fixture.AssertNoTransitions();
    });

    [Fact]
    public Task SuccessfulDelayedCutDeletesOnlyTheCapturedHfRangeAndOneHistoryGesture() => InWindow("literal", false, async fixture =>
    {
        fixture.SelectToken(); var before = Snapshot(fixture.Document); var state = fixture.State; var caret = fixture.View.HeaderFooterShapeCaretInfo;
        fixture.Clipboard.HoldWrite(); var operation = fixture.Start("cut");
        fixture.Clipboard.WriteCalls.Should().Be(1, "a current supported Cut must actually start the platform write before it can delete");
        operation.IsCompleted.Should().BeFalse(); SamePayload(before, fixture.Document); fixture.AssertNoTransitions();
        Native(fixture.Clipboard.Written!).Blocks.Cast<Paragraph>().Single().PlainText.Should().Be("TARGET");
        fixture.Clipboard.CompleteWrite(PlatformClipboardWriteResult.Success()); await operation;
        fixture.Shape.TextParagraphs[0].PlainText.Should().Be("tail"); fixture.AssertBodyUnchanged(); fixture.View.SelectedText.Should().BeEmpty();
        var accepted = Snapshot(fixture.Document); var acceptedState = fixture.State; acceptedState.Identity.Should().NotBe(state.Identity);
        fixture.View.Undo(); SamePayload(before, fixture.Document); fixture.State.Identity.Should().Be(state.Identity);
        fixture.View.SelectedText.Should().Be("TARGET"); fixture.View.HeaderFooterShapeCaretInfo.Should().Be(caret);
        fixture.View.Redo(); SamePayload(accepted, fixture.Document); fixture.State.Identity.Should().Be(acceptedState.Identity);
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task FailedOrUnavailableDelayedCutDoesNotDeleteOrPublishHistory(bool unavailable) => InWindow("literal", false, async fixture =>
    {
        fixture.SelectToken(); var before = Snapshot(fixture.Document); var state = fixture.State;
        fixture.Clipboard.HoldWrite(); var operation = fixture.Start("cut");
        fixture.Clipboard.WriteCalls.Should().Be(1, "this is a held real write, not a synthetic wait after a capability refusal"); operation.IsCompleted.Should().BeFalse();
        fixture.Clipboard.CompleteWrite(unavailable ? PlatformClipboardWriteResult.Unavailable() : PlatformClipboardWriteResult.Failed("test clipboard refusal")); await operation;
        SamePayload(before, fixture.Document); fixture.State.Should().Be(state); fixture.View.SelectedText.Should().Be("TARGET"); fixture.AssertNoTransitions();
    });

    [Fact]
    public Task EqualDataRawRunReplacementDuringCutCannotDeleteTheForeignRun() => InWindow("literal", false, async fixture =>
    {
        fixture.SelectToken(); var paragraph = fixture.Shape.TextParagraphs[0]; var original = paragraph.Runs[0];
        var state = fixture.State; var stamp = fixture.View.CaptureClipboardSelectionStamp();
        fixture.Clipboard.HoldWrite(); var operation = fixture.Start("cut"); fixture.Clipboard.WriteCalls.Should().Be(1); operation.IsCompleted.Should().BeFalse();
        var foreign = DocumentModelCloner.CloneRun(original, RevisionClonePolicy.Preserve); paragraph.Runs[0] = foreign;
        fixture.State.Should().Be(state, "the adversarial raw replacement deliberately does not notify the bus"); fixture.View.SelectedText.Should().Be("TARGET");
        var afterDrift = Snapshot(fixture.Document); var afterCaret = fixture.View.HeaderFooterShapeCaretInfo;
        fixture.View.MatchesClipboardSelectionStamp(stamp).Should().BeFalse("an equal-data foreign run cannot satisfy the captured HF source witness");
        fixture.Clipboard.CompleteWrite(PlatformClipboardWriteResult.Success()); await operation;
        SamePayload(afterDrift, fixture.Document); paragraph.Runs[0].Should().BeSameAs(foreign); original.Text.Should().Be("TARGETtail");
        fixture.State.Should().Be(state); fixture.View.HeaderFooterShapeCaretInfo.Should().Be(afterCaret); fixture.AssertNoTransitions();
    });

    [Theory]
    [InlineData("plain")]
    [InlineData("merge")]
    public Task MultilineTextPasteReplacesTheActualHfSelectionWithOneUndoGesture(string kind) => InWindow("literal", false, async fixture =>
    {
        fixture.SelectToken(); var before = Snapshot(fixture.Document); var state = fixture.State;
        fixture.Clipboard.Content = new(Text: "FIRST\r\nSECOND"); await fixture.Start(kind);
        fixture.Clipboard.ReadCalls.Should().Be(1); fixture.Shape.TextParagraphs.Select(paragraph => paragraph.PlainText).Should().Equal("FIRST", "SECONDtail", "SECOND");
        fixture.AssertBodyUnchanged(); fixture.View.ShapeTextCaretInfo.Should().BeNull(); fixture.View.SelectedText.Should().BeEmpty();
        var accepted = Snapshot(fixture.Document); var acceptedState = fixture.State; acceptedState.Identity.Should().NotBe(state.Identity);
        fixture.View.Undo(); SamePayload(before, fixture.Document); fixture.State.Identity.Should().Be(state.Identity); fixture.View.SelectedText.Should().Be("TARGET");
        fixture.View.Redo(); SamePayload(accepted, fixture.Document); fixture.State.Identity.Should().Be(acceptedState.Identity);
    });

    [Fact]
    public Task NativePastePreservesIncomingRunsAndStyleLinksRatherThanFlatteningText() => InWindow("literal", false, async fixture =>
    {
        fixture.SelectToken(); var incoming = Incoming(); var source = (Paragraph)incoming.Blocks.Single();
        var run = source.Runs.Single(); var before = Snapshot(fixture.Document); var state = fixture.State;
        fixture.Clipboard.Content = FreeWClipboardApplicationWorkflow.CreateWriteContent("UNRELATED_TEXT_FALLBACK", incoming, incoming)!;
        AssertRuns((Paragraph)Native(fixture.Clipboard.Content).Blocks.Single(), source); // Prove actual transport input against original source, not a decoded golden.
        await fixture.Start("paste"); fixture.Clipboard.ReadCalls.Should().Be(1);
        var pasted = fixture.Shape.TextParagraphs[0].Runs.Should().ContainSingle(item => item.Text == run.Text).Which;
        pasted.Formatting.Should().Be(run.Formatting); pasted.StyleId.Should().Be(run.StyleId);
        pasted.HyperlinkUrl.Should().Be(run.HyperlinkUrl); pasted.HyperlinkAnchor.Should().Be(run.HyperlinkAnchor); pasted.HyperlinkTooltip.Should().Be(run.HyperlinkTooltip);
        fixture.Document.Styles.Should().ContainKey(run.StyleId!); fixture.Shape.PlainText.Should().NotContain("UNRELATED_TEXT_FALLBACK"); fixture.AssertBodyUnchanged();
        var accepted = Snapshot(fixture.Document); var acceptedState = fixture.State;
        fixture.View.Undo(); SamePayload(before, fixture.Document); fixture.State.Identity.Should().Be(state.Identity);
        fixture.View.Redo(); SamePayload(accepted, fixture.Document); fixture.State.Identity.Should().Be(acceptedState.Identity);
    });

    [Theory]
    [InlineData("table")]
    [InlineData("resource")]
    public Task UnsupportedNativePayloadRefusesWithoutDeletingSelectionOrUsingTextFallback(string kind) => InWindow("literal", false, async fixture =>
    {
        fixture.SelectToken(); var before = Snapshot(fixture.Document); var state = fixture.State; var incoming = Incoming();
        if (kind == "table") { incoming.Blocks.Clear(); var table = Table.Create(1, 1); table.Rows[0].Cells[0].Paragraphs[0].Runs.Add(new ModelRun("TABLE_PAYLOAD")); incoming.Blocks.Add(table); }
        else
        {
            var source = (Paragraph)incoming.Blocks.Single(); source.Runs[0].FootnoteId = 9876;
            incoming.Footnotes[9876] = new Footnote(9876) { Content = { new Paragraph("RESOURCE_NOTE") } };
        } // A well-formed referenced resource needs a resource-transfer capability, not a literal fallback.
        fixture.Clipboard.Content = FreeWClipboardApplicationWorkflow.CreateWriteContent("DO_NOT_FLATTEN", incoming, incoming)!;
        fixture.Clipboard.Content.GetBytes(FreeWClipboardApplicationWorkflow.NativeDocumentFormat, PlatformClipboardFormatScope.Application).Should().NotBeNull();
        await fixture.Start("paste"); fixture.Clipboard.ReadCalls.Should().Be(1);
        SamePayload(before, fixture.Document); fixture.State.Should().Be(state); fixture.View.SelectedText.Should().Be("TARGET"); fixture.AssertNoTransitions();
        fixture.Window.GetVisualDescendants().OfType<TextBlock>().Select(block => block.Text).Should().Contain(FreeWClipboardApplicationWorkflow.ClipboardUnsupportedMessage,
            "capability refusal must be observable rather than reported as a successful plain paste");
    });

    [Fact]
    public Task SelectAllAndPublicDeleteSelectionStayInsideTheTypedTextBox() => InWindow("literal", false, fixture =>
    {
        fixture.SelectToken(); var before = Snapshot(fixture.Document); var state = fixture.State;
        fixture.View.SelectAllText(); fixture.View.SelectedText.Should().Be("TARGETtail\nSECOND");
        fixture.View.GetSelectionRichSnapshot().Ranges.Select(range => range.Paragraph).Should().Equal(fixture.Shape.TextParagraphs);
        fixture.View.TryDeleteSelection().Should().BeTrue("the public command must report an applied typed HF deletion");
        fixture.Shape.PlainText.Should().BeEmpty(); fixture.AssertBodyUnchanged(); fixture.View.ShapeTextCaretInfo.Should().BeNull();
        var accepted = Snapshot(fixture.Document); var acceptedState = fixture.State;
        fixture.View.Undo(); SamePayload(before, fixture.Document); fixture.State.Identity.Should().Be(state.Identity); fixture.View.SelectedText.Should().Be("TARGETtail\nSECOND");
        fixture.View.Redo(); SamePayload(accepted, fixture.Document); fixture.State.Identity.Should().Be(acceptedState.Identity); return Task.CompletedTask;
    });

    [Theory]
    [InlineData("readonly")]
    [InlineData("final")]
    public Task ProtectedShapeAllowsCopyButConsumesAllDestructiveClipboardRoutes(string protection) => InWindow("literal", false, async fixture =>
    {
        fixture.SelectToken(); if (protection == "readonly") fixture.Document.Protection = new(ProtectionMode.ReadOnly); else fixture.Document.MarkedAsFinal = true;
        fixture.View.IsEditingLocked.Should().BeTrue(); var before = Snapshot(fixture.Document); var state = fixture.State;
        await fixture.Start("copy"); fixture.Clipboard.WriteCalls.Should().Be(1); fixture.Clipboard.Written!.Text.Should().Be("TARGET");
        await fixture.Start("cut"); await fixture.Start("paste"); await fixture.Start("plain"); await fixture.Start("merge");
        fixture.View.TryDeleteSelection().Should().BeFalse(); fixture.Clipboard.ReadCalls.Should().Be(0); fixture.Clipboard.WriteCalls.Should().Be(1);
        SamePayload(before, fixture.Document); fixture.State.Should().Be(state); fixture.View.SelectedText.Should().Be("TARGET"); fixture.AssertNoTransitions();
    });

    [Theory]
    [InlineData("run")]
    [InlineData("focus")]
    [InlineData("binding")]
    public Task PendingPasteCannotRetargetAfterRawSourceFocusOrCanonicalBindingChanges(string drift) => InWindow("literal", false, async fixture =>
    {
        fixture.SelectToken(); var stamp = fixture.View.CaptureClipboardSelectionStamp(); var paragraph = fixture.Shape.TextParagraphs[0];
        fixture.Clipboard.Content = new(Text: "LATE_TEXT"); fixture.Clipboard.HoldRead(); var operation = fixture.Start("paste");
        fixture.Clipboard.ReadCalls.Should().Be(1); operation.IsCompleted.Should().BeFalse();
        if (drift == "run") paragraph.Runs[0] = DocumentModelCloner.CloneRun(paragraph.Runs[0], RevisionClonePolicy.Preserve);
        else if (drift == "focus") { fixture.View.FindNext("AWAY_BODY").Should().BeTrue(); Press(fixture.View, Key.Left); }
        else
        {
            var path = Path.Combine(fixture.Temporary.Path, "replacement.docx"); DocxWriter.Write(CreateDocument("literal", false), path);
            var files = Field<FreeWDocumentFileWorkflow>(fixture.Window, "_documentFileWorkflow");
            (await files.OpenPathAsync(path, suppressRecentFiles: true)).Succeeded.Should().BeTrue();
            fixture.View.CaptureExternalMutationInvocation()!.IsCanonical.Should().BeTrue(); fixture.View.Document.Should().NotBeSameAs(fixture.Document);
        }
        var originalBefore = Snapshot(fixture.Document); var currentDocument = fixture.View.Document; var currentBefore = Snapshot(currentDocument);
        var current = fixture.View.CaptureExternalMutationInvocation(); current.Should().NotBeNull(); var selection = fixture.View.SelectedText;
        fixture.View.MatchesClipboardSelectionStamp(stamp).Should().BeFalse("pending clipboard intent pins exact source runs, source owner and native selection");
        var changesAfterDrift = fixture.Changed; var receiptsAfterDrift = fixture.Receipts.ToArray();
        fixture.Clipboard.CompleteRead(); await operation;
        SamePayload(originalBefore, fixture.Document); SamePayload(currentBefore, currentDocument); fixture.View.SelectedText.Should().Be(selection);
        fixture.View.CaptureExternalMutationInvocation()!.State.Should().Be(current!.State);
        fixture.Changed.Should().Be(changesAfterDrift); fixture.Receipts.Should().Equal(receiptsAfterDrift);
    });

    [Theory]
    [InlineData("cut", "theme")]
    [InlineData("cut", "script-fonts")]
    [InlineData("cut", "default-run-flag")]
    [InlineData("cut", "default-paragraph-flag")]
    [InlineData("cut", "font-owner")]
    [InlineData("cut", "font-bytes")]
    [InlineData("paste", "theme")]
    [InlineData("paste", "script-fonts")]
    [InlineData("paste", "default-run-flag")]
    [InlineData("paste", "default-paragraph-flag")]
    [InlineData("paste", "font-owner")]
    [InlineData("paste", "font-bytes")]
    public Task PendingClipboardIntentRefusesChangedInheritedOrEmbeddedFontContext(string operation, string change) => InWindow("literal", false, async fixture =>
    {
        fixture.SelectToken(); var view = fixture.View; var stamp = view.CaptureClipboardSelectionStamp();
        view.MatchesClipboardSelectionStamp(stamp).Should().BeTrue(); var state = fixture.State;
        var before = ClipboardContextSnapshot(fixture.Document); var caret = view.HeaderFooterShapeCaretInfo;
        var paragraph = fixture.Shape.TextParagraphs[0]; var runs = paragraph.Runs.ToArray();
        var fontIndex = fixture.Document.EmbeddedFonts.FindIndex(font => string.Equals(font.Family, "Carlito", StringComparison.OrdinalIgnoreCase));
        fontIndex.Should().BeGreaterThanOrEqualTo(0); var originalFont = fixture.Document.EmbeddedFonts[fontIndex];
        fixture.Clipboard.Content = new(Text: "LATE_TEXT");
        if (operation == "cut") fixture.Clipboard.HoldWrite(); else fixture.Clipboard.HoldRead();
        var pending = fixture.Start(operation);
        if (operation == "cut")
        {
            fixture.Clipboard.WriteCalls.Should().Be(1); fixture.Clipboard.ReadCalls.Should().Be(0);
            fixture.Clipboard.Written!.GetBytes(FreeWClipboardApplicationWorkflow.NativeDocumentFormat, PlatformClipboardFormatScope.Application).Should().NotBeNullOrEmpty();
        }
        else { fixture.Clipboard.ReadCalls.Should().Be(1); fixture.Clipboard.WriteCalls.Should().Be(0); }
        pending.IsCompleted.Should().BeFalse("the original shell operation must really be suspended at platform clipboard I/O before context drift");
        var copiedBytes = fixture.Clipboard.Written?.GetBytes(FreeWClipboardApplicationWorkflow.NativeDocumentFormat, PlatformClipboardFormatScope.Application);
        var copiedHash = FontBytesHash(copiedBytes);
        // Deliberately raw, fixture-owned mutations: unchanged bus state/generation is an
        // adversarial precondition, not a clean-file certificate for unreported model writes.
        switch (change)
        {
            case "theme":
                fixture.Document.Theme = fixture.Document.Theme with
                { BodyFont = fixture.Document.Theme.BodyFont == "Times New Roman" ? "Arial" : "Times New Roman" }; break;
            case "script-fonts":
                var scripts = fixture.Document.ThemeScriptFonts ?? new ThemeScriptFonts();
                fixture.Document.ThemeScriptFonts = scripts with { MinorEastAsia = scripts.MinorEastAsia == "Arial" ? "Times New Roman" : "Arial" }; break;
            case "default-run-flag": fixture.Document.UseWordApplicationDefaultRunFormatting = !fixture.Document.UseWordApplicationDefaultRunFormatting; break;
            case "default-paragraph-flag": fixture.Document.UseWordApplicationDefaultLineSpacing = !fixture.Document.UseWordApplicationDefaultLineSpacing; break;
            case "font-owner":
                fixture.Document.EmbeddedFonts[fontIndex] = originalFont with { };
                fixture.Document.EmbeddedFonts[fontIndex].Should().NotBeSameAs(originalFont);
                FontBytesHash(fixture.Document.EmbeddedFonts[fontIndex].Regular).Should().Be(FontBytesHash(originalFont.Regular)); break;
            case "font-bytes":
                originalFont.Regular.Should().NotBeNull(); var bytes = originalFont.Regular!;
                var originalHash = FontBytesHash(bytes); AdvanceSfntRevision(bytes);
                fixture.Document.EmbeddedFonts[fontIndex].Should().BeSameAs(originalFont); originalFont.Regular.Should().BeSameAs(bytes);
                FontBytesHash(bytes).Should().NotBe(originalHash); break;
            default: throw new ArgumentOutOfRangeException(nameof(change));
        }
        var afterDrift = ClipboardContextSnapshot(fixture.Document); var fontOwnersAfterDrift = fixture.Document.EmbeddedFonts.ToArray();
        if (change != "font-owner") afterDrift.Should().NotBe(before, "this case must actually change its captured context data");
        fixture.State.Should().Be(state); paragraph.Runs.SequenceEqual(runs, ReferenceEqualityComparer.Instance).Should().BeTrue(); view.SelectedText.Should().Be("TARGET");
        var matchedAfterDrift = view.MatchesClipboardSelectionStamp(stamp);
        if (operation == "cut") fixture.Clipboard.CompleteWrite(PlatformClipboardWriteResult.Success()); else fixture.Clipboard.CompleteRead();
        await pending;
        fixture.Shape.TextParagraphs[0].Should().BeSameAs(paragraph);
        paragraph.PlainText.Should().Be("TARGETtail", "a completed old clipboard intent cannot edit text after its source context changed; stamp matched after drift: {0}", matchedAfterDrift);
        paragraph.Runs.SequenceEqual(runs, ReferenceEqualityComparer.Instance).Should().BeTrue(); fixture.AssertBodyUnchanged(); view.SelectedText.Should().Be("TARGET"); view.HeaderFooterShapeCaretInfo.Should().Be(caret);
        SameClipboardContext(afterDrift, fixture.Document);
        fixture.Document.EmbeddedFonts.SequenceEqual(fontOwnersAfterDrift, ReferenceEqualityComparer.Instance).Should().BeTrue();
        fixture.State.Should().Be(state); fixture.AssertNoTransitions();
        matchedAfterDrift.Should().BeFalse("HF clipboard source currency includes theme/default flags and exact embedded font source/programs");
        if (operation == "cut") FontBytesHash(fixture.Clipboard.Written!.GetBytes(FreeWClipboardApplicationWorkflow.NativeDocumentFormat, PlatformClipboardFormatScope.Application)).Should().Be(copiedHash);
    });

    [Theory]
    [InlineData("cut")]
    [InlineData("paste")]
    public Task UnchangedHeldClipboardContextStillAppliesExactlyOneSourceGesture(string operation) => InWindow("literal", false, async fixture =>
    {
        fixture.SelectToken(); var stamp = fixture.View.CaptureClipboardSelectionStamp(); var before = ClipboardContextSnapshot(fixture.Document); var state = fixture.State;
        fixture.Clipboard.Content = new(Text: "LATE_TEXT"); if (operation == "cut") fixture.Clipboard.HoldWrite(); else fixture.Clipboard.HoldRead();
        var pending = fixture.Start(operation);
        if (operation == "cut") fixture.Clipboard.WriteCalls.Should().Be(1); else fixture.Clipboard.ReadCalls.Should().Be(1);
        pending.IsCompleted.Should().BeFalse(); fixture.View.MatchesClipboardSelectionStamp(stamp).Should().BeTrue();
        SameClipboardContext(before, fixture.Document); fixture.AssertNoTransitions();
        if (operation == "cut") fixture.Clipboard.CompleteWrite(PlatformClipboardWriteResult.Success()); else fixture.Clipboard.CompleteRead();
        await pending;
        fixture.Shape.TextParagraphs[0].PlainText.Should().Be(operation == "cut" ? "tail" : "LATE_TEXTtail"); fixture.AssertBodyUnchanged();
        var accepted = ClipboardContextSnapshot(fixture.Document); var acceptedState = fixture.State;
        acceptedState.Identity.Should().NotBe(state.Identity); fixture.Receipts.Should().ContainSingle();
        fixture.View.Undo(); SameClipboardContext(before, fixture.Document); fixture.State.Identity.Should().Be(state.Identity); fixture.View.SelectedText.Should().Be("TARGET");
        fixture.View.Redo(); SameClipboardContext(accepted, fixture.Document); fixture.State.Identity.Should().Be(acceptedState.Identity);
        if (operation == "cut") fixture.Clipboard.WriteCalls.Should().Be(1); else fixture.Clipboard.ReadCalls.Should().Be(1);
    });

    [Theory]
    [InlineData("copy", KeyModifiers.Control, false)]
    [InlineData("cut", KeyModifiers.Control, false)]
    [InlineData("paste", KeyModifiers.Control, false)]
    [InlineData("all", KeyModifiers.Control, false)]
    [InlineData("copy", KeyModifiers.Meta, false)]
    [InlineData("cut", KeyModifiers.Meta, false)]
    [InlineData("paste", KeyModifiers.Meta, false)]
    [InlineData("all", KeyModifiers.Meta, false)]
    [InlineData("copy", KeyModifiers.Meta, true)]
    [InlineData("cut", KeyModifiers.Meta, true)]
    [InlineData("paste", KeyModifiers.Meta, true)]
    [InlineData("all", KeyModifiers.Meta, true)]
    public Task FocusedHfClipboardShortcutRoutesThroughTheRealWindow(string operation, KeyModifiers modifiers, bool readOnly) => InWindow("literal", false, async fixture =>
    {
        fixture.SelectToken(); var view = fixture.View;
        TopLevel.GetTopLevel(view).Should().BeSameAs(fixture.Window); view.IsFocused.Should().BeTrue();
        var invocation = view.CaptureExternalMutationInvocation(); invocation.Should().NotBeNull(); invocation!.IsCanonical.Should().BeTrue();
        invocation.Document.Should().BeSameAs(fixture.Document); invocation.Lease!.IsCurrent.Should().BeTrue();
        if (readOnly) fixture.Document.Protection = new(ProtectionMode.ReadOnly);
        view.IsEditingLocked.Should().Be(readOnly);
        var before = ClipboardContextSnapshot(fixture.Document); var state = fixture.State; var caret = view.HeaderFooterShapeCaretInfo;
        var source = fixture.Shape.TextParagraphs[0].Runs[0]; var committed = new TaskCompletionSource<bool>();
        using var observer = invocation.Session!.ObserveCommittedTransitions(_ => committed.TrySetResult(true), fault => committed.TrySetException(fault.Exception));
        fixture.Clipboard.Content = new(Text: "KEY_PASTE");
        if (operation is "copy" or "cut") fixture.Clipboard.HoldWrite();
        if (operation == "paste") fixture.Clipboard.HoldRead();
        try
        {
            var key = operation switch { "copy" => Key.C, "cut" => Key.X, "paste" => Key.V, "all" => Key.A, _ => throw new ArgumentOutOfRangeException(nameof(operation)) };
            // Raise an actual routed key on the attached, focused native editor. No private shell
            // invocation, physical-key simulation, target injection or direct application command.
            var args = new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = key, KeyModifiers = modifiers };
            view.RaiseEvent(args); Dispatcher.UIThread.RunJobs(); args.Handled.Should().BeTrue();
            if (readOnly && (operation is "cut" or "paste"))
            {
                fixture.Clipboard.ReadCalls.Should().Be(0); fixture.Clipboard.WriteCalls.Should().Be(0);
                SameClipboardContext(before, fixture.Document); fixture.State.Should().Be(state); fixture.AssertNoTransitions();
                view.SelectedText.Should().Be("TARGET"); view.HeaderFooterShapeCaretInfo.Should().Be(caret); fixture.AssertBodyUnchanged();
                return; // A policy-positive refusal, not proof that an asynchronous command started.
            }
            if (operation == "all")
            {
                view.SelectedText.Should().Be("TARGETtail\nSECOND", "the routed Select All must address the active HF textbox, never BODY");
                view.GetSelectionRichSnapshot().Ranges.Select(range => range.Paragraph).Should().Equal(fixture.Shape.TextParagraphs);
                fixture.Clipboard.ReadCalls.Should().Be(0); fixture.Clipboard.WriteCalls.Should().Be(0);
                SameClipboardContext(before, fixture.Document); fixture.State.Should().Be(state); fixture.AssertNoTransitions(); fixture.AssertBodyUnchanged(); return;
            }
            if (operation is "copy" or "cut")
            {
                fixture.Clipboard.WriteCalls.Should().Be(1, "the routed shortcut must start the original shell clipboard write"); fixture.Clipboard.ReadCalls.Should().Be(0);
                var payload = fixture.Clipboard.Written; payload.Should().NotBeNull(); payload!.Text.Should().Be("TARGET");
                var paragraph = Native(payload).Blocks.Cast<Paragraph>().Should().ContainSingle().Which;
                paragraph.PlainText.Should().Be("TARGET"); var copiedRun = paragraph.Runs.Should().ContainSingle().Which;
                copiedRun.Formatting.Should().Be(source.Formatting); copiedRun.StyleId.Should().Be(source.StyleId);
                SameClipboardContext(before, fixture.Document); fixture.State.Should().Be(state); fixture.AssertNoTransitions();
                var nativeHash = FontBytesHash(payload.GetBytes(FreeWClipboardApplicationWorkflow.NativeDocumentFormat, PlatformClipboardFormatScope.Application));
                fixture.Clipboard.CompleteWrite(PlatformClipboardWriteResult.Success());
                if (operation == "cut") await committed.Task.WaitAsync(TimeSpan.FromSeconds(5));
                await DrainRoutedClipboardContinuations();
                fixture.Clipboard.Written.Should().BeSameAs(payload);
                FontBytesHash(payload.GetBytes(FreeWClipboardApplicationWorkflow.NativeDocumentFormat, PlatformClipboardFormatScope.Application)).Should().Be(nativeHash);
                if (operation == "copy")
                {
                    SameClipboardContext(before, fixture.Document); fixture.State.Should().Be(state); fixture.AssertNoTransitions();
                    view.SelectedText.Should().Be("TARGET"); view.HeaderFooterShapeCaretInfo.Should().Be(caret); fixture.AssertBodyUnchanged(); return;
                }
            }
            else
            {
                fixture.Clipboard.ReadCalls.Should().Be(1, "the routed Paste must start the original shell clipboard read"); fixture.Clipboard.WriteCalls.Should().Be(0);
                SameClipboardContext(before, fixture.Document); fixture.State.Should().Be(state); fixture.AssertNoTransitions();
                fixture.Clipboard.CompleteRead(); await committed.Task.WaitAsync(TimeSpan.FromSeconds(5)); await DrainRoutedClipboardContinuations();
            }
            fixture.Shape.TextParagraphs[0].PlainText.Should().Be(operation == "cut" ? "tail" : "KEY_PASTEtail");
            fixture.AssertBodyUnchanged(); view.SelectedText.Should().BeEmpty(); view.ShapeTextCaretInfo.Should().BeNull();
            var accepted = ClipboardContextSnapshot(fixture.Document); var acceptedState = fixture.State;
            acceptedState.Identity.Should().NotBe(state.Identity); fixture.Receipts.Should().ContainSingle();
            view.Undo(); SameClipboardContext(before, fixture.Document); fixture.State.Identity.Should().Be(state.Identity);
            view.SelectedText.Should().Be("TARGET"); view.HeaderFooterShapeCaretInfo.Should().Be(caret);
            view.Redo(); SameClipboardContext(accepted, fixture.Document); fixture.State.Identity.Should().Be(acceptedState.Identity); fixture.AssertBodyUnchanged();
        }
        finally
        {
            // RunUiTask's private observer has no public Task handle. Observe actual I/O and, for
            // mutations, the canonical receipt above; settle the SAME held I/O and drain its UI work
            // before the existing fixture closes/disposes the canonical window and autosave owner.
            fixture.Clipboard.RefuseOutstanding(); await DrainRoutedClipboardContinuations();
        }
    });

    [Theory]
    [InlineData(KeyModifiers.Control | KeyModifiers.Shift, false, true)]
    [InlineData(KeyModifiers.Meta | KeyModifiers.Shift, false, true)]
    [InlineData(KeyModifiers.Meta | KeyModifiers.Shift, true, true)]
    [InlineData(KeyModifiers.Control | KeyModifiers.Alt, false, false)]
    public Task ModifiedHfPasteShortcutPreservesItsExactCatalogMeaning(KeyModifiers modifiers, bool readOnly, bool textOnly) => InWindow("literal", false, async fixture =>
    {
        fixture.SelectToken(); var view = fixture.View;
        TopLevel.GetTopLevel(view).Should().BeSameAs(fixture.Window); view.IsFocused.Should().BeTrue();
        var invocation = view.CaptureExternalMutationInvocation(); invocation.Should().NotBeNull(); invocation!.IsCanonical.Should().BeTrue();
        invocation.Document.Should().BeSameAs(fixture.Document); invocation.Lease!.IsCurrent.Should().BeTrue();
        var normalized = Free.Shared.Shell.Avalonia.AvaloniaKeyModifiersMapper.FromAvalonia(modifiers, Free.Shared.Shell.KeyModifierMetaPolicy.AsControl);
        FreeWKeyboardCommand? expected = textOnly ? FreeWKeyboardCommand.PasteTextOnly : null;
        FreeWKeyboardShortcutCatalog.Resolve(FreeWKeyboardKey.V, normalized).Should().Be(expected,
            "Shift+command V is text-only; Alt+Control V has no current portable shortcut mapping");
        if (readOnly) fixture.Document.Protection = new(ProtectionMode.ReadOnly);
        view.IsEditingLocked.Should().Be(readOnly);
        const string plain = "TEXT_ONLY_KEYS"; var incoming = Incoming();
        fixture.Document.Styles.Should().NotContainKey("PastedCharacter");
        fixture.Clipboard.Content = FreeWClipboardApplicationWorkflow.CreateWriteContent(plain, incoming, incoming)!;
        Native(fixture.Clipboard.Content).Blocks.Cast<Paragraph>().Single().PlainText.Should().Be("RICH");
        fixture.Clipboard.Content.Text.Should().Be(plain); // Both actual formats are present and intentionally different.
        var before = ClipboardContextSnapshot(fixture.Document); var state = fixture.State; var caret = view.HeaderFooterShapeCaretInfo;
        var originalRun = fixture.Shape.TextParagraphs[0].Runs[0]; var originalFormatting = originalRun.Formatting;
        var originalStyle = originalRun.StyleId; var originalHyperlink = originalRun.HyperlinkUrl; var committed = new TaskCompletionSource<bool>();
        using var observer = invocation.Session!.ObserveCommittedTransitions(_ => committed.TrySetResult(true), fault => committed.TrySetException(fault.Exception));
        fixture.Clipboard.HoldRead();
        try
        {
            var args = new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.V, KeyModifiers = modifiers };
            view.RaiseEvent(args); Dispatcher.UIThread.RunJobs(); args.Handled.Should().BeTrue();
            fixture.Clipboard.WriteCalls.Should().Be(0);
            if (readOnly || !textOnly)
            {
                fixture.Clipboard.ReadCalls.Should().Be(0, "a protected write or unmapped chord must not become ordinary/rich Paste");
                SameClipboardContext(before, fixture.Document); fixture.State.Should().Be(state); fixture.AssertNoTransitions();
                view.SelectedText.Should().Be("TARGET"); view.HeaderFooterShapeCaretInfo.Should().Be(caret); fixture.AssertBodyUnchanged(); return;
            }
            fixture.Clipboard.ReadCalls.Should().Be(1, "the real supported text-only shell shortcut must reach platform I/O");
            SameClipboardContext(before, fixture.Document); fixture.State.Should().Be(state); fixture.AssertNoTransitions();
            fixture.Clipboard.CompleteRead(); await committed.Task.WaitAsync(TimeSpan.FromSeconds(5)); await DrainRoutedClipboardContinuations();
            var paragraph = fixture.Shape.TextParagraphs[0]; paragraph.PlainText.Should().Be(plain + "tail");
            fixture.Shape.PlainText.Should().NotContain("RICH"); fixture.Document.Styles.Should().NotContainKey("PastedCharacter");
            var offset = 0;
            foreach (var run in paragraph.Runs)
            {
                if (offset < plain.Length && run.Text.Length > 0)
                {
                    run.Formatting.Should().Be(originalFormatting); run.StyleId.Should().Be(originalStyle);
                    run.HyperlinkUrl.Should().Be(originalHyperlink);
                }
                offset += run.Text.Length;
            }
            fixture.AssertBodyUnchanged(); view.SelectedText.Should().BeEmpty(); view.ShapeTextCaretInfo.Should().BeNull();
            var accepted = ClipboardContextSnapshot(fixture.Document); var acceptedState = fixture.State;
            acceptedState.Identity.Should().NotBe(state.Identity); fixture.Receipts.Should().ContainSingle();
            view.Undo(); SameClipboardContext(before, fixture.Document); fixture.State.Identity.Should().Be(state.Identity);
            view.SelectedText.Should().Be("TARGET"); view.HeaderFooterShapeCaretInfo.Should().Be(caret);
            view.Redo(); SameClipboardContext(accepted, fixture.Document); fixture.State.Identity.Should().Be(acceptedState.Identity); fixture.AssertBodyUnchanged();
        }
        finally { fixture.Clipboard.RefuseOutstanding(); await DrainRoutedClipboardContinuations(); }
    });

    private static async Task DrainRoutedClipboardContinuations()
    {
        var drained = new TaskCompletionSource<bool>();
        Dispatcher.UIThread.Post(() => drained.TrySetResult(true), DispatcherPriority.Background);
        Dispatcher.UIThread.RunJobs(); await drained.Task.WaitAsync(TimeSpan.FromSeconds(5)); Dispatcher.UIThread.RunJobs();
    }

    private static string ClipboardContextSnapshot(TextDocument document) => JsonSerializer.Serialize(new
    {
        source = Snapshot(document), document.DefaultRun, document.DefaultParagraph, document.Theme, document.ThemeScriptFonts,
        document.UseWordApplicationDefaultRunFormatting, document.UseWordApplicationDefaultLineSpacing,
        fonts = document.EmbeddedFonts.Select(font => new { font.Family, regular = FontBytesHash(font.Regular), bold = FontBytesHash(font.Bold), italic = FontBytesHash(font.Italic), boldItalic = FontBytesHash(font.BoldItalic) }).ToArray()
    });
    private static string? FontBytesHash(byte[]? bytes) => bytes is null ? null : Convert.ToHexString(SHA256.HashData(bytes));
    private static void SameClipboardContext(string expected, TextDocument document)
    {
        var actual = ClipboardContextSnapshot(document); (actual == expected).Should().BeTrue("the full fixture source and clipboard context must remain exact; expected SHA {0}, actual SHA {1}",
            FontBytesHash(System.Text.Encoding.UTF8.GetBytes(expected)), FontBytesHash(System.Text.Encoding.UTF8.GetBytes(actual)));
    }
    private static void AdvanceSfntRevision(byte[] bytes)
    {
        // Modify only this document's owned valid SFNT metadata. DocumentEmbeddedFontScope
        // already cloned the programs on attachment; no installed/shared font cache is changed.
        bytes.Length.Should().BeGreaterThan(12); var tableCount = bytes[4] * 256 + bytes[5];
        bytes.Length.Should().BeGreaterThan(12 + tableCount * 16); var headRecord = -1;
        for (var index = 0; index < tableCount; index++)
        {
            var record = 12 + index * 16;
            if (bytes[record] == 'h' && bytes[record + 1] == 'e' && bytes[record + 2] == 'a' && bytes[record + 3] == 'd') { headRecord = record; break; }
        }
        headRecord.Should().BeGreaterThanOrEqualTo(12); var head = checked((int)SfntWord(bytes, headRecord + 8)); var length = checked((int)SfntWord(bytes, headRecord + 12));
        length.Should().BeGreaterThanOrEqualTo(12); (head + length).Should().BeLessThanOrEqualTo(bytes.Length);
        WriteSfntWord(bytes, head + 4, unchecked(SfntWord(bytes, head + 4) + 1)); WriteSfntWord(bytes, head + 8, 0);
        WriteSfntWord(bytes, headRecord + 4, SfntChecksum(bytes, head, length));
        WriteSfntWord(bytes, head + 8, unchecked(0xB1B0AFBAu - SfntChecksum(bytes, 0, bytes.Length)));
        SfntChecksum(bytes, 0, bytes.Length).Should().Be(0xB1B0AFBAu);
    }
    private static uint SfntWord(byte[] bytes, int offset) => (uint)bytes[offset] << 24 | (uint)bytes[offset + 1] << 16 | (uint)bytes[offset + 2] << 8 | bytes[offset + 3];
    private static void WriteSfntWord(byte[] bytes, int offset, uint value)
    { bytes[offset] = (byte)(value >> 24); bytes[offset + 1] = (byte)(value >> 16); bytes[offset + 2] = (byte)(value >> 8); bytes[offset + 3] = (byte)value; }
    private static uint SfntChecksum(byte[] bytes, int start, int length)
    {
        uint sum = 0;
        for (var index = 0; index < length; index += 4)
        {
            uint word = 0; for (var part = 0; part < 4; part++) word = word << 8 | (index + part < length ? bytes[start + index + part] : 0u);
            sum = unchecked(sum + word);
        }
        return sum;
    }

    private sealed class Fixture(MainWindow window, ControlledClipboard clipboard, TestTemporaryDirectory temporary)
    {
        internal MainWindow Window { get; } = window; internal DocumentView View => Window.Editor;
        internal ControlledClipboard Clipboard { get; } = clipboard; internal TestTemporaryDirectory Temporary { get; } = temporary;
        internal TextDocument Document { get; } = window.Editor.Document;
        internal Shape Shape { get; } = window.Editor.HeaderFooterShapeRenderInstances.Single().SourceTarget.Shape;
        internal List<Task> Operations { get; } = []; internal List<DocumentCommittedTransition> Receipts { get; } = [];
        internal int Changed { get; set; } internal string InitialBody { get; } = Body(window.Editor.Document);
        internal DocumentCommittedStateSnapshot State => View.CaptureExternalMutationInvocation()!.State;
        internal void Place(int offset)
        {
            Layout(Window); var instance = View.HeaderFooterShapeRenderInstances.Single(item => ReferenceEquals(item.SourceTarget.Shape, Shape));
            View.PlaceCaretInHeaderFooterShape(instance.SourceTarget, instance.PhysicalPageIndex, 0, offset).Should().BeTrue(); View.Focus().Should().BeTrue(); Layout(Window);
            var invocation = View.CaptureExternalMutationInvocation(); invocation.Should().NotBeNull(); invocation!.IsCanonical.Should().BeTrue();
            invocation.Document.Should().BeSameAs(Document); invocation.Session.Should().NotBeNull(); invocation.Lease!.IsCurrent.Should().BeTrue();
            View.HeaderFooterShapeCaretInfo!.Value.SourceTarget.Shape.Should().BeSameAs(Shape); View.ShapeTextCaretInfo.Should().BeNull();
        }
        internal void SelectToken()
        {
            Place(0); for (var index = 0; index < 6; index++) Press(View, Key.Right, KeyModifiers.Shift);
            View.SelectedText.Should().Be("TARGET"); var range = View.GetSelectionRichSnapshot().Ranges.Should().ContainSingle().Which;
            range.Paragraph.Should().BeSameAs(Shape.TextParagraphs[0]); range.StartOffset.Should().Be(0); range.EndOffset.Should().Be(6);
        }
        internal void SelectAllByKeys()
        {
            Place(0); var length = Shape.TextParagraphs.Sum(paragraph => paragraph.PlainText.Length) + Shape.TextParagraphs.Count - 1;
            for (var index = 0; index < length; index++) Press(View, Key.Right, KeyModifiers.Shift);
            var ranges = View.GetSelectionRichSnapshot().Ranges; ranges.Select(range => range.Paragraph).Should().Equal(Shape.TextParagraphs);
        }
        internal Task Start(string operation)
        {
            var name = operation switch { "copy" => "CopyAsync", "cut" => "CutAsync", "paste" => "PasteAsync", "plain" => "PastePlainTextAsync", "merge" => "PasteMergeFormattingAsync", _ => throw new ArgumentOutOfRangeException(nameof(operation)) };
            var types = operation == "copy" ? new[] { typeof(DocumentView), typeof(bool) } : Type.EmptyTypes;
            var method = typeof(MainWindow).GetMethod(name, BindingFlags.Instance | BindingFlags.NonPublic, null, types, null)!;
            var task = (Task)method.Invoke(Window, operation == "copy" ? new object?[] { null, false } : null)!; Operations.Add(task); return task;
        }
        internal void AssertBodyUnchanged() => Body(Document).Should().Be(InitialBody);
        internal void AssertNoTransitions() { Changed.Should().Be(0); Receipts.Should().BeEmpty(); }
    }

    private static TextDocument CreateDocument(string kind, bool grouped)
    {
        var document = DocumentEmbeddedFontTests.Document(); document.Blocks.Clear(); document.Properties.Clear();
        document.Blocks.Add(Text("BODY_SENTINEL")); document.Blocks.Add(Text("AWAY_BODY"));
        document.Styles["CopyCharacter"] = new DocumentStyle { Id = "CopyCharacter", Name = "Copy character", Type = StyleType.Character, Run = DocumentEmbeddedFontTests.Formatting() with { Bold = true } };
        var shape = new Shape(ShapeKind.TextBox, 380, 210, "#A7D96D")
        { Placement = new FloatingPlacement { Wrapping = ImageWrapping.InFront, HorizontalOffsetPt = 15, VerticalOffsetPt = 20 } };
        if (kind == "metadata")
        {
            var first = Text("ALPHA"); first.Formatting = first.Formatting with { Alignment = FreeW.Core.Model.TextAlignment.Center };
            first.ParagraphFormatRevision = new(ParagraphFormatting.Default with { Alignment = FreeW.Core.Model.TextAlignment.Left }, "Source reviewer", SourceDate)
            { PreviousStyle = new("Normal") };
            first.MarkFormatting = DocumentEmbeddedFontTests.Formatting() with { Bold = true, ColorHex = "#4188AF" };
            first.MarkRevision = RevisionKind.Inserted; first.MarkRevisionAuthor = "Source reviewer"; first.MarkRevisionDateXml = SourceDate;
            first.Runs[0].StyleId = "CopyCharacter"; first.Runs[0].HyperlinkUrl = "https://example.invalid/fixture"; first.Runs[0].HyperlinkTooltip = "Source link";
            first.Runs[0].Revision = RevisionKind.Inserted; first.Runs[0].RevisionAuthor = "Source reviewer"; first.Runs[0].RevisionDateXml = SourceDate;
            shape.TextParagraphs.Add(first); shape.TextParagraphs.Add(Text("BETA"));
        }
        else if (kind == "empty-marks")
        {
            shape.TextParagraphs.Add(new Paragraph { StyleId = "Normal", MarkFormatting = DocumentEmbeddedFontTests.Formatting() with { Italic = true },
                MarkRevision = RevisionKind.Inserted, MarkRevisionAuthor = "Source reviewer", MarkRevisionDateXml = SourceDate });
            shape.TextParagraphs.Add(new Paragraph { StyleId = "Normal", MarkFormatting = DocumentEmbeddedFontTests.Formatting() });
        }
        else if (kind == "field")
        {
            var paragraph = Text("PAGE_CACHE"); paragraph.Runs[0].FieldKind = RunFieldKind.PageNumber; paragraph.Runs[0].FieldLocked = true; shape.TextParagraphs.Add(paragraph);
        }
        else { shape.TextParagraphs.Add(Text("TARGETtail")); shape.TextParagraphs.Add(Text("SECOND")); }
        var anchor = Text("HF_ANCHOR");
        if (grouped)
        {
            var group = new ModelGroup { WidthPt = 420, HeightPt = 250, Placement = shape.Placement };
            group.Children.Add(shape); group.ChildOffsets.Add((5, 5)); anchor.Runs.Add(ModelRun.FromDrawingGroup(group));
        }
        else anchor.Runs.Add(ModelRun.FromShape(shape));
        document.FinalSectionHeadersFooters.Header = new HeaderFooter { Paragraphs = { anchor } }; return document;
    }
    private static TextDocument Incoming()
    {
        var document = DocumentEmbeddedFontTests.Document(); document.Blocks.Clear(); document.Properties.Clear();
        document.Styles["PastedCharacter"] = new DocumentStyle { Id = "PastedCharacter", Name = "Pasted character", Type = StyleType.Character, Run = DocumentEmbeddedFontTests.Formatting() with { Bold = true } };
        var paragraph = Text("RICH"); paragraph.Runs[0].Formatting = paragraph.Runs[0].Formatting with { Bold = true, Italic = true, ColorHex = "#702080" };
        paragraph.Runs[0].StyleId = "PastedCharacter"; paragraph.Runs[0].HyperlinkUrl = "https://example.invalid/pasted";
        paragraph.Runs[0].HyperlinkTooltip = "Pasted link"; document.Blocks.Add(paragraph); return document;
    }
    private static Paragraph Text(string value) => new() { StyleId = "Normal", Runs = { new ModelRun(value, DocumentEmbeddedFontTests.Formatting()) } };
    private static TextDocument Native(PlatformClipboardContent content)
    {
        var bytes = content.GetBytes(FreeWClipboardApplicationWorkflow.NativeDocumentFormat, PlatformClipboardFormatScope.Application);
        bytes.Should().NotBeNullOrEmpty("a faithful native fragment is a capability requirement, not a text-only successful Copy");
        using var stream = new MemoryStream(bytes!, writable: false); return DocxReader.Read(stream);
    }
    private static void AssertParagraphMetadata(Paragraph actual, Paragraph source)
    {
        actual.StyleId.Should().Be(source.StyleId); actual.Formatting.Should().BeEquivalentTo(source.Formatting);
        actual.ParagraphFormatRevision.Should().BeEquivalentTo(source.ParagraphFormatRevision);
        actual.MarkFormatting.Should().Be(source.MarkFormatting); actual.MarkRevision.Should().Be(source.MarkRevision);
        actual.MarkRevisionAuthor.Should().Be(source.MarkRevisionAuthor); actual.MarkRevisionDateXml.Should().Be(source.MarkRevisionDateXml);
    }
    private static void AssertRuns(Paragraph actual, Paragraph source) => JsonSerializer.Serialize(actual.Runs).Should().Be(JsonSerializer.Serialize(source.Runs));
    private static string Body(TextDocument document) => JsonSerializer.Serialize(document.Blocks.Cast<object>().ToArray());
    private static string Snapshot(TextDocument document) => JsonSerializer.Serialize(new { blocks = document.Blocks.Cast<object>().ToArray(), document.FinalSectionHeadersFooters,
        document.Styles, document.Comments, document.Footnotes, document.Endnotes, document.Properties, document.Protection, document.MarkedAsFinal });
    private static void SamePayload(string expected, TextDocument document)
    {
        var actual = Snapshot(document); (actual == expected).Should().BeTrue("complete source snapshot equality; expected SHA {0}, actual SHA {1}",
            Convert.ToHexString(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(expected))), Convert.ToHexString(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(actual))));
    }
    private static T Field<T>(object source, string name) => (T)source.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(source)!;
    private static void Press(DocumentView view, Key key, KeyModifiers modifiers = KeyModifiers.None)
    { var args = new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = key, KeyModifiers = modifiers }; view.RaiseEvent(args); args.Handled.Should().BeTrue(); Dispatcher.UIThread.RunJobs(); }
    private static void Layout(MainWindow window) { Dispatcher.UIThread.RunJobs(); window.UpdateLayout(); Dispatcher.UIThread.RunJobs(); }

    private sealed class ControlledClipboard : IPlatformClipboard
    {
        private TaskCompletionSource<PlatformClipboardReadResult<PlatformClipboardContent>>? _read;
        private TaskCompletionSource<PlatformClipboardWriteResult>? _write;
        internal PlatformClipboardContent Content { get; set; } = new(Text: "CLIPBOARD_SENTINEL");
        internal PlatformClipboardContent? Written { get; private set; } internal int ReadCalls { get; private set; } internal int WriteCalls { get; private set; }
        internal void HoldRead() => _read = new(); internal void HoldWrite() => _write = new();
        internal void CompleteRead() => _read!.TrySetResult(PlatformClipboardReadResult<PlatformClipboardContent>.Success(Content)).Should().BeTrue();
        internal void CompleteWrite(PlatformClipboardWriteResult result) => _write!.TrySetResult(result).Should().BeTrue();
        internal void RefuseOutstanding()
        { _read?.TrySetResult(PlatformClipboardReadResult<PlatformClipboardContent>.Failed("fixture cleanup")); _write?.TrySetResult(PlatformClipboardWriteResult.Failed("fixture cleanup")); }
        public ValueTask<PlatformClipboardReadResult<PlatformClipboardContent>> ReadAsync(PlatformClipboardReadRequest request, CancellationToken cancellationToken = default)
        { ReadCalls++; return _read is null ? ValueTask.FromResult(PlatformClipboardReadResult<PlatformClipboardContent>.Success(Content)) : new(_read.Task); }
        public ValueTask<PlatformClipboardWriteResult> WriteAsync(PlatformClipboardContent content, CancellationToken cancellationToken = default)
        { Written = Content = content; WriteCalls++; return _write is null ? ValueTask.FromResult(PlatformClipboardWriteResult.Success()) : new(_write.Task); }
        public ValueTask<PlatformClipboardWriteResult> ClearAsync(CancellationToken cancellationToken = default) => ValueTask.FromResult(PlatformClipboardWriteResult.Success());
    }

    private static Task InWindow(string kind, bool grouped, Func<Fixture, Task> action) => Session.Dispatch<bool>(async () =>
    {
        using var temporary = new TestTemporaryDirectory(nameof(HeaderFooterShapeClipboardTests));
        var path = Path.Combine(temporary.Path, "source.docx"); DocxWriter.Write(CreateDocument(kind, grouped), path);
        var application = global::Avalonia.Application.Current!; var theme = new FluentTheme(); application.Styles.Add(theme);
        var clipboard = new ControlledClipboard(); var autosaves = new List<FreeWAutosaveSession>();
        var store = new AutosaveSnapshotStore(Path.Combine(temporary.Path, "recovery")); MainWindow? window = null; Fixture? fixture = null;
        IDisposable? observer = null; Exception? primary = null; var cleanup = new List<Exception>();
        var normalStyles = application.Styles.Where(style => !ReferenceEquals(style, theme)).ToArray();
        try
        {
            window = new MainWindow([path], new FreeWOptions(), new InMemoryApplicationOptionsStore<FreeWOptions>(), platformClipboard: clipboard,
                promptSaveChangesAsync: _ => Task.FromResult(SaveChangesPrompt.DontSave), suppressStartupRecoveryOffer: true,
                loadDocumentRecentFilesStore: () => RecentFilesStore.Load(Path.Combine(temporary.Path, "recent.json")),
                createAutosaveSession: ports => { var session = new FreeWAutosaveSession(ports, store, "hf-clipboard-" + Guid.NewGuid().ToString("N")); autosaves.Add(session); return session; })
            { Width = 1600, Height = 1100 };
            window.Show(); Layout(window); normalStyles = application.Styles.Where(style => !ReferenceEquals(style, theme)).ToArray();
            var currentFixture = new Fixture(window, clipboard, temporary); fixture = currentFixture;
            currentFixture.Document.Properties.Author.Should().BeNullOrEmpty();
            var invocation = window.Editor.CaptureExternalMutationInvocation(); invocation.Should().NotBeNull(); invocation!.IsCanonical.Should().BeTrue();
            invocation.Document.Should().BeSameAs(currentFixture.Document); invocation.Session.Should().NotBeNull(); var owner = invocation.Session!;
            owner.Document.Should().BeSameAs(currentFixture.Document);
            window.Editor.FindNext("AWAY_BODY").Should().BeTrue(); Press(window.Editor, Key.Left); window.Editor.Focus().Should().BeTrue(); Layout(window);
            owner.Changed += () => currentFixture.Changed++;
            observer = owner.ObserveCommittedTransitions(currentFixture.Receipts.Add, fault => throw fault.Exception);
            await action(currentFixture);
        }
        catch (Exception error) { primary = error; }
        finally
        {
            clipboard.RefuseOutstanding();
            if (fixture is not null) foreach (var operation in fixture.Operations) try { await operation; } catch (Exception error) { cleanup.Add(error); }
            try { observer?.Dispose(); } catch (Exception error) { cleanup.Add(error); }
            if (window is not null)
            {
                foreach (var child in window.OwnedWindows.ToArray()) try { child.Close(); } catch (Exception error) { cleanup.Add(error); }
                try { window.Close(); var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(5); while (window.IsVisible && DateTime.UtcNow < deadline) { Layout(window); await Task.Delay(5); } window.IsVisible.Should().BeFalse(); }
                catch (Exception error) { cleanup.Add(error); }
            }
            foreach (var session in autosaves) try { session.Dispose(); } catch (Exception error) { cleanup.Add(error); }
            try { application.Styles.Remove(theme).Should().BeTrue(); application.Styles.Should().Equal(normalStyles); } catch (Exception error) { cleanup.Add(error); }
        }
        if (primary is not null && cleanup.Count > 0) throw new AggregateException(new[] { primary }.Concat(cleanup));
        if (primary is not null) ExceptionDispatchInfo.Capture(primary).Throw();
        if (cleanup.Count > 0) throw new AggregateException(cleanup); return true;
    }, CancellationToken.None);
}
