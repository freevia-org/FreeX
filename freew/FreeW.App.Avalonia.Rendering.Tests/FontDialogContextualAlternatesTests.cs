using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using FreeW.App.Avalonia.Editing;
using FreeW.App.Presentation.Dialogs;
using FreeW.Core.IO;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Rendering.Tests;

public sealed class FontDialogContextualAlternatesTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(EmbeddedFontSkiaApp).Assembly);

    [Fact]
    public Task UntouchedMixedCheckboxPreservesEveryRawSlotAndHistory() => Session.Dispatch(() =>
    {
        WithDialog((view, dialog, complete) =>
        {
            var before = Formats(view);
            Alternates(dialog).IsChecked.Should().BeNull();
            Accept(dialog); complete();
            Formats(view).Should().Equal(before);
            view.CanUndo.Should().BeFalse();
        });
    }, CancellationToken.None);

    [Fact]
    public Task ExplicitOffPreservesRawEffectsInMemoryAndRoundTripsCalt() => Session.Dispatch(() =>
    {
        WithDialog((view, dialog, complete) =>
        {
            var before = Formats(view);
            Alternates(dialog).IsChecked = false;
            Accept(dialog); complete();
            var after = Formats(view);
            after.Should().Equal(before.Select(format => format with
            {
                TextEffects = format.TextEffects.WithContextualAlternates(false),
            }));
            after.Should().OnlyContain(format => format.TextEffects.GetContextualAlternates() == false);
            view.Undo(); Formats(view).Should().Equal(before); view.CanUndo.Should().BeFalse();
            view.Redo(); Formats(view).Should().Equal(after);
            using var bytes = new MemoryStream();
            DocxWriter.Write(view.Document, bytes); bytes.Position = 0;
            var reloaded = DocxReader.Read(bytes);
            ((Paragraph)reloaded.Blocks.Single()).Runs.Should().OnlyContain(run =>
                run.Formatting.TextEffects.GetContextualAlternates() == false);
        });
    }, CancellationToken.None);

    [Fact]
    public Task CheckboxAndSpacingApplyTogetherInOneUndoStep() => Session.Dispatch(() =>
    {
        WithDialog((view, dialog, complete) =>
        {
            var before = Formats(view);
            Alternates(dialog).IsChecked = true;
            dialog.GetLogicalDescendants().OfType<TextBox>().Single(box =>
                AutomationProperties.GetAutomationId(box) ==
                FontDialogPlanner.Surface.Field(FontDialogFieldKind.CharacterSpacing).AutomationId).Text = "2";
            Accept(dialog); complete();
            Formats(view).Should().Equal(before.Select(format => format with
            {
                CharacterSpacingPt = 2,
                TextEffects = format.TextEffects.WithContextualAlternates(true),
            }));
            view.CanUndo.Should().BeTrue();
            view.Undo(); Formats(view).Should().Equal(before); view.CanUndo.Should().BeFalse();
        });
    }, CancellationToken.None);

    [Fact]
    public Task CancelAfterCheckboxEditDoesNotChangeTheDocument() => Session.Dispatch(() =>
    {
        WithDialog((view, dialog, complete) =>
        {
            var before = Formats(view);
            Alternates(dialog).IsChecked = true;
            dialog.GetLogicalDescendants().OfType<Button>().Single(button => button.IsCancel)
                .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            complete();
            Formats(view).Should().Equal(before); view.CanUndo.Should().BeFalse();
        });
    }, CancellationToken.None);

    [Fact]
    public Task ChangedDocumentWhileDialogIsOpenRejectsTheCapturedFormattingTarget() => Session.Dispatch(() =>
    {
        WithDialog((view, dialog, complete) =>
        {
            Alternates(dialog).IsChecked = true;
            // A programmatic edit can arrive while a modal dialog is awaiting acceptance.
            // Its captured selection must not silently become the replacement text's caret.
            view.InsertText("replacement");
            var afterEdit = Formats(view);
            Accept(dialog); complete();
            Formats(view).Should().Equal(afterEdit);
            ((Paragraph)view.Document.Blocks.Single()).PlainText.Should().Be("replacement");
            view.Undo(); view.CanUndo.Should().BeFalse();
        });
    }, CancellationToken.None);

    [Theory]
    [InlineData(RunToggleOverrides.Bold, false)]
    [InlineData(RunToggleOverrides.Underline, true)]
    public Task InheritedBasicEffectCanBeTurnedOffTogetherWithContextualAlternates(
        RunToggleOverrides flag, bool directOn) => Session.Dispatch(() =>
    {
        var document = BaseDocument();
        var inherited = flag == RunToggleOverrides.Bold
            ? RunFormatting.Default with { Bold = true }
            : RunFormatting.Default with { Underline = true };
        document.Styles["InheritedEffect"] = new DocumentStyle
        {
            Id = "InheritedEffect", Name = "Inherited effect", Run = inherited,
        };
        var paragraph = new Paragraph { StyleId = "InheritedEffect" };
        var formatting = DocumentEmbeddedFontTests.Formatting() with
        {
            NoProof = true,
            Bold = flag == RunToggleOverrides.Bold && directOn,
            Underline = flag == RunToggleOverrides.Underline && directOn,
        };
        paragraph.Runs.Add(new Run("inherited text", formatting)); document.Blocks.Add(paragraph);
        WithDialog((view, dialog, complete) =>
        {
            var before = Formats(view);
            dialog.GetLogicalDescendants().OfType<TabControl>().Single().SelectedIndex = 0;
            dialog.UpdateLayout();
            var effect = flag == RunToggleOverrides.Bold ? FontDialogEffectKind.Bold : FontDialogEffectKind.Underline;
            var check = dialog.GetLogicalDescendants().OfType<CheckBox>().Single(box =>
                AutomationProperties.GetAutomationId(box) == FontDialogPlanner.Surface.Effect(effect).AutomationId);
            check.IsChecked.Should().BeTrue();
            check.IsChecked = false;
            dialog.GetLogicalDescendants().OfType<TabControl>().Single().SelectedIndex = 1;
            dialog.UpdateLayout();
            Alternates(dialog).IsChecked = true;
            Accept(dialog); complete();
            var current = (Paragraph)view.Document.Blocks.Single();
            var run = current.Runs.Single();
            var effective = DocumentRunFormattingResolver.Resolve(view.Document, current, run);
            (flag == RunToggleOverrides.Bold ? effective.Bold : effective.Underline).Should().BeFalse();
            (run.Formatting.ExplicitlyOff & flag).Should().Be(flag);
            run.Formatting.TextEffects.GetContextualAlternates().Should().BeTrue();
            view.Undo(); Formats(view).Should().Equal(before); view.CanUndo.Should().BeFalse();
            view.Redo();
            using var bytes = new MemoryStream(); DocxWriter.Write(view.Document, bytes); bytes.Position = 0;
            var reloaded = DocxReader.Read(bytes); var saved = (Paragraph)reloaded.Blocks.Single();
            var savedFormatting = DocumentRunFormattingResolver.Resolve(reloaded, saved, saved.Runs.Single());
            (flag == RunToggleOverrides.Bold ? savedFormatting.Bold : savedFormatting.Underline).Should().BeFalse();
        }, document);
    }, CancellationToken.None);

    private static CheckBox Alternates(FontDialog dialog) =>
        dialog.GetLogicalDescendants().OfType<CheckBox>().Single(check =>
            AutomationProperties.GetAutomationId(check) == FontDialogPlanner.ContextualAlternatesAutomationId);

    [Fact]
    public Task PublicApplyResultHonorsExplicitBasicStateWhenFormattingContainsTheOriginalSeed() => Session.Dispatch(() =>
    {
        var document = BaseDocument();
        var before = DocumentEmbeddedFontTests.Formatting() with { Bold = false, NoProof = true };
        document.Blocks.Add(new Paragraph { Runs = { new Run("legacy", before) } });
        using var view = new DocumentView();
        view.LoadDocument(document); view.Measure(new Size(816, 1000)); view.Arrange(new Rect(0, 0, 816, 1000));
        view.SelectAll();
        var result = new FontDialogWorkflowResult(before,
            Bold: true, Italic: null, Underline: null, Strikethrough: null,
            DoubleStrikethrough: null, Hidden: null,
            FamilyChanged: false, SizeChanged: false, AdvancedChanged: false, HighlightHex: null)
        {
            ContextualAlternatesIntent = FontDialogContextualAlternatesIntent.Set(true),
        };
        FontDialog.ApplyResult(view, result, before);
        var after = Formats(view).Single();
        after.Bold.Should().BeTrue("the explicit nullable request is the same value that built the apply plan");
        after.TextEffects.GetContextualAlternates().Should().BeTrue();
        view.Undo(); Formats(view).Should().Equal(before); view.CanUndo.Should().BeFalse();
        view.Redo(); Formats(view).Single().Bold.Should().BeTrue();
    }, CancellationToken.None);

    private static void Accept(FontDialog dialog) =>
        dialog.GetLogicalDescendants().OfType<Button>().Single(button => button.IsDefault)
            .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    private static RunFormatting[] Formats(DocumentView view) =>
        ((Paragraph)view.Document.Blocks.Single()).Runs.Select(run => run.Formatting).ToArray();

    private static TextDocument BaseDocument()
    {
        var document = DocumentEmbeddedFontTests.Document();
        document.Blocks.Clear(); document.Styles.Clear(); document.DefaultRun = RunFormatting.Default;
        return document;
    }

    private static TextDocument MixedDocument()
    {
        var document = BaseDocument();
        var paragraph = new Paragraph();
        string?[] raw =
        [
            null,
            $" <a:cntxtAlts xmlns:a='{RunTextEffects.Namespace}' /> ",
            $"<a:cntxtAlts xmlns:a='{RunTextEffects.Namespace}' a:val='false' />",
            "opaque imported value",
        ];
        string[] colors = ["#000000", "#FF0000", "#0070C0", "#00B050"];
        for (var index = 0; index < raw.Length; index++)
            paragraph.Runs.Add(new Run($"part{index}", DocumentEmbeddedFontTests.Formatting() with
            {
                NoProof = true, ColorHex = colors[index], Ligatures = LigatureMode.Standard,
                // Deliberately opaque source data exercises in-memory preservation. The
                // DOCX assertion above concerns the newly authored calt slot only.
                TextEffects = new RunTextEffects { ContextualAlternates = raw[index], Shadow = "raw shadow" },
            }));
        document.Blocks.Add(paragraph);
        return document;
    }

    private static void WithDialog(Action<DocumentView, FontDialog, Action> test, TextDocument? document = null)
    {
        document ??= MixedDocument();
        using var view = new DocumentView { ViewMode = DocumentViewMode.PrintLayout };
        view.LoadDocument(document);
        var owner = new Window { Width = 816, Height = 1000, Content = view };
        FontDialog? dialog = null;
        try
        {
            owner.Show(); view.Measure(new Size(816, 1000)); view.Arrange(new Rect(0, 0, 816, 1000));
            view.SelectAll();
            var pending = FontDialog.ShowAndApplyAsync(owner, view);
            dialog = owner.OwnedWindows.OfType<FontDialog>().Single();
            dialog.GetLogicalDescendants().OfType<TabControl>().Single().SelectedIndex = 1;
            dialog.UpdateLayout();
            test(view, dialog, () =>
            {
                Dispatcher.UIThread.RunJobs();
                pending.IsCompletedSuccessfully.Should().BeTrue();
                pending.GetAwaiter().GetResult();
            });
        }
        finally
        {
            if (dialog?.IsVisible == true) dialog.Close();
            owner.Close();
        }
    }
}
