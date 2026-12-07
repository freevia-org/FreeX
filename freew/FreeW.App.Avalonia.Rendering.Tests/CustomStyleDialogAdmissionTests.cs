using BindingFlags = System.Reflection.BindingFlags;
using System.Text.Json;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Themes.Fluent;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Free.Shared.AppServices;
using Free.Shared.AppServices.Printing;
using Free.Shared.Shell.Avalonia;
using Free.Shared.Ribbon.Avalonia;
using FreeW.App.Presentation;
using FreeW.App.Avalonia.Editing;
using FreeW.App.Presentation.Dialogs;
using FreeW.App.Presentation.Editing;
using FreeW.App.Presentation.Options;
using FreeW.App.Presentation.Shell;
using FreeW.Core.IO;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Rendering.Tests;

/// <summary>Actual production async style workflows and dialogs; no injected target or dialog result.</summary>
public sealed class CustomStyleDialogAdmissionTests(Xunit.Abstractions.ITestOutputHelper output)
{
    private const string ExistingStyle = "CustomA";
    private const string CreatedName = "Created Custom";
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(EmbeddedFontSkiaApp).Assembly);

    [Theory]
    [InlineData("accept")]
    [InlineData("cancel")]
    [InlineData("replace-document")]
    [InlineData("replace-based-on")]
    public Task NewStyleModalKeepsItsOriginalDocumentTargetAndPresentedAncestry(string scenario) => Session.Dispatch<bool>(async () =>
    {
        await using var fixture = new Fixture(); var window = fixture.CreateWindow();
        await fixture.Open(window, "source-a.docx", "Source A"); var peer = fixture.OpenPeer(window);
        PrepareTarget(window, fixture); var source = Owner(window).Document; var sourceObservation = Observe(peer);
        var oldIds = source.Styles.Keys.ToHashSet(); var target = (Paragraph)source.Blocks[0];
        // This is the exact production async function invoked by MainWindow's New Style action.
        var operation = StyleDialog.ShowNewAndApplyAsync(window, window.Editor); fixture.Pump();
        var dialog = StyleWindow(window); operation.IsCompleted.Should().BeFalse();
        var ancestry = dialog.GetVisualDescendants().OfType<ComboBox>().Single(control =>
            AutomationProperties.GetAutomationId(control) == StyleDialogPlanner.Surface.Field(StyleDialogFieldKind.BasedOn).AutomationId);
        ancestry.SelectedItem.Should().BeOfType<StyleDialogStyleChoice>().Which.Value.Should().Be("Original");
        Input(dialog, StyleDialogFieldKind.Name).Text = CreatedName; SetSize(dialog, 18); AssertStyleActionLegal(dialog);

        if (scenario == "replace-document")
        {
            await fixture.Open(window, "source-b.docx", "Source B");
            Owner(window).Document.Should().NotBeSameAs(source); Select(window, window.Editor, "SECOND_TARGET", fixture);
        }
        else if (scenario == "replace-based-on") ReplaceDefinition(peer, "Original", fixture);

        var before = Observe(window); var selected = window.Editor.SelectedText;
        output.WriteLine(CompleteStyleAction(dialog, cancel: scenario == "cancel", allowRetirement: scenario is "replace-document" or "replace-based-on"));
        await operation; fixture.Pump();
        if (scenario == "accept")
        {
            var id = source.Styles.Keys.Except(oldIds).Should().ContainSingle().Which;
            var definition = source.Styles[id]; definition.Name.Should().Be(CreatedName);
            definition.BasedOnStyleId.Should().Be("Original"); definition.Run.FontSizePt.Should().Be(18);
            target.StyleId.Should().Be(id); ((Paragraph)source.Blocks[1]).StyleId.Should().Be("Original");
            window.Editor.SelectedText.Should().Be(selected);
            await AssertAcceptedHistoryAndSave(window, before, fixture, reopened =>
            {
                reopened.Styles[id].Name.Should().Be(CreatedName);
                reopened.Styles[id].Run.FontSizePt.Should().Be(18);
                ((Paragraph)reopened.Blocks[0]).StyleId.Should().Be(id);
            });
        }
        else
        {
            AssertUnchanged(window, before);
            if (scenario == "replace-document") AssertUnchanged(peer, sourceObservation);
            source.Styles.Values.Should().NotContain(style => style.Name == CreatedName);
        }
        return true;
    }, CancellationToken.None);

    [Theory]
    [InlineData(false, "accept")]
    [InlineData(true, "accept")]
    [InlineData(false, "outer-cancel")]
    [InlineData(false, "inner-cancel")]
    [InlineData(false, "replace-document")]
    [InlineData(false, "replace-definition")]
    [InlineData(true, "replace-definition")]
    public Task ManageStyleModalPinsThePresentedDefinitionAndOriginalOwner(bool delete, string scenario) => Session.Dispatch<bool>(async () =>
    {
        await using var fixture = new Fixture(); var window = fixture.CreateWindow();
        await fixture.Open(window, "source-a.docx", "Source A"); var peer = fixture.OpenPeer(window);
        PrepareTarget(window, fixture); var source = Owner(window).Document; var sourceObservation = Observe(peer);
        var operation = OpenManage(window); fixture.Pump(); var manage = ManageWindow(window);
        SelectStyle(manage, window.Editor.Document); operation.IsCompleted.Should().BeFalse();
        ManageActionButton(manage, delete ? ManageStyleCommandKind.Delete : ManageStyleCommandKind.Modify).IsEnabled.Should().BeTrue();
        if (scenario == "outer-cancel")
        {
            var canceled = Observe(window); ClickManage(manage, ManageStyleCommandKind.Close);
            await operation; fixture.Pump(); AssertUnchanged(window, canceled); return true;
        }
        if (delete && scenario == "replace-definition") ReplaceDefinition(peer, ExistingStyle, fixture);

        Observation before;
        if (delete)
        {
            before = Observe(window);
            output.WriteLine(CompleteManageAction(manage, ManageStyleCommandKind.Delete, allowRetirement: scenario == "replace-definition"));
        }
        else
        {
            ClickManage(manage, ManageStyleCommandKind.Modify); fixture.Pump();
            var dialog = StyleWindow(window); Input(dialog, StyleDialogFieldKind.Name).Text.Should().Be("Custom A"); SetSize(dialog, 18); AssertStyleActionLegal(dialog);
            if (scenario == "replace-document")
            {
                await fixture.Open(window, "source-b.docx", "Source B");
                Owner(window).Document.Should().NotBeSameAs(source); Select(window, window.Editor, "SECOND_TARGET", fixture);
            }
            else if (scenario == "replace-definition") ReplaceDefinition(peer, ExistingStyle, fixture);
            before = Observe(window);
            output.WriteLine(CompleteStyleAction(dialog, cancel: scenario == "inner-cancel", allowRetirement: scenario is "replace-document" or "replace-definition"));
        }
        await FinishManage(operation, window, fixture);
        if (scenario == "accept")
        {
            if (delete) source.Styles.Should().NotContainKey(ExistingStyle);
            else source.Styles[ExistingStyle].Run.FontSizePt.Should().Be(18);
            ((Paragraph)source.Blocks[0]).StyleId.Should().Be("Original");
            window.Editor.SelectedText.Should().Be(before.Selection);
            await AssertAcceptedHistoryAndSave(window, before, fixture, reopened =>
            {
                if (delete) reopened.Styles.Should().NotContainKey(ExistingStyle);
                else reopened.Styles[ExistingStyle].Run.FontSizePt.Should().Be(18);
            });
        }
        else
        {
            AssertUnchanged(window, before);
            if (scenario == "replace-document") AssertUnchanged(peer, sourceObservation);
        }
        return true;
    }, CancellationToken.None);

    [Fact]
    public Task NoteManageModifyChangesTheCanonicalGlobalCatalogRatherThanOnlyItsProjection() => Session.Dispatch<bool>(async () =>
    {
        await using var fixture = new Fixture(); var window = fixture.CreateWindow();
        await fixture.Open(window, "note-source.docx", "Note source"); var peer = fixture.OpenPeer(window);
        PrepareTarget(window, fixture); var source = Owner(window).Document;
        var pane = window.GetVisualDescendants().OfType<NotesPane>().Single();
        pane.ShowAndSelect(true, 47); fixture.Pump();
        var editor = pane.GetVisualDescendants().OfType<DocumentView>().Single(); Select(window, editor, "NOTE_TARGET", fixture);
        window.Editor.SelectedText.Should().Be("FIRST_TARGET"); editor.Document.Should().NotBeSameAs(source);
        editor.Document.Styles[ExistingStyle].Should().NotBeSameAs(source.Styles[ExistingStyle]);
        editor.Document.Styles[ExistingStyle].Run.Should().Be(source.Styles[ExistingStyle].Run);
        var before = Observe(window, editor); var operation = OpenManage(window); fixture.Pump();
        var manage = ManageWindow(window); SelectStyle(manage, editor.Document);
        ClickManage(manage, ManageStyleCommandKind.Modify); fixture.Pump();
        var dialog = StyleWindow(window); Input(dialog, StyleDialogFieldKind.Name).Text.Should().Be("Custom A"); SetSize(dialog, 18); AssertStyleActionLegal(dialog);
        output.WriteLine(CompleteStyleAction(dialog, cancel: false, allowRetirement: false));
        await FinishManage(operation, window, fixture);
        source.Styles[ExistingStyle].Run.FontSizePt.Should().Be(18, "Modify Style owns one document-global catalog, including when invoked from a note");
        peer.Editor.Document.Styles[ExistingStyle].Should().BeSameAs(source.Styles[ExistingStyle]);
        ((Paragraph)source.Blocks[0]).StyleId.Should().Be("Original"); source.Footnotes[47].Content[0].StyleId.Should().Be("Original");
        editor.SelectedText.Should().Be(before.Selection);
        await AssertAcceptedHistoryAndSave(window, before, fixture, reopened => reopened.Styles[ExistingStyle].Run.FontSizePt.Should().Be(18));
        return true;
    }, CancellationToken.None);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task NoteNewStyleUsesTheOriginalNativeNoteTargetOrRefusesItsRetirement(bool retire) => Session.Dispatch<bool>(async () =>
    {
        await using var fixture = new Fixture(); var window = fixture.CreateWindow();
        await fixture.Open(window, "note-new-source.docx", "Note New source"); var peer = fixture.OpenPeer(window);
        PrepareTarget(window, fixture); var source = Owner(window).Document; var sourceObservation = Observe(peer);
        source.TrackRevisions.Should().BeFalse(); source.Protection.Mode.Should().Be(ProtectionMode.None);
        var pane = window.GetVisualDescendants().OfType<NotesPane>().Single();
        pane.ShowAndSelect(true, 47); fixture.Pump();
        var editor = pane.GetVisualDescendants().OfType<DocumentView>().Single(); Select(window, editor, "NOTE_TARGET", fixture);
        editor.IsEditingLocked.Should().BeFalse(); editor.CaptureNamedStyleTarget().Should().NotBeNull();
        window.Editor.SelectedText.Should().Be("FIRST_TARGET"); editor.Document.Should().NotBeSameAs(source);
        var oldIds = source.Styles.Keys.ToHashSet(); var noteParagraph = source.Footnotes[47].Content[0];
        var before = Observe(window, editor); var dialog = OpenNewViaStylesMenu(window, fixture);
        Input(dialog, StyleDialogFieldKind.Name).Text = CreatedName; SetSize(dialog, 18); AssertStyleActionLegal(dialog);
        if (retire)
        {
            await fixture.Open(window, "note-new-replacement.docx", "Note New replacement");
            Owner(window).Document.Should().NotBeSameAs(source); Select(window, window.Editor, "SECOND_TARGET", fixture);
            before = Observe(window);
        }
        output.WriteLine(CompleteStyleAction(dialog, cancel: false, allowRetirement: retire));
        await SettleStyleAction(dialog, fixture);
        if (retire)
        {
            AssertUnchanged(window, before); AssertUnchanged(peer, sourceObservation);
            source.Styles.Values.Should().NotContain(style => style.Name == CreatedName);
            Owner(window).Document.Styles.Values.Should().NotContain(style => style.Name == CreatedName);
        }
        else
        {
            var id = source.Styles.Keys.Except(oldIds).Should().ContainSingle().Which;
            source.Styles[id].Name.Should().Be(CreatedName); source.Styles[id].Run.FontSizePt.Should().Be(18);
            noteParagraph.StyleId.Should().Be(id, "New Style must apply to the originally focused native note, not the stale outer body selection");
            source.Blocks.OfType<Paragraph>().Take(3).Should().OnlyContain(paragraph => paragraph.StyleId == "Original");
            window.Editor.SelectedText.Should().Be("FIRST_TARGET"); editor.SelectedText.Should().Be(before.Selection);
            await AssertAcceptedHistoryAndSave(window, before, fixture, reopened =>
            {
                reopened.Styles[id].Name.Should().Be(CreatedName); reopened.Styles[id].Run.FontSizePt.Should().Be(18);
                reopened.Footnotes[47].Content[0].StyleId.Should().Be(id);
                reopened.Blocks.OfType<Paragraph>().Take(3).Should().OnlyContain(paragraph => paragraph.StyleId == "Original");
            });
        }
        return true;
    }, CancellationToken.None);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task AcceptedCatalogPublicationCannotAdoptObserversForeignEqualDataDefinitions(bool create) => Session.Dispatch<bool>(async () =>
    {
        await using var fixture = new Fixture(); var window = fixture.CreateWindow();
        await fixture.Open(window, "publication-source.docx", "Publication source"); PrepareTarget(window, fixture);
        var owner = Owner(window); var source = owner.Document; DocumentStyle? foreign = null; var injected = false;
        using var observe = owner.Editing.ObserveCommittedTransitions(transition =>
        {
            if (injected || transition.Kind != DocumentCommittedTransitionKind.HistoryCommit) return;
            var accepted = create ? source.Styles.Values.SingleOrDefault(style => style.Name == CreatedName) : source.Styles[ExistingStyle];
            if (accepted is null || accepted.Run.FontSizePt != 18) return;
            injected = true; foreign = new DocumentStyle(accepted); source.Styles[accepted.Id] = foreign;
            owner.Editing.RecordExternalMutation(); window.Editor.InvalidateAfterExternalMutation();
        }, fault => throw new InvalidOperationException("The publication control failed.", fault.Exception));
        Task operation;
        if (create) operation = StyleDialog.ShowNewAndApplyAsync(window, window.Editor);
        else
        {
            operation = OpenManage(window); fixture.Pump(); var manage = ManageWindow(window); SelectStyle(manage, source);
            ClickManage(manage, ManageStyleCommandKind.Modify);
        }
        fixture.Pump(); var dialog = StyleWindow(window);
        if (create) Input(dialog, StyleDialogFieldKind.Name).Text = CreatedName;
        SetSize(dialog, 18); AssertStyleActionLegal(dialog);
        output.WriteLine(CompleteStyleAction(dialog, cancel: false, allowRetirement: false));
        await Task.Yield(); fixture.Pump();
        injected.Should().BeTrue("the actual accepted command must publish before its UI continuation");
        foreign.Should().NotBeNull(); source.Styles[foreign!.Id].Should().BeSameAs(foreign);
        foreign.Run.FontSizePt.Should().Be(18); owner.IsDirty.Should().BeTrue();
        operation.IsCompleted.Should().BeTrue("foreign catalog publication retires the old dialog intent, rather than re-presenting it as a new authorized catalog");
        await operation; window.OwnedWindows.OfType<ManageStylesDialog>().Should().NotContain(child => child.IsVisible);
        ((Paragraph)source.Blocks[0]).StyleId.Should().Be(create ? foreign.Id : "Original");
        ((Paragraph)source.Blocks[1]).StyleId.Should().Be("Original");
        return true;
    }, CancellationToken.None);

    private static StyleDialog OpenNewViaStylesMenu(MainWindow window, Fixture fixture)
    {
        var tabs = window.GetVisualDescendants().OfType<TabControl>().Single(control =>
            control.Items.OfType<TabItem>().Any(item => Equals(item.Tag, "home")));
        tabs.ApplyTemplate(); tabs.GetVisualDescendants().OfType<ItemsPresenter>().Single(control => control.Name == "PART_ItemsPresenter").ApplyTemplate(); fixture.Pump();
        AvaloniaRibbonRenderer.TryActivateTopLevelKeyTip(tabs, "H").Should().BeTrue(); fixture.Pump();
        var more = window.GetVisualDescendants().OfType<Button>().Single(button =>
            AutomationProperties.GetName(button) == FreeWUiTextCatalog.MoreStylesToolTip && button.IsVisible);
        var presenters = new List<MenuFlyoutPresenter>();
        using var observe = ItemsControl.ItemsSourceProperty.Changed.AddClassHandler<MenuFlyoutPresenter>((presenter, _) => presenters.Add(presenter));
        more.IsEnabled.Should().BeTrue(); more.Focus().Should().BeTrue(); more.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); fixture.Pump();
        var presenter = presenters.Distinct().Single(item => item.IsVisible && item.Items.OfType<MenuItem>()
            .Any(menu => Equals(menu.Header, "New Style…")));
        TopLevel.GetTopLevel(presenter).Should().NotBeNull();
        var action = presenter.Items.OfType<MenuItem>().Single(item => Equals(item.Header, "New Style…"));
        action.IsEnabled.Should().BeTrue(); action.Focus().Should().BeTrue();
        try { action.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent)); }
        finally { presenter.Close(); fixture.Pump(); }
        return StyleWindow(window);
    }
    private static async Task SettleStyleAction(StyleDialog dialog, Fixture fixture)
    {
        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (dialog.IsVisible && DateTime.UtcNow < deadline) { fixture.Pump(); await Task.Delay(5); }
        dialog.IsVisible.Should().BeFalse("the actual New Style action must complete or be refused");
        await Task.Yield(); fixture.Pump();
    }

    private sealed record Observation(TextDocument Source, OpenDocumentFileSession Owner, string Content,
        Block[] Blocks, Paragraph[] Paragraphs, Run[][] Runs, KeyValuePair<string, DocumentStyle>[] Catalog, DocumentCommittedStateSnapshot State, bool Dirty, bool CanUndo, bool CanRedo,
        DocumentView Editor, string Selection, object Caret);

    private static Observation Observe(MainWindow window, DocumentView? editor = null)
    {
        var owner = Owner(window); editor ??= window.Editor;
        var paragraphs = FixtureParagraphs(owner.Document).ToArray();
        return new(owner.Document, owner, Snapshot(owner.Document), owner.Document.Blocks.ToArray(), paragraphs,
            paragraphs.Select(paragraph => paragraph.Runs.ToArray()).ToArray(), owner.Document.Styles.ToArray(), owner.Editing.GetCommittedState(),
            owner.IsDirty, window.Editor.CanUndo, window.Editor.CanRedo, editor, editor.SelectedText, editor.AutomationSnapshot());
    }
    private static void AssertUnchanged(MainWindow window, Observation before)
    {
        Owner(window).Should().BeSameAs(before.Owner); Owner(window).Document.Should().BeSameAs(before.Source);
        AssertPayloadEqual(Snapshot(before.Source), before.Content, "refused or canceled action"); AssertGraphOwners(before);
        before.Owner.Editing.GetCommittedState().Should().Be(before.State);
        before.Owner.IsDirty.Should().Be(before.Dirty); window.Editor.CanUndo.Should().Be(before.CanUndo); window.Editor.CanRedo.Should().Be(before.CanRedo);
        before.Source.Styles.Keys.Should().Equal(before.Catalog.Select(pair => pair.Key));
        before.Catalog.Should().OnlyContain(pair => ReferenceEquals(pair.Value, before.Source.Styles[pair.Key]));
        before.Editor.SelectedText.Should().Be(before.Selection); before.Editor.AutomationSnapshot().Should().BeEquivalentTo(before.Caret);
    }
    private static async Task AssertAcceptedHistoryAndSave(MainWindow window, Observation before, Fixture fixture, Action<TextDocument> inspect)
    {
        var owner = Owner(window); owner.Should().BeSameAs(before.Owner); owner.IsDirty.Should().BeTrue();
        window.Editor.CanUndo.Should().BeTrue(); window.Editor.CanRedo.Should().BeFalse();
        var after = Snapshot(owner.Document); string.Equals(after, before.Content, StringComparison.Ordinal).Should().BeFalse("an accepted catalog action changes the complete fixture payload");
        var accepted = owner.Editing.GetCommittedState(); accepted.ChangeSequence.Should().BeGreaterThan(before.State.ChangeSequence);
        var acceptedCatalog = owner.Document.Styles.ToArray();
        window.Editor.Undo(); fixture.Pump(); AssertPayloadEqual(Snapshot(owner.Document), before.Content, "Undo"); AssertGraphOwners(before);
        var undone = owner.Editing.GetCommittedState(); undone.Availability.Should().Be(before.State.Availability); undone.Identity.Should().Be(before.State.Identity);
        undone.ChangeSequence.Should().BeGreaterThan(accepted.ChangeSequence); owner.IsDirty.Should().Be(before.Dirty);
        before.Catalog.Should().OnlyContain(pair => ReferenceEquals(pair.Value, before.Source.Styles[pair.Key]));
        window.Editor.Redo(); fixture.Pump(); AssertPayloadEqual(Snapshot(owner.Document), after, "Redo");
        var redone = owner.Editing.GetCommittedState(); redone.Availability.Should().Be(accepted.Availability); redone.Identity.Should().Be(accepted.Identity);
        redone.ChangeSequence.Should().BeGreaterThan(undone.ChangeSequence);
        acceptedCatalog.Should().OnlyContain(pair => ReferenceEquals(pair.Value, owner.Document.Styles[pair.Key]));
        var path = fixture.PathFor("saved-copy.docx"); (await window.SaveCopyToPathAsync(path)).Should().BeTrue();
        inspect(DocxReader.Read(path)); AssertPayloadEqual(Snapshot(owner.Document), after, "Save Copy"); owner.Editing.GetCommittedState().Should().Be(redone);
    }
    private static IEnumerable<Paragraph> FixtureParagraphs(TextDocument document) => document.Blocks.OfType<Paragraph>()
        .Concat(document.Header?.Paragraphs ?? []).Concat(document.Footer?.Paragraphs ?? [])
        .Concat(document.Footnotes.OrderBy(pair => pair.Key).SelectMany(pair => pair.Value.Content))
        .Concat(document.Endnotes.OrderBy(pair => pair.Key).SelectMany(pair => pair.Value.Content));
    private static void AssertGraphOwners(Observation before)
    {
        before.Source.Blocks.Should().Equal(before.Blocks); FixtureParagraphs(before.Source).Should().Equal(before.Paragraphs);
        for (var index = 0; index < before.Paragraphs.Length; index++) before.Paragraphs[index].Runs.Should().Equal(before.Runs[index]);
    }

    private static void AssertPayloadEqual(string actual, string expected, string operation)
    {
        var equal = string.Equals(actual, expected, StringComparison.Ordinal);
        if (equal) return;
        var firstDifference = 0;
        while (firstDifference < Math.Min(actual.Length, expected.Length) && actual[firstDifference] == expected[firstDifference]) firstDifference++;
        static string Hash(string value) => Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(value)));
        equal.Should().BeTrue("the FULL original payload must remain ordinally identical after {0}; actual SHA256 {1}, expected SHA256 {2}, first differing UTF16 index {3}",
            operation, Hash(actual), Hash(expected), firstDifference);
    }

    private static string Snapshot(TextDocument document) => JsonSerializer.Serialize(new
    {
        document.Properties, Blocks = document.Blocks.Cast<object>().ToArray(), document.Header, document.Footer,
        Footnotes = document.Footnotes.OrderBy(pair => pair.Key).ToArray(), Endnotes = document.Endnotes.OrderBy(pair => pair.Key).ToArray(),
        Styles = document.Styles.OrderBy(pair => pair.Key).ToArray(), document.DefaultRun, document.DefaultParagraph,
        document.Page, document.Protection, document.TrackRevisions, document.EmbeddedFonts,
    });
    private static void ReplaceDefinition(MainWindow peer, string id, Fixture fixture)
    {
        var document = Owner(peer).Document; var payload = Snapshot(document);
        var original = document.Styles[id]; var replacement = new DocumentStyle(original);
        AssertPayloadEqual(JsonSerializer.Serialize(replacement), JsonSerializer.Serialize(original), "equal-data replacement setup");
        document.Styles[id] = replacement; document.Styles[id].Should().NotBeSameAs(original);
        Owner(peer).Editing.RecordExternalMutation(); peer.Editor.InvalidateAfterExternalMutation(); fixture.Pump();
        document.Styles[id].Should().BeSameAs(replacement);
        AssertPayloadEqual(Snapshot(document), payload, "the deliberate equal-data instance replacement publishes a real mutation without changing the presented payload");
    }
    private static void PrepareTarget(MainWindow window, Fixture fixture)
    {
        Select(window, window.Editor, "HISTORY_TARGET", fixture); window.Editor.InsertText("prior history"); window.Editor.Undo();
        window.Editor.CanRedo.Should().BeTrue(); window.Editor.CanUndo.Should().BeFalse();
        Select(window, window.Editor, "FIRST_TARGET", fixture); window.Editor.IsEditingLocked.Should().BeFalse();
        Owner(window).IsDirty.Should().BeFalse();
    }
    private static void Select(MainWindow window, DocumentView editor, string text, Fixture fixture)
    {
        editor.FindNext(text).Should().BeTrue(); editor.SelectedText.Should().Be(text);
        window.Activate(); editor.Focus().Should().BeTrue(); fixture.Pump(); window.FocusManager!.GetFocusedElement().Should().BeSameAs(editor);
    }
    private static OpenDocumentFileSession Owner(MainWindow window) =>
        (OpenDocumentFileSession)typeof(MainWindow).GetField("_documentSession", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(window)!;
    private static FreeWDocumentFileWorkflow Files(MainWindow window) =>
        (FreeWDocumentFileWorkflow)typeof(MainWindow).GetField("_documentFileWorkflow", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(window)!;
    private static Task OpenManage(MainWindow window) =>
        (Task)typeof(MainWindow).GetMethod("OpenManageStylesDialogAsync", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(window, null)!;
    private static StyleDialog StyleWindow(MainWindow window)
    {
        var dialog = window.OwnedWindows.OfType<StyleDialog>().Single(child => child.IsVisible);
        dialog.UpdateLayout(); Dispatcher.UIThread.RunJobs(); return dialog;
    }
    private static ManageStylesDialog ManageWindow(MainWindow window)
    {
        var dialog = window.OwnedWindows.OfType<ManageStylesDialog>().Single(child => child.IsVisible);
        dialog.UpdateLayout(); Dispatcher.UIThread.RunJobs(); return dialog;
    }
    private static TextBox Input(StyleDialog dialog, StyleDialogFieldKind field) => dialog.GetVisualDescendants().OfType<TextBox>()
        .Single(control => AutomationProperties.GetAutomationId(control) == StyleDialogPlanner.Surface.Field(field).AutomationId);
    private static void SetSize(StyleDialog dialog, double points)
    {
        var combo = dialog.GetVisualDescendants().OfType<ComboBox>().Single(control =>
            AutomationProperties.GetAutomationId(control) == StyleDialogPlanner.Surface.Field(StyleDialogFieldKind.FontSize).AutomationId);
        combo.SelectedItem = combo.Items.OfType<StyleDialogFontSizeChoice>().Single(choice => choice.Points == points);
        combo.SelectedItem.Should().BeOfType<StyleDialogFontSizeChoice>().Which.Points.Should().Be(points);
    }
    private static Button StyleActionButton(StyleDialog dialog, bool cancel) =>
        dialog.GetLogicalDescendants().OfType<Button>().Single(button => cancel ? button.IsCancel : button.IsDefault);
    private static void AssertStyleActionLegal(StyleDialog dialog)
    {
        dialog.IsVisible.Should().BeTrue(); var action = StyleActionButton(dialog, cancel: false);
        action.IsVisible.Should().BeTrue(); action.IsEnabled.Should().BeTrue();
    }
    private static string CompleteStyleAction(StyleDialog dialog, bool cancel, bool allowRetirement)
    {
        if (!dialog.IsVisible)
        {
            allowRetirement.Should().BeTrue("a stable legal operation must not disappear before the user's action");
            Dispatcher.UIThread.RunJobs(); return "Observed closed-dialog refusal; no OK action was raised.";
        }
        var button = StyleActionButton(dialog, cancel);
        if (!cancel && !button.IsEnabled)
        {
            allowRetirement.Should().BeTrue("a stable legal operation must remain available");
            button = StyleActionButton(dialog, cancel: true);
            button.IsVisible.Should().BeTrue(); button.IsEnabled.Should().BeTrue();
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Dispatcher.UIThread.RunJobs();
            return "Observed disabled-OK refusal; clicked the real Cancel button, not OK.";
        }
        button.IsVisible.Should().BeTrue(); button.IsEnabled.Should().BeTrue();
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Dispatcher.UIThread.RunJobs();
        return cancel ? "Clicked the real Cancel action." : "Raised the enabled real OK action.";
    }
    private static void SelectStyle(ManageStylesDialog dialog, TextDocument document)
    {
        var list = dialog.GetVisualDescendants().OfType<ListBox>().Single(control =>
            AutomationProperties.GetAutomationId(control) == StyleDialogPlanner.Surface.Manage.Field(ManageStyleFieldKind.Styles).AutomationId);
        var display = ManageStylesDialog.BuildRows(document, StyleDialogSortOrder.Alphabetical).Single(row => row.Id == ExistingStyle).Display;
        list.Items.OfType<string>().Should().Contain(display); list.SelectedItem = display; Dispatcher.UIThread.RunJobs(); list.SelectedItem.Should().Be(display);
    }
    private static Button ManageActionButton(ManageStylesDialog dialog, ManageStyleCommandKind kind) =>
        dialog.GetVisualDescendants().OfType<Button>().Single(control =>
            AutomationProperties.GetAutomationId(control) == StyleDialogPlanner.Surface.Manage.Action(kind).AutomationId);
    private static string CompleteManageAction(ManageStylesDialog dialog, ManageStyleCommandKind kind, bool allowRetirement)
    {
        if (!dialog.IsVisible)
        {
            allowRetirement.Should().BeTrue(); Dispatcher.UIThread.RunJobs();
            return "Observed closed Manage refusal; no requested action was raised.";
        }
        if (!ManageActionButton(dialog, kind).IsEnabled)
        {
            allowRetirement.Should().BeTrue(); ClickManage(dialog, ManageStyleCommandKind.Close);
            return "Observed disabled Manage action; clicked the real Close action instead.";
        }
        ClickManage(dialog, kind); return "Raised the enabled real Manage " + kind + " action.";
    }
    private static void ClickManage(ManageStylesDialog dialog, ManageStyleCommandKind kind)
    {
        var button = ManageActionButton(dialog, kind);
        button.IsVisible.Should().BeTrue(); button.IsEnabled.Should().BeTrue(); button.Focus().Should().BeTrue();
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Dispatcher.UIThread.RunJobs();
    }
    private static async Task FinishManage(Task operation, MainWindow window, Fixture fixture)
    {
        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (!operation.IsCompleted && DateTime.UtcNow < deadline)
        {
            fixture.Pump();
            foreach (var dialog in window.OwnedWindows.OfType<ManageStylesDialog>().Where(child => child.IsVisible).ToArray())
                ClickManage(dialog, ManageStyleCommandKind.Close);
            if (!operation.IsCompleted) await Task.Delay(5);
        }
        operation.IsCompleted.Should().BeTrue("the real Manage loop must settle after its Close action");
        await operation; fixture.Pump();
    }

    private sealed class Fixture : IAsyncDisposable
    {
        private readonly string _directory = Path.Combine(Path.GetTempPath(), "freew-custom-style-admission-" + Guid.NewGuid().ToString("N"));
        private readonly FluentTheme _theme = new();
        private readonly List<MainWindow> _windows = [];
        private readonly List<FreeWAutosaveSession> _autosaves = [];
        private readonly AutosaveSnapshotStore _store;
        private readonly IDisposable _observe;
        public Fixture()
        {
            Directory.CreateDirectory(_directory); Directory.CreateDirectory(Path.Combine(_directory, "recovery"));
            _store = new AutosaveSnapshotStore(Path.Combine(_directory, "recovery")); global::Avalonia.Application.Current!.Styles.Add(_theme);
            _observe = Window.WindowOpenedEvent.AddClassHandler<Window>((window, _) => { if (window is MainWindow main) _windows.Add(main); });
        }
        public string PathFor(string name) => Path.Combine(_directory, name);
        public MainWindow CreateWindow()
        {
            var window = new MainWindow([], new FreeWOptions(), new InMemoryApplicationOptionsStore<FreeWOptions>(),
                printService: new NoPrinterService(), suppressStartupRecoveryOffer: true,
                loadDocumentRecentFilesStore: () => RecentFilesStore.Load(PathFor("recent.json")),
                promptSaveChangesAsync: _ => Task.FromResult(SaveChangesPrompt.DontSave),
                createAutosaveSession: ports =>
                {
                    var session = new FreeWAutosaveSession(ports, _store, "custom-style-" + Guid.NewGuid().ToString("N"));
                    _autosaves.Add(session); return session;
                }) { Width = 1600, Height = 1000 };
            window.Show(); Pump(); return window;
        }
        public async Task Open(MainWindow window, string name, string title)
        {
            var document = DocumentEmbeddedFontTests.Document(); document.Blocks.Clear();
            var run = DocumentEmbeddedFontTests.Formatting() with { FontSizePt = 12, ColorHex = "#000000" };
            document.Styles["Original"] = new DocumentStyle { Id = "Original", Name = "Original", Run = run };
            document.Styles[ExistingStyle] = new DocumentStyle { Id = ExistingStyle, Name = "Custom A", BasedOnStyleId = "Original", Run = run, QuickFormat = true };
            foreach (var text in new[] { "FIRST_TARGET", "SECOND_TARGET", "HISTORY_TARGET" })
                document.Blocks.Add(new Paragraph { StyleId = "Original", Runs = { new Run(text, DocumentEmbeddedFontTests.Formatting()) } });
            document.Blocks.Add(new Paragraph { Runs = { Run.FootnoteReference(47) } });
            document.Footnotes[47] = new Footnote(47) { Content = { new Paragraph { StyleId = "Original", Runs = { new Run("NOTE_TARGET", DocumentEmbeddedFontTests.Formatting()) } } } };
            document.Header = new HeaderFooter(title + " HEADER"); document.Footer = new HeaderFooter(title + " FOOTER"); document.Properties.Title = title;
            var path = PathFor(name); DocxSnapshotCodec.Write(document, path);
            (await Files(window).OpenPathAsync(path, suppressRecentFiles: true)).Succeeded.Should().BeTrue(); Pump();
            Owner(window).Document.Should().BeSameAs(window.Editor.Document); window.Editor.Document.Properties.Title.Should().Be(title);
            Owner(window).IsDirty.Should().BeFalse("an ordinary fresh Open establishes its own clean baseline");
        }
        public MainWindow OpenPeer(MainWindow source)
        {
            typeof(MainWindow).GetMethod("OpenNewWindow", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(source, null);
            Pump(); return _windows.Single(window => !ReferenceEquals(window, source));
        }
        public void Pump()
        {
            foreach (var window in _windows.Where(window => window.IsVisible)) window.UpdateLayout(); Dispatcher.UIThread.RunJobs();
        }
        public async ValueTask DisposeAsync()
        {
            try
            {
                foreach (var window in _windows.AsEnumerable().Reverse())
                {
                    foreach (var child in window.OwnedWindows.ToArray()) child.Close();
                    if (!window.IsVisible) continue;
                    window.Close(); var deadline = DateTime.UtcNow.AddSeconds(5);
                    while (window.IsVisible && DateTime.UtcNow < deadline) { Pump(); await Task.Delay(5); }
                    window.IsVisible.Should().BeFalse();
                }
            }
            finally
            {
                _observe.Dispose(); global::Avalonia.Application.Current!.Styles.Remove(_theme);
                foreach (var autosave in _autosaves) autosave.Dispose(); Directory.Delete(_directory, recursive: true);
            }
        }
    }
    private sealed class NoPrinterService : IPlatformPrintService
    {
        public bool IsSupported => false;
        public Task<PrinterDiscoveryResult> DiscoverAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(new PrinterDiscoveryResult(PrinterDiscoveryStatus.NoPrinters, [], null));
        public Task<PrintSubmissionResult> SubmitAsync(string pdfPath, PrintSelection selection, CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("Style admission controls do not submit print jobs.");
    }
}
