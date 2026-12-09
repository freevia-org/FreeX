using System.Text.Json;
using Avalonia;
using Avalonia.Input;
using Avalonia.Input.TextInput;
using FreeW.App.Presentation.DocumentView;
using FreeW.App.Presentation.Editing;
using FreeW.Core.IO;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Rendering.Tests;

// Reuses the unchanged ordinary Skia/canonical-file fixture. Query authority is
// independent of optional composition and legacy marked-text admission.
public sealed partial class BodyPreeditLifecycleBoundaryTests
{
    [Theory]
    [InlineData("inherited-small")]
    [InlineData("direct-off")]
    [InlineData("underline")]
    [InlineData("plain")]
    public Task StyledLiteralBaseClientPreservesOrdinarySourceAndWithholdsMarkedAuthority(string kind) => Run(() =>
    {
        var reference = StyledDirectReference(kind);
        using var fixture = StyledFixture(kind);
        var paragraph = fixture.Document.Paragraphs.Single();
        var originalRuns = paragraph.Runs.ToArray();
        var source = Snapshot(fixture.Document); var catalog = StyledCatalog(fixture.Document);
        var catalogOwners = fixture.Document.Styles.ToArray();
        var initial = fixture.File.Editing.GetCommittedState();
        var transitions = new List<DocumentCommittedTransition>();
        var faults = new List<DocumentCommittedObserverFault>();
        using var observe = fixture.File.Editing.ObserveCommittedTransitions(transitions.Add, faults.Add);
        StyledSourcePreconditions(fixture, kind);
        StyledExport(fixture.Document, "DROP", kind);
        var beforePaint = Capture(fixture.View);
        fixture.AssertUntouched();

        // First admission assertion: all reference/source/owner controls above are
        // valid before the current rStyle guard can return a null client.
        var client = Client(fixture.View);
        client.SupportsSurroundingText.Should().BeTrue();
        client.SurroundingText.Should().Be("DROPTAIL");
        client.Selection.Should().Be(new TextSelection(0, 4));
        AssertRectangle(client.CursorRectangle, reference.PrefixCaret);
        client.Selection = new TextSelection(4, 8); Layout(fixture.View);
        fixture.View.SelectedText.Should().Be("TAIL");
        client.Selection.Should().Be(new TextSelection(4, 8));
        AssertRectangle(client.CursorRectangle, reference.SuffixCaret);
        client.Selection = new TextSelection(0, 4); Layout(fixture.View);
        fixture.View.SelectedText.Should().Be("DROP");

        if (kind != "plain")
        {
            client.SupportsPreedit.Should().BeFalse("an ordinary query client does not grant legacy marked-text authority");
            (client is ITextCompositionClient).Should().BeFalse("the prepared styled-source composition bound remains closed");
            client.SetPreeditText("DRAFT", 2); Layout(fixture.View);
            AssertPaint(fixture.View, beforePaint);
            fixture.View.SelectedText.Should().Be("DROP");
            client.Selection.Should().Be(new TextSelection(0, 4));
            fixture.AssertUntouched();
        }
        else
        {
            client.SupportsPreedit.Should().BeTrue();
            (client is ITextCompositionClient).Should().BeTrue("the existing plain literal positive must retain its capability");
            fixture.AssertUntouched();
        }

        var input = new TextInputEventArgs { RoutedEvent = InputElement.TextInputEvent, Text = "X" };
        fixture.View.RaiseEvent(input); input.Handled.Should().BeTrue(); Layout(fixture.View);
        paragraph.PlainText.Should().Be("XTAIL");
        fixture.View.SelectedText.Should().BeEmpty();
        fixture.View.Document.Should().BeSameAs(fixture.Document);
        fixture.File.Editing.Document.Should().BeSameAs(fixture.Document);
        fixture.Document.Paragraphs.Single().Should().BeSameAs(paragraph);
        StyledCatalog(fixture.Document).Should().Be(catalog);
        StyledCatalogOwners(fixture.Document, catalogOwners);
        if (kind != "plain")
        {
            for (var offset = 1; offset < 5; offset++)
            {
                var suffix = StyledRunAt(paragraph, offset);
                suffix.StyleId.Should().Be(StyledId(kind));
                suffix.Formatting.Should().BeSameAs(originalRuns[1].Formatting);
            }
        }
        StyledExport(fixture.Document, "X", kind);
        var current = Client(fixture.View);
        current.SurroundingText.Should().Be("XTAIL");
        current.Selection.Should().Be(new TextSelection(1, 1));
        var after = Snapshot(fixture.Document); var accepted = fixture.File.Editing.GetCommittedState();
        transitions.Should().ContainSingle().Which.Kind.Should().Be(DocumentCommittedTransitionKind.HistoryCommit);
        accepted.Identity.Should().NotBe(initial.Identity); faults.Should().BeEmpty();
        fixture.File.IsDirty.Should().BeTrue();
        fixture.View.CanUndo.Should().BeTrue(); fixture.View.CanRedo.Should().BeFalse();
        fixture.View.Undo(); Layout(fixture.View);
        Snapshot(fixture.Document).Should().Be(source); StyledCatalog(fixture.Document).Should().Be(catalog);
        StyledCatalogOwners(fixture.Document, catalogOwners);
        fixture.File.Editing.GetCommittedState().Identity.Should().Be(initial.Identity);
        fixture.View.SelectedText.Should().Be("DROP");
        fixture.File.IsDirty.Should().BeFalse();
        StyledExport(fixture.Document, "DROP", kind);
        fixture.View.Redo(); Layout(fixture.View);
        Snapshot(fixture.Document).Should().Be(after); StyledCatalog(fixture.Document).Should().Be(catalog);
        StyledCatalogOwners(fixture.Document, catalogOwners);
        fixture.File.Editing.GetCommittedState().Identity.Should().Be(accepted.Identity);
        fixture.View.SelectedText.Should().BeEmpty(); StyledExport(fixture.Document, "X", kind);
        transitions.Select(value => value.Kind).Should().Equal(DocumentCommittedTransitionKind.HistoryCommit,
            DocumentCommittedTransitionKind.Undo, DocumentCommittedTransitionKind.Redo);
        faults.Should().BeEmpty();
    });

