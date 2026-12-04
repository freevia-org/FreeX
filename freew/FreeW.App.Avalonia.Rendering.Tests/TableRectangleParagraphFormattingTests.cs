using System.Globalization;
using System.Runtime.ExceptionServices;
using System.Text.Json;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Presenters;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Free.Shared.AppServices;
using Free.Shared.Ribbon.Avalonia;
using FreeW.App.Avalonia.Editing;
using FreeW.App.Presentation.Dialogs;
using FreeW.App.Presentation.Options;
using FreeW.Core.Model;
using TextAlignment = FreeW.Core.Model.TextAlignment;
using ContentControl = FreeW.Core.Model.ContentControl;

namespace FreeW.App.Avalonia.Rendering.Tests;

/// <summary>Normal-app body table rectangles; canonical merged cells retain their source owners.</summary>
public sealed class TableRectangleParagraphFormattingTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(EmbeddedFontSkiaApp).Assembly);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task RibbonAlignmentAndSpacingCoverEveryDirectParagraphInCanonicalCells(bool merged) => InWindow(window =>
    {
        var fixture = Create(merged); Select(window, fixture); var editor = window.Editor;
        var before = Snapshot(fixture.Document); var raw = Raw(fixture.All); var untouched = RawFormatting(fixture.Unselected);
        var formats = fixture.Selected.Select(p => p.Formatting).ToArray(); var changes = 0;
        editor.DocumentChanged += () => changes++;
        ClickParagraphCommand(window, "freew.align-center");
        fixture.Selected.Select(p => p.Formatting).Should().Equal(formats.Select(f => f with { Alignment = TextAlignment.Center, AlignmentIsSet = true }));
        changes.Should().Be(1); Raw(fixture.All).Should().Be(raw); RawFormatting(fixture.Unselected).Should().Be(untouched);
        var aligned = Snapshot(fixture.Document);
        editor.Undo(); Pump(); Snapshot(fixture.Document).Should().Be(before); editor.CanUndo.Should().BeFalse();
        editor.Redo(); Pump(); Snapshot(fixture.Document).Should().Be(aligned); editor.CanRedo.Should().BeFalse();
        SelectCells(window, fixture); ClickParagraphCommand(window, "freew.space-before-toggle");
        fixture.Selected.Select(p => p.Formatting).Should().Equal(formats.Select(f => f with { Alignment = TextAlignment.Center, AlignmentIsSet = true, SpaceBeforePt = 0, SpaceBeforeIsSet = true }));
        Raw(fixture.All).Should().Be(raw); RawFormatting(fixture.Unselected).Should().Be(untouched);
        var spaced = Snapshot(fixture.Document);
        editor.Undo(); Pump(); Snapshot(fixture.Document).Should().Be(aligned);
        editor.Undo(); Pump(); Snapshot(fixture.Document).Should().Be(before); editor.CanUndo.Should().BeFalse();
        editor.Redo(); editor.Redo(); Pump(); Snapshot(fixture.Document).Should().Be(spaced); editor.CanRedo.Should().BeFalse();
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task RectangleDialogChangesOnlyEditedFieldsAcrossMixedDirectValues(bool merged) => InWindow(window =>
    {
        var fixture = Create(merged); Select(window, fixture); var editor = window.Editor;
        var before = Snapshot(fixture.Document); var raw = Raw(fixture.All); var untouched = RawFormatting(fixture.Unselected);
        var original = fixture.Selected.Select(p => p.Formatting).ToArray(); original.Select(f => f.IndentLeftPt).Distinct().Should().HaveCountGreaterThan(1);
        var dialog = OpenParagraphDialog(window); AssertSeeds(dialog, original[0]); SetFields(dialog); Accept(dialog);
        fixture.Selected.Select(p => p.Formatting).Should().Equal(original.Select(f => f with
            { IndentLeftPt = 42, IndentLeftIsSet = true, SpaceBeforePt = 14, SpaceBeforeIsSet = true }));
        Raw(fixture.All).Should().Be(raw); RawFormatting(fixture.Unselected).Should().Be(untouched);
        var after = Snapshot(fixture.Document); editor.Undo(); Pump(); Snapshot(fixture.Document).Should().Be(before);
        editor.CanUndo.Should().BeFalse(); editor.Redo(); Pump(); Snapshot(fixture.Document).Should().Be(after); editor.CanRedo.Should().BeFalse();
    });

    [Theory]
    [InlineData("lock")]
    [InlineData("selection")]
    public Task DelayedDialogRefusesALateLockOrDifferentRectangleWithoutClearingRedo(string change) => InWindow(window =>
    {
        var fixture = Create(false); LoadWithRedo(window, fixture); SelectCells(window, fixture);
        var dialog = OpenParagraphDialog(window); SetFields(dialog);
        if (change == "lock") fixture.Table.Rows[1].Cells[1].CellContentControl = new(new ContentControl(
            ContentControlKind.RichText, LockMode: ContentControlLockMode.ContentLocked));
        else window.Editor.SetCellBlockSelection(1, 0, 0, 0, 0);
        var before = Snapshot(fixture.Document); Accept(dialog); Snapshot(fixture.Document).Should().Be(before);
        window.Editor.CanUndo.Should().BeFalse(); window.Editor.CanRedo.Should().BeTrue();
        window.Editor.Redo(); Pump(); ((Paragraph)fixture.Document.Blocks[0]).PlainText.Should().StartWith("HISTORY_EDIT");
    });

    [Theory]
    [InlineData("table")]
    [InlineData("row")]
    [InlineData("cell")]
    public Task DelayedRectangleDialogRefusesForeignContainersPreservingAllParagraphObjects(string container) => InWindow(window =>
    {
        var fixture = Create(false); LoadWithRedo(window, fixture); SelectCells(window, fixture);
        var dialog = OpenParagraphDialog(window); SetFields(dialog); var table = fixture.Table;
        var old = container == "table" ? (object)table : container == "row" ? table.Rows[0] : table.Rows[0].Cells[0];
        var oldRaw = JsonSerializer.Serialize(old, old.GetType());
        if (container == "table")
        {
            var foreign = Table.Create(2, 3);
            for (var r = 0; r < 2; r++) for (var c = 0; c < 3; c++)
            { foreign.Rows[r].Cells[c].Paragraphs.Clear(); foreign.Rows[r].Cells[c].Paragraphs.AddRange(table.Rows[r].Cells[c].Paragraphs); }
            fixture.Document.Blocks[1] = foreign;
        }
        else if (container == "row")
        {
            var foreign = new TableRow(); foreign.Cells.AddRange(table.Rows[0].Cells); table.Rows[0] = foreign;
        }
        else
        {
            var foreign = new TableCell(); foreign.Paragraphs.AddRange(table.Rows[0].Cells[0].Paragraphs); table.Rows[0].Cells[0] = foreign;
        }
        var before = Snapshot(fixture.Document); var raw = Raw(fixture.All);
        Accept(dialog); Snapshot(fixture.Document).Should().Be(before); Raw(fixture.All).Should().Be(raw);
        JsonSerializer.Serialize(old, old.GetType()).Should().Be(oldRaw);
        window.Editor.CanUndo.Should().BeFalse(); window.Editor.CanRedo.Should().BeTrue();
        window.Editor.Redo(); Pump(); ((Paragraph)fixture.Document.Blocks[0]).PlainText.Should().StartWith("HISTORY_EDIT");
    });

    [Fact]
    public Task UneditedMixedRectangleDialogPreservesEveryValueAndPendingRedo() => InWindow(window =>
    {
        var fixture = Create(false); LoadWithRedo(window, fixture); SelectCells(window, fixture);
        var before = Snapshot(fixture.Document); var dialog = OpenParagraphDialog(window); Accept(dialog);
        Snapshot(fixture.Document).Should().Be(before); window.Editor.CanUndo.Should().BeFalse(); window.Editor.CanRedo.Should().BeTrue();
        window.Editor.Redo(); Pump(); ((Paragraph)fixture.Document.Blocks[0]).PlainText.Should().StartWith("HISTORY_EDIT");
    });

    [Theory]
    [InlineData("freew.bullets", ListKind.Bullet)]
    [InlineData("freew.numbering", ListKind.Number)]
    [InlineData("freew.multilevel-preset-1", ListKind.MultiLevel)]
    public Task RectangleListCommandsVisitAllParagraphsAndNumberingRestartsOnlyTheFirst(string command, ListKind kind) => InWindow(window =>
    {
        var fixture = Create(false); Select(window, fixture); var before = Snapshot(fixture.Document); var raw = Raw(fixture.All);
        var untouched = RawFormatting(fixture.Unselected);
        if (kind == ListKind.MultiLevel) ClickMultilevelItem(window, command); else ClickParagraphCommand(window, command);
        fixture.Selected.Should().OnlyContain(p => p.Formatting.ListKind == kind);
        if (kind == ListKind.Number)
        {
            fixture.Selected.Select(p => p.Formatting.ListStartOverride).Should().Equal(new int?[] { 1, null, null, null, null, null, null, null });
            var markers = FreeW.App.Presentation.Editing.TableCellListMarkerPlanner.Build(fixture.Document);
            fixture.Selected.Select(p => markers[p].MarkerText).Should().Equal("1.", "2.", "3.", "4.", "5.", "6.", "7.", "8.");
        }
        Raw(fixture.All).Should().Be(raw); RawFormatting(fixture.Unselected).Should().Be(untouched);
        var after = Snapshot(fixture.Document); window.Editor.Undo(); Pump(); Snapshot(fixture.Document).Should().Be(before);
        window.Editor.CanUndo.Should().BeFalse(); window.Editor.Redo(); Pump(); Snapshot(fixture.Document).Should().Be(after);
    });

    [Fact]
    public Task NestedTablesInsideTheRectangleAreFormattedWithAllDirectParagraphsAndOneHistory() => InWindow(window =>
    {
        var fixture = CreateNested(); var outer = fixture.Table.Rows[0].Cells[0];
        var nested = outer.NestedTables.Single(); var grandchild = nested.Rows[0].Cells[0].NestedTables.Single();
        Select(window, fixture); var editor = window.Editor; var before = Snapshot(fixture.Document);
        var raw = Raw(fixture.All); var untouched = RawFormatting(fixture.Unselected);
        var original = fixture.Selected.Select(p => p.Formatting).ToArray();
        ClickParagraphCommand(window, "freew.align-center");
        fixture.Selected.Select(p => p.Formatting).Should().Equal(original.Select(f => f with { Alignment = TextAlignment.Center, AlignmentIsSet = true }));
        var aligned = Snapshot(fixture.Document); editor.Undo(); Pump(); Snapshot(fixture.Document).Should().Be(before);
        editor.CanUndo.Should().BeFalse(); editor.Redo(); Pump(); Snapshot(fixture.Document).Should().Be(aligned);
        SelectCells(window, fixture); var dialog = OpenParagraphDialog(window); SetFields(dialog); Accept(dialog);
        fixture.Selected.Select(p => p.Formatting).Should().Equal(original.Select(f => f with
            { Alignment = TextAlignment.Center, AlignmentIsSet = true, IndentLeftPt = 42, IndentLeftIsSet = true, SpaceBeforePt = 14, SpaceBeforeIsSet = true }));
        Raw(fixture.All).Should().Be(raw); RawFormatting(fixture.Unselected).Should().Be(untouched);
        outer.NestedTables.Single().Should().BeSameAs(nested); outer.NestedTableParagraphOffsets.Should().Equal(1);
        nested.Rows[0].Cells[0].NestedTables.Single().Should().BeSameAs(grandchild);
        nested.Rows[0].Cells[0].NestedTableParagraphOffsets.Should().Equal(1);
        var edited = Snapshot(fixture.Document); editor.Undo(); Pump(); Snapshot(fixture.Document).Should().Be(aligned);
        editor.Undo(); Pump(); Snapshot(fixture.Document).Should().Be(before); editor.CanUndo.Should().BeFalse();
        editor.Redo(); editor.Redo(); Pump(); Snapshot(fixture.Document).Should().Be(edited); editor.CanRedo.Should().BeFalse();
    });

    [Theory]
    [InlineData("lock")]
    [InlineData("nested-table")]
    public Task NestedOwnershipOrLockChangesRefuseTheWholeRectangleAndPreserveRedo(string change) => InWindow(window =>
    {
        var fixture = CreateNested(); LoadWithRedo(window, fixture); SelectCells(window, fixture);
        var outer = fixture.Table.Rows[0].Cells[0]; var nested = outer.NestedTables.Single();
        var dialog = OpenParagraphDialog(window); SetFields(dialog);
        if (change == "lock") nested.Rows[0].Cells[1].CellContentControl = new(new ContentControl(
            ContentControlKind.RichText, LockMode: ContentControlLockMode.ContentLocked));
        else
        {
            var foreign = new Table(); foreign.Rows.AddRange(nested.Rows); outer.NestedTables[0] = foreign;
        }
        var before = Snapshot(fixture.Document); var raw = Raw(fixture.All); Accept(dialog);
        Snapshot(fixture.Document).Should().Be(before); Raw(fixture.All).Should().Be(raw);
        window.Editor.CanUndo.Should().BeFalse(); window.Editor.CanRedo.Should().BeTrue();
        window.Editor.Redo(); Pump(); ((Paragraph)fixture.Document.Blocks[0]).PlainText.Should().StartWith("HISTORY_EDIT");
    });

    private static Fixture CreateNested()
    {
        var fixture = Create(false); var outer = fixture.Table.Rows[0].Cells[0];
        var nested = Table.Create(1, 2); var grandchild = Table.Create(1, 1);
        var a = NestedParagraph("nested before", 21); var b = NestedParagraph("nested after", 22);
        var c = NestedParagraph("nested second cell", 23); var d = NestedParagraph("grandchild", 24);
        nested.Rows[0].Cells[0].Paragraphs.Clear(); nested.Rows[0].Cells[0].Paragraphs.AddRange([a, b]);
        nested.Rows[0].Cells[1].Paragraphs.Clear(); nested.Rows[0].Cells[1].Paragraphs.Add(c);
        grandchild.Rows[0].Cells[0].Paragraphs.Clear(); grandchild.Rows[0].Cells[0].Paragraphs.Add(d);
        nested.Rows[0].Cells[0].NestedTables.Add(grandchild); nested.Rows[0].Cells[0].NestedTableParagraphOffsets.Add(1);
        outer.NestedTables.Add(nested); outer.NestedTableParagraphOffsets.Add(1);
        // Actual source order is outer p, nested p/table/p plus its next cell, outer p, remaining cells.
        fixture = fixture with { Selected = new[] { outer.Paragraphs[0], a, d, b, c, outer.Paragraphs[1] }
            .Concat(fixture.Selected.Skip(2)).ToArray() };
        return fixture;
    }

    private static Paragraph NestedParagraph(string text, int indent)
    {
        var format = DocumentEmbeddedFontTests.Formatting();
        var paragraph = new Paragraph { StyleId = "NestedSource", MarkFormatting = format with { Italic = true },
            Formatting = ParagraphFormatting.Default with { IndentLeftPt = indent, IndentLeftIsSet = true,
                SpaceBeforePt = 3, SpaceBeforeIsSet = true } };
        paragraph.Runs.Add(new Run(text, format));
        paragraph.Runs.Add(new Run("cached-source", format) { FieldKind = RunFieldKind.PageNumber });
        paragraph.Runs.Add(new Run("literal", format with { Bold = true }) { StyleId = "NestedCharacter" });
        return paragraph;
    }

    private sealed record Fixture(TextDocument Document, Table Table, Paragraph[] Selected, Paragraph[] Unselected)
    {
        public Paragraph[] All => Selected.Concat(Unselected).ToArray();
    }
    private static Fixture Create(bool merged)
    {
        var doc = DocumentEmbeddedFontTests.Document(); doc.Blocks.Clear();
        var format = DocumentEmbeddedFontTests.Formatting();
        var body = new Paragraph(); body.Runs.Add(new Run("BODY_SENTINEL body tail", format)); doc.Blocks.Add(body);
        var table = Table.Create(2, 3); doc.Blocks.Add(table);
        for (var r = 0; r < 2; r++) for (var c = 0; c < 3; c++)
        {
            var cell = table.Rows[r].Cells[c]; cell.Paragraphs.Clear();
            for (var index = 0; index < 2; index++)
            {
                var n = 1 + r * 6 + c * 2 + index;
                var paragraph = new Paragraph { StyleId = $"CellStyle{n}", MarkFormatting = format with { Italic = n % 2 == 0 },
                    Formatting = ParagraphFormatting.Default with { IndentLeftPt = n, IndentLeftIsSet = true,
                        IndentRightPt = n + 2, IndentRightIsSet = true, SpaceBeforePt = n + 1, SpaceBeforeIsSet = true,
                        SpaceAfterPt = n + 3, SpaceAfterIsSet = true, LineSpacing = 1 + n / 10.0, LineSpacingIsSet = true,
                        KeepWithNext = n % 2 == 0, ContextualSpacing = n % 2 == 0 ? null : true } };
                paragraph.Runs.Add(new Run($"cell {r} {c} paragraph {index} ", format));
                paragraph.Runs.Add(new Run("cached-source", format) { FieldKind = RunFieldKind.PageNumber });
                paragraph.Runs.Add(new Run(" literal", format with { Bold = true }) { StyleId = "RawCharacterStyle" });
                cell.Paragraphs.Add(paragraph);
            }
        }
        if (merged)
        {
            table.Rows[0].Cells[0].GridSpan = 2; table.Rows[0].Cells[0].VerticalMerge = VerticalMergeState.Restart;
            table.Rows[1].Cells[0].GridSpan = 2; table.Rows[1].Cells[0].VerticalMerge = VerticalMergeState.Continue;
            table.Rows[0].Cells.RemoveAt(1); table.Rows[1].Cells.RemoveAt(1);
        }
        var selected = merged ? table.Rows[0].Cells[0].Paragraphs.ToArray()
            : table.Rows.SelectMany(row => row.Cells.Take(2)).SelectMany(cell => cell.Paragraphs).ToArray();
        var all = table.Rows.SelectMany(row => row.Cells).SelectMany(cell => cell.Paragraphs).Prepend(body).ToArray();
        return new(doc, table, selected, all.Where(p => !selected.Contains(p)).ToArray());
    }
    private static void Select(MainWindow window, Fixture fixture)
    { window.Editor.LoadDocument(fixture.Document); window.UpdateLayout(); Pump(); SelectCells(window, fixture); }
    private static void SelectCells(MainWindow window, Fixture fixture)
    {
        window.Editor.SetCellBlockSelection(1, 1, 1, 0, 0); Focus(window, window.Editor);
        window.Editor.SelectedCellRange.Should().Be((1, 0, 0, 1, 1));
        window.Editor.CellCaretInfo.Should().BeNull(); window.Editor.CanFormatParagraphSelection.Should().BeTrue();
        fixture.Selected.Should().NotBeEmpty();
    }
    private static void LoadWithRedo(MainWindow window, Fixture fixture)
    {
        window.Editor.LoadDocument(fixture.Document); window.UpdateLayout(); Pump();
        window.Editor.FindNext("BODY_SENTINEL").Should().BeTrue(); window.Editor.InsertText("HISTORY_EDIT"); window.Editor.Undo(); Pump();
        window.Editor.CanUndo.Should().BeFalse(); window.Editor.CanRedo.Should().BeTrue();
    }
    private static string Snapshot(TextDocument document) => JsonSerializer.Serialize(document.Blocks.Cast<object>().ToArray());
    private static string Raw(IEnumerable<Paragraph> paragraphs) => JsonSerializer.Serialize(paragraphs.Select(p => new
        { p.StyleId, p.MarkFormatting, Runs = p.Runs.ToArray(), Bookmarks = p.BookmarkBoundaries.ToArray() }));
    private static string RawFormatting(IEnumerable<Paragraph> paragraphs) => JsonSerializer.Serialize(paragraphs.Select(p => p.Formatting));
    private static ParagraphDialog OpenParagraphDialog(MainWindow window)
    { ClickParagraphCommand(window, "freew.paragraph-dialog"); window.UpdateLayout(); Pump(); return Owned<ParagraphDialog>(window); }
    private static readonly string[] FieldIds =
        ["paragraph-left-indent", "paragraph-right-indent", "paragraph-space-before", "paragraph-space-after", "paragraph-line-spacing"];
    private static TextBox Field(ParagraphDialog dialog, string id)
    {
        var field = dialog.GetLogicalDescendants().OfType<TextBox>().Distinct<TextBox>(ReferenceEqualityComparer.Instance)
            .Single(box => AutomationProperties.GetAutomationId(box) == id);
        field.IsVisible.Should().BeTrue(); field.IsEnabled.Should().BeTrue(); return field;
    }
    private static void AssertSeeds(ParagraphDialog dialog, ParagraphFormatting formatting)
    {
        var seed = ParagraphBreaksDialogPlanner.BuildInitialState(formatting, CultureInfo.CurrentCulture);
        FieldIds.Select(id => Field(dialog, id).Text).Should().Equal(seed.LeftText, seed.RightText, seed.SpaceBeforeText, seed.SpaceAfterText, seed.LineSpacingText);
    }
    private static void SetFields(ParagraphDialog dialog)
    { Field(dialog, "paragraph-left-indent").Text = "42"; Field(dialog, "paragraph-space-before").Text = "14"; }
    private static void Accept(ParagraphDialog dialog)
    {
        var ok = dialog.GetLogicalDescendants().OfType<Button>().Distinct<Button>(ReferenceEqualityComparer.Instance).Single(button => button.IsDefault);
        ok.IsVisible.Should().BeTrue(); ok.IsEnabled.Should().BeTrue(); ok.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump(); dialog.IsVisible.Should().BeFalse();
    }
    private static void Focus(MainWindow window, DocumentView editor)
    {
        editor.IsVisible.Should().BeTrue(); editor.IsEnabled.Should().BeTrue(); TopLevel.GetTopLevel(editor).Should().BeSameAs(window);
        editor.Focus().Should().BeTrue(); Pump(); window.FocusManager!.GetFocusedElement().Should().BeSameAs(editor);
    }
    private static void ClickParagraphCommand(MainWindow window, string command)
    {
        SelectTab(window, "home", "H");
        if (window.GetVisualDescendants().OfType<Button>()
            .SingleOrDefault(item => Equals(item.Tag, command) && item.IsVisible) is { } button)
        {
            TopLevel.GetTopLevel(button).Should().BeSameAs(window); button.IsVisible.Should().BeTrue();
            button.IsEnabled.Should().BeTrue("the rectangular table selection must be an eligible paragraph target");
            button.Focus().Should().BeTrue(); button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump(); return;
        }
        var anchor = window.GetVisualDescendants().OfType<Button>()
            .Single(item => Equals(item.Tag, "collapsed:paragraph") && item.IsVisible);
        anchor.IsEnabled.Should().BeTrue(); anchor.Focus().Should().BeTrue();
        var flyout = anchor.Flyout.Should().BeOfType<MenuFlyout>().Which;
        flyout.ShowAt(anchor); Pump(); window.UpdateLayout(); Pump(); flyout.IsOpen.Should().BeTrue();
        try
        {
            var item = flyout.Items.OfType<MenuItem>().Single(control => Equals(control.Tag, command));
            item.IsVisible.Should().BeTrue(); TopLevel.GetTopLevel(item).Should().NotBeNull();
            item.IsEnabled.Should().BeTrue("the rectangular table selection must not fall back to the body");
            item.Focus().Should().BeTrue(); item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        }
        finally { flyout.Hide(); }
        Pump();
    }
    private static void ClickMultilevelItem(MainWindow window, string command)
    {
        SelectTab(window, "home", "H"); MenuFlyout flyout; MenuItem? parent = null;
        if (window.GetVisualDescendants().OfType<Button>().SingleOrDefault(item => Equals(item.Tag, "freew.multilevel-list") && item.IsVisible) is { } anchor)
        {
            anchor.IsEnabled.Should().BeTrue(); anchor.Focus().Should().BeTrue(); TopLevel.GetTopLevel(anchor).Should().BeSameAs(window);
            flyout = anchor.Flyout.Should().BeOfType<MenuFlyout>().Which; flyout.ShowAt(anchor); Pump(); window.UpdateLayout(); Pump();
        }
        else
        {
            var collapsed = window.GetVisualDescendants().OfType<Button>().Single(item => Equals(item.Tag, "collapsed:paragraph") && item.IsVisible);
            collapsed.IsEnabled.Should().BeTrue(); collapsed.Focus().Should().BeTrue(); TopLevel.GetTopLevel(collapsed).Should().BeSameAs(window);
            flyout = collapsed.Flyout.Should().BeOfType<MenuFlyout>().Which; flyout.ShowAt(collapsed); Pump(); window.UpdateLayout(); Pump();
            parent = flyout.Items.OfType<MenuItem>().Single(item => Equals(item.Tag, "freew.multilevel-list"));
            parent.IsVisible.Should().BeTrue(); parent.IsEnabled.Should().BeTrue(); parent.IsSubMenuOpen = true; Pump(); window.UpdateLayout(); Pump(); parent.IsSubMenuOpen.Should().BeTrue();
        }
        flyout.IsOpen.Should().BeTrue();
        try
        {
            var item = (parent is null ? flyout.Items.OfType<MenuItem>() : parent.Items.OfType<MenuItem>()).Single(control => Equals(control.Tag, command));
            item.IsVisible.Should().BeTrue(); item.IsEnabled.Should().BeTrue(); TopLevel.GetTopLevel(item).Should().NotBeNull(); item.Focus().Should().BeTrue();
            item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        }
        finally { if (parent is not null) parent.IsSubMenuOpen = false; flyout.Hide(); }
        Pump(); window.UpdateLayout(); Pump();
    }
    private static void SelectTab(MainWindow window, string id, string keyTip)
    {
        var tabs = window.GetVisualDescendants().OfType<TabControl>().Single(control => control.Items.OfType<TabItem>().Any(item => Equals(item.Tag, id)));
        tabs.ApplyTemplate(); var items = tabs.GetVisualDescendants().OfType<ItemsPresenter>().Single(item => item.Name == "PART_ItemsPresenter");
        items.ApplyTemplate(); Pump(); window.UpdateLayout(); Pump();
        AvaloniaRibbonRenderer.TryActivateTopLevelKeyTip(tabs, keyTip).Should().BeTrue(); Pump(); window.UpdateLayout(); Pump();
        var selected = tabs.Items.OfType<TabItem>().Single(item => Equals(item.Tag, id)); tabs.SelectedItem.Should().BeSameAs(selected);
        selected.Content.Should().BeAssignableTo<Control>().Which.IsVisible.Should().BeTrue();
    }
    private static T Owned<T>(MainWindow window) where T : Window
    {
        var dialog = window.OwnedWindows.OfType<T>().Should().ContainSingle().Which;
        dialog.IsVisible.Should().BeTrue(); dialog.Owner.Should().BeSameAs(window); return dialog;
    }
    private static void Pump() => Dispatcher.UIThread.RunJobs();
    private static Task InWindow(Action<MainWindow> action) => Session.Dispatch(() =>
    {
        var application = global::Avalonia.Application.Current ?? throw new InvalidOperationException("The normal Skia test app must be initialized.");
        var prior = application.Styles.ToArray(); var normal = prior; var fluent = new FluentTheme();
        MainWindow? window = null; Exception? primary = null; var cleanup = new List<Exception>(); application.Styles.Add(fluent);
        try
        {
            application.TryGetResource(typeof(TabControl), application.ActualThemeVariant, out var theme).Should().BeTrue(); theme.Should().BeOfType<ControlTheme>();
            window = new MainWindow([], new FreeWOptions(), new InMemoryApplicationOptionsStore<FreeWOptions>(), promptSaveChangesAsync: _ => Task.FromResult(SaveChangesPrompt.DontSave), suppressStartupRecoveryOffer: true)
            { Width = 1920, Height = 1100 };
            window.Show(); Pump(); window.UpdateLayout(); Pump(); window.IsVisible.Should().BeTrue();
            normal = application.Styles.Where(style => !ReferenceEquals(style, fluent)).ToArray(); normal.Take(prior.Length).Should().Equal(prior);
            action(window);
        }
        catch (Exception error) { primary = error; }
        finally
        {
            if (window is not null)
            {
                foreach (var child in window.OwnedWindows.ToArray()) { try { child.Close(); } catch (Exception error) { cleanup.Add(error); } }
                try { window.Close(); Pump(); } catch (Exception error) { cleanup.Add(error); }
            }
            try { application.Styles.Remove(fluent).Should().BeTrue(); } catch (Exception error) { cleanup.Add(error); }
            try { application.Styles.Should().Equal(normal); } catch (Exception error) { cleanup.Add(error); }
        }
        if (primary is not null && cleanup.Count > 0) throw new AggregateException("Table rectangle paragraph fixture and cleanup failed.", new[] { primary }.Concat(cleanup));
        if (primary is not null) ExceptionDispatchInfo.Capture(primary).Throw();
        if (cleanup.Count > 0) throw new AggregateException("Table rectangle paragraph fixture cleanup failed.", cleanup);
    }, CancellationToken.None);
}
