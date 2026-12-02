using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using FreeW.App.Avalonia.Editing;
using FreeW.App.Presentation.Dialogs;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Rendering.Tests;

public sealed class FontDialogAdvancedFormattingPreservationTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(EmbeddedFontSkiaApp).Assembly);

    [Fact]
    public Task SpacingOnlySharedSessionEditPreservesMixedRawKerningThresholds() => Session.Dispatch(() =>
    {
        using var view = Layout(MixedDocument());
        var before = Snapshot(view);
        before.Raw.Select(format => format.KerningMinSizePt).Should().Equal(new double?[] { null, 0, 12 });
        var selection = view.GetSelectionFormatting();
        var session = FontDialogPlanner.CreateSession(selection, CultureInfo.CurrentCulture);
        var result = Accept(session, session.InitialState with
        { CharacterSpacingText = 1.5.ToString(CultureInfo.CurrentCulture) });
        result.AdvancedChanged.Should().BeTrue();
        result.Formatting.CharacterSpacingPt.Should().Be(1.5);
        result.Formatting.KerningMinSizePt.Should().Be(selection.Run.KerningMinSizePt,
            "kerning was left at the dialog's actual initial value");
        FontDialog.ApplyResult(view, result, selection.Run);

        var after = Snapshot(view);
        after.Raw.Should().OnlyContain(format => format.CharacterSpacingPt == 1.5,
            "the requested spacing change must really reach the selected model runs");
        after.Raw.Select(format => format.KerningMinSizePt).Should().Equal(before.Raw.Select(format => format.KerningMinSizePt),
            "an unrelated Advanced field must not flatten omitted, disabled and positive per-run kerning");
        after.Raw.Should().Equal(before.Raw.Select(format => format with { CharacterSpacingPt = 1.5 }));
        after.Effective.Should().Equal(before.Effective.Select(format => format with { CharacterSpacingPt = 1.5 }));
        AssertOwnershipAndStyles(after, before);
    }, CancellationToken.None);

    [Fact]
    public Task PositionOnlySharedSessionEditKeepsPositiveKerningInherited() => Session.Dispatch(() =>
    {
        var document = BaseDocument();
        var style = new DocumentStyle
        {
            Id = "InheritedKern", Name = "Inherited kerning",
            Run = RunFormatting.Default with { KerningMinSizePt = 8 },
        };
        document.Styles[style.Id] = style;
        var paragraph = new Paragraph { StyleId = style.Id };
        paragraph.Runs.Add(new Run("inherited text", Format() with { KerningMinSizePt = null }));
        document.Blocks.Add(paragraph);
        using var view = Layout(document);
        var before = Snapshot(view);
        before.Raw.Single().KerningMinSizePt.Should().BeNull();
        before.Effective.Single().KerningMinSizePt.Should().Be(8d);
        var selection = view.GetSelectionFormatting();
        selection.Run.KerningMinSizePt.Should().Be(8d);
        var session = FontDialogPlanner.CreateSession(selection, CultureInfo.CurrentCulture);
        var result = Accept(session, session.InitialState with { PositionText = "2" });
        result.AdvancedChanged.Should().BeTrue(); result.Formatting.PositionPt.Should().Be(2);
        result.Formatting.KerningMinSizePt.Should().Be(8d, "the inherited threshold was not edited");
        FontDialog.ApplyResult(view, result, selection.Run);

        var after = Snapshot(view);
        after.Raw.Single().PositionPt.Should().Be(2);
        after.Raw.Single().KerningMinSizePt.Should().BeNull("position must not materialize an inherited threshold as direct formatting");
        after.Effective.Single().KerningMinSizePt.Should().Be(8d);
        after.Raw.Should().Equal(before.Raw.Select(format => format with { PositionPt = 2 }));
        after.Effective.Should().Equal(before.Effective.Select(format => format with { PositionPt = 2 }));
        AssertOwnershipAndStyles(after, before);
        // A preserved null must remain a live style link, not merely display the old value.
        var currentStyle = view.Document.Styles[style.Id];
        currentStyle.Run = currentStyle.Run with { KerningMinSizePt = 10 };
        var updated = Snapshot(view);
        updated.Raw.Single().KerningMinSizePt.Should().BeNull();
        updated.Effective.Single().KerningMinSizePt.Should().Be(10d);
        updated.Raw.Single().PositionPt.Should().Be(2);
    }, CancellationToken.None);

    [Fact]
    public Task ExplicitKerningSharedSessionEditUpdatesSelectionAndUndoRedo() => Session.Dispatch(() =>
    {
        using var view = Layout(MixedDocument());
        var before = Snapshot(view);
        view.CanUndo.Should().BeFalse();
        var selection = view.GetSelectionFormatting();
        var session = FontDialogPlanner.CreateSession(selection, CultureInfo.CurrentCulture);
        var result = Accept(session, session.InitialState with { KerningMinSizeText = "8" });
        result.AdvancedChanged.Should().BeTrue(); result.Formatting.KerningMinSizePt.Should().Be(8d);
        FontDialog.ApplyResult(view, result, selection.Run);
        var after = Snapshot(view);
        after.Raw.Should().Equal(before.Raw.Select(format => format with { KerningMinSizePt = 8d }));
        after.Effective.Should().Equal(before.Effective.Select(format => format with { KerningMinSizePt = 8d }));
        AssertOwnershipAndStyles(after, before);
        view.CanUndo.Should().BeTrue();
        view.Undo(); AssertAllFormatting(Snapshot(view), before);
        view.CanRedo.Should().BeTrue();
        view.Redo(); AssertAllFormatting(Snapshot(view), after);
    }, CancellationToken.None);

    [Fact]
    public Task UnchangedSharedSessionAcceptanceDoesNotWriteMixedFormattingOrHistory() => Session.Dispatch(() =>
    {
        using var view = Layout(MixedDocument());
        var before = Snapshot(view); var changes = 0;
        view.DocumentChanged += () => changes++;
        view.CanUndo.Should().BeFalse(); view.CanRedo.Should().BeFalse();
        var selection = view.GetSelectionFormatting();
        var session = FontDialogPlanner.CreateSession(selection, CultureInfo.CurrentCulture);
        var result = Accept(session, session.InitialState);
        result.AdvancedChanged.Should().BeFalse();
        session.BuildApplyPlan(result).Commands.Should().BeEmpty();
        FontDialog.ApplyResult(view, result, selection.Run);
        AssertAllFormatting(Snapshot(view), before);
        changes.Should().Be(0); view.CanUndo.Should().BeFalse(); view.CanRedo.Should().BeFalse();
    }, CancellationToken.None);

    [Fact]
    public Task PublicDialogRoutedEscapeCancelsWithoutFormattingOrHistoryMutation() => Session.Dispatch(() =>
    {
        using var view = Layout(MixedDocument());
        var owner = new Window { Width = 816, Height = 1200, Content = view };
        FontDialog? dialog = null;
        try
        {
            owner.Show(); view.Focus().Should().BeTrue(); view.SelectAll();
            var before = Snapshot(view); var changes = 0;
            view.DocumentChanged += () => changes++;
            var selection = view.GetSelectionFormatting();
            dialog = new FontDialog(selection);
            var pending = dialog.ShowDialog<FontDialogWorkflowResult?>(owner);
            dialog.IsVisible.Should().BeTrue();
            // This exercises the public production Escape route, not a physical key or the
            // private MainWindow launcher. A canceled dialog yields no result to apply.
            dialog.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Escape });
            pending.IsCompletedSuccessfully.Should().BeTrue();
            pending.GetAwaiter().GetResult().Should().BeNull();
            AssertAllFormatting(Snapshot(view), before);
            changes.Should().Be(0); view.CanUndo.Should().BeFalse(); view.CanRedo.Should().BeFalse();
        }
        finally
        {
            if (dialog?.IsVisible == true) dialog.Close();
            owner.Close();
        }
    }, CancellationToken.None);

    private static FontDialogWorkflowResult Accept(FontDialogSession session, FontDialogControlState state)
    {
        var acceptance = session.PlanAcceptance(state);
        acceptance.IsAccepted.Should().BeTrue(acceptance.ErrorMessage ?? string.Empty);
        acceptance.Result.Should().NotBeNull();
        return acceptance.Result!;
    }

    private static TextDocument BaseDocument()
    {
        var document = DocumentEmbeddedFontTests.Document();
        document.Blocks.Clear(); document.Styles.Clear(); document.DefaultRun = RunFormatting.Default;
        return document;
    }

    private static RunFormatting Format() => DocumentEmbeddedFontTests.Formatting() with { NoProof = true };

    private static TextDocument MixedDocument()
    {
        var document = BaseDocument(); var paragraph = new Paragraph();
        // These are native model states. Do not DOCX-roundtrip them: the separate writer's
        // omission of model zero must not erase the mixed-value authoring fixture.
        // Distinct existing dialog-palette colors prevent coalescing from hiding which source
        // run was changed, without introducing an unrelated custom-color parsing question.
        paragraph.Runs.Add(new Run("one", Format() with { KerningMinSizePt = null, ColorHex = "#000000" }));
        paragraph.Runs.Add(new Run("two", Format() with { KerningMinSizePt = 0d, ColorHex = "#FF0000" }));
        paragraph.Runs.Add(new Run("three", Format() with { KerningMinSizePt = 12d, ColorHex = "#0070C0" }));
        document.Blocks.Add(paragraph);
        return document;
    }

    private static DocumentView Layout(TextDocument document)
    {
        var view = new DocumentView { ViewMode = DocumentViewMode.PrintLayout };
        view.LoadDocument(document); view.Measure(new Size(816, 1200)); view.Arrange(new Rect(0, 0, 816, 1200));
        view.SelectAll();
        view.SelectedText.Should().Be(((Paragraph)view.Document.Blocks.Single()).PlainText);
        return view;
    }

    private sealed record StyleState(string Id, StyleType Type, string? BasedOn, RunFormatting Run, ParagraphFormatting Paragraph);
    private sealed record FormattingState(string Text, string? ParagraphStyle, string?[] RunStyles,
        string[] RunTexts, RunFormatting[] Raw, RunFormatting[] Effective, ParagraphFormatting Paragraph,
        RunFormatting DocumentDefaultRun, StyleState[] Styles);

    private static FormattingState Snapshot(DocumentView view)
    {
        var document = view.Document; var paragraph = (Paragraph)document.Blocks.Single();
        return new(paragraph.PlainText, paragraph.StyleId, paragraph.Runs.Select(run => run.StyleId).ToArray(),
            paragraph.Runs.Select(run => run.Text).ToArray(), paragraph.Runs.Select(run => run.Formatting).ToArray(),
            paragraph.Runs.Select(run => DocumentRunFormattingResolver.Resolve(document, paragraph, run)).ToArray(),
            paragraph.Formatting, document.DefaultRun, document.Styles.Values.OrderBy(style => style.Id, StringComparer.Ordinal)
                .Select(style => new StyleState(style.Id, style.Type, style.BasedOnStyleId, style.Run, style.Paragraph)).ToArray());
    }

    private static void AssertOwnershipAndStyles(FormattingState actual, FormattingState expected)
    {
        actual.Text.Should().Be(expected.Text); actual.ParagraphStyle.Should().Be(expected.ParagraphStyle);
        actual.RunStyles.Should().Equal(expected.RunStyles); actual.RunTexts.Should().Equal(expected.RunTexts);
        actual.Paragraph.Should().Be(expected.Paragraph); actual.DocumentDefaultRun.Should().Be(expected.DocumentDefaultRun);
        actual.Styles.Should().Equal(expected.Styles);
    }

    private static void AssertAllFormatting(FormattingState actual, FormattingState expected)
    {
        AssertOwnershipAndStyles(actual, expected);
        actual.Raw.Should().Equal(expected.Raw); actual.Effective.Should().Equal(expected.Effective);
    }
}