    [Fact]
    public Task StyledOrdinaryClientCannotRetargetSelectionOrPreeditAfterSameDocumentOwnerReplacement() => Run(() =>
    {
        _ = StyledDirectReference("inherited-small");
        using var fixture = StyledFixture("inherited-small");
        StyledSourcePreconditions(fixture, "inherited-small");
        StyledExport(fixture.Document, "DROP", "inherited-small");
        var old = Client(fixture.View);
        old.SupportsPreedit.Should().BeFalse(); (old is ITextCompositionClient).Should().BeFalse();
        using var replacement = new OpenDocumentEditingSession(fixture.Document);
        var state = replacement.GetCommittedState(); var transitions = new List<DocumentCommittedTransition>();
        var faults = new List<DocumentCommittedObserverFault>();
        using var observe = replacement.ObserveCommittedTransitions(transitions.Add, faults.Add);
        fixture.View.AttachDocument(replacement); Layout(fixture.View); fixture.View.Focus().Should().BeTrue();
        fixture.View.FindNext("TAIL").Should().BeTrue(); fixture.View.SelectedText.Should().Be("TAIL");
        var current = Client(fixture.View); current.Should().NotBeSameAs(old);
        var selection = current.Selection; var caret = current.CursorRectangle; var paint = Capture(fixture.View);
        old.Selection = new TextSelection(0, 4); old.SetPreeditText("LATE", 2); Layout(fixture.View);
        fixture.View.SelectedText.Should().Be("TAIL"); current.Selection.Should().Be(selection);
        AssertRectangle(current.CursorRectangle, caret); AssertPaint(fixture.View, paint);
        replacement.GetCommittedState().Should().Be(state); transitions.Should().BeEmpty(); faults.Should().BeEmpty();
        fixture.AssertUntouched(); StyledExport(fixture.Document, "DROP", "inherited-small");
    });

    [Theory]
    [InlineData("read-only")]
    [InlineData("final")]
    public Task ProtectedStyledBodyKeepsNativeContextClosedAndConsumesOrdinaryInput(string policy) => Run(() =>
    {
        _ = StyledDirectReference("inherited-small");
        using var fixture = StyledFixture("inherited-small", policy: policy);
        StyledSourcePreconditions(fixture, "inherited-small");
        StyledExport(fixture.Document, "DROP", "inherited-small");
        var paint = Capture(fixture.View);
        fixture.View.IsEditingLocked.Should().BeTrue(); Request(fixture.View).Client.Should().BeNull();
        var input = new TextInputEventArgs { RoutedEvent = InputElement.TextInputEvent, Text = "DENIED" };
        fixture.View.RaiseEvent(input); input.Handled.Should().BeTrue(); Layout(fixture.View);
        AssertPaint(fixture.View, paint); fixture.View.SelectedText.Should().Be("DROP");
        fixture.AssertUntouched(); StyledExport(fixture.Document, "DROP", "inherited-small");
    });

    private sealed record StyledReference(Rect PrefixCaret, Rect SuffixCaret);

    private static StyledReference StyledDirectReference(string kind)
    {
        // Independently authored direct typography matches each role, including
        // underline and direct-off. No SmallCaps glyph/metric oracle is imposed.
        using var reference = StyledFixture(kind, directReference: true);
        var client = Client(reference.View); client.SurroundingText.Should().Be("DROPTAIL");
        var prefix = client.CursorRectangle;
        client.Selection = new TextSelection(4, 8); Layout(reference.View);
        reference.View.SelectedText.Should().Be("TAIL"); var suffix = client.CursorRectangle;
        foreach (var rect in new[] { prefix, suffix })
        {
            double.IsFinite(rect.X).Should().BeTrue(); double.IsFinite(rect.Y).Should().BeTrue();
            rect.Width.Should().BeGreaterThan(0); rect.Height.Should().BeGreaterThan(0);
        }
        reference.AssertUntouched(); return new(prefix, suffix);
    }

    private static Fixture StyledFixture(string kind, bool directReference = false, string? policy = null) =>
        new(text: "DROPTAIL", selection: "DROP", configure: document =>
        {
            var raw = DocumentEmbeddedFontTests.Formatting() with
            {
                LanguageTag = "en-US", ColorHex = "#602B80",
                ExplicitlyOff = kind == "direct-off" ? RunToggleOverrides.SmallCaps : RunToggleOverrides.None,
            };
            document.DefaultRun = raw;
            document.Styles["Normal"] = new DocumentStyle { Id = "Normal", Name = "Normal", IsDefault = true, Run = raw };
            document.Styles["CaseSmall"] = new DocumentStyle
                { Id = "CaseSmall", Name = "Case Small", Type = StyleType.Character, Run = new() { SmallCaps = true } };
            document.Styles["CaseUnderline"] = new DocumentStyle
                { Id = "CaseUnderline", Name = "Case Underline", Type = StyleType.Character, Run = new() { Underline = true } };
            var paragraph = document.Paragraphs.Single(); paragraph.Runs.Clear();
            paragraph.Runs.Add(new FreeW.Core.Model.Run("DROP", raw));
            var suffix = directReference ? kind switch
            {
                "inherited-small" => raw with { SmallCaps = true },
                "underline" => raw with { Underline = true },
                _ => raw,
            } : raw;
            paragraph.Runs.Add(new FreeW.Core.Model.Run("TAIL", suffix)
                { StyleId = directReference ? null : StyledId(kind) });
            if (policy == "read-only") document.Protection = new(ProtectionMode.ReadOnly);
            if (policy == "final") document.MarkedAsFinal = true;
        });

    private static string? StyledId(string kind) => kind switch
        { "inherited-small" or "direct-off" => "CaseSmall", "underline" => "CaseUnderline", "plain" => null,
            _ => throw new ArgumentOutOfRangeException(nameof(kind)) };

    private static void StyledSourcePreconditions(Fixture fixture, string kind)
    {
        var paragraph = fixture.Document.Paragraphs.Single(); paragraph.PlainText.Should().Be("DROPTAIL");
        paragraph.Runs.Should().HaveCount(2); paragraph.Runs[0].StyleId.Should().BeNull();
        paragraph.Runs[1].StyleId.Should().Be(StyledId(kind));
        paragraph.Runs[0].Formatting.Should().BeSameAs(paragraph.Runs[1].Formatting);
        var effective = DocumentRunFormattingResolver.Resolve(fixture.Document, paragraph, paragraph.Runs[1]);
        effective.SmallCaps.Should().Be(kind == "inherited-small");
        effective.Underline.Should().Be(kind == "underline");
        fixture.View.Document.Should().BeSameAs(fixture.Document);
        fixture.File.Editing.Document.Should().BeSameAs(fixture.Document);
        fixture.View.SelectedText.Should().Be("DROP"); fixture.AssertUntouched();
    }

    private static string StyledCatalog(TextDocument document) => JsonSerializer.Serialize(document.Styles);

    private static void StyledCatalogOwners(TextDocument document, KeyValuePair<string, DocumentStyle>[] owners)
    {
        document.Styles.Keys.Should().Equal(owners.Select(pair => pair.Key));
        foreach (var pair in owners) document.Styles[pair.Key].Should().BeSameAs(pair.Value);
    }

    private static FreeW.Core.Model.Run StyledRunAt(Paragraph paragraph, int offset)
    {
        var start = 0;
        foreach (var run in paragraph.Runs)
        { if (offset >= start && offset < start + run.Text.Length) return run; start += run.Text.Length; }
        throw new InvalidOperationException("The expected literal source offset has no run owner.");
    }

    private static void StyledExport(TextDocument document, string prefix, string kind)
    {
        var before = Snapshot(document);
        using var bytes = new MemoryStream(); DocxWriter.Write(document, bytes); bytes.Position = 0;
        var fresh = DocxReader.Read(bytes); var paragraph = fresh.Paragraphs.Should().ContainSingle().Which;
        paragraph.PlainText.Should().Be(prefix + "TAIL");
        var suffix = StyledRunAt(paragraph, prefix.Length); suffix.StyleId.Should().Be(StyledId(kind));
        var source = StyledRunAt(document.Paragraphs.Single(), prefix.Length);
        suffix.Formatting.FontFamily.Should().Be(source.Formatting.FontFamily);
        suffix.Formatting.FontSizePt.Should().Be(source.Formatting.FontSizePt);
        suffix.Formatting.LanguageTag.Should().Be(source.Formatting.LanguageTag);
        suffix.Formatting.ColorHex.Should().Be(source.Formatting.ColorHex);
        suffix.Formatting.ExplicitlyOff.HasFlag(RunToggleOverrides.SmallCaps).Should()
            .Be(source.Formatting.ExplicitlyOff.HasFlag(RunToggleOverrides.SmallCaps));
        var effective = DocumentRunFormattingResolver.Resolve(fresh, paragraph, suffix);
        effective.SmallCaps.Should().Be(kind == "inherited-small");
        effective.Underline.Should().Be(kind == "underline");
        Snapshot(document).Should().Be(before);
    }
}
