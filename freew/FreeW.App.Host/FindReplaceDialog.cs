using Free.Shared.AppServices;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using Free.Shared.Shell;
using FreeW.App.Presentation.Dialogs;
using FreeW.App.Host.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Host;

/// <summary>
/// A modeless Find &amp; Replace tool over the FreeW editing surface, modelled on Word's: special
/// (caret) codes, find/replace formatting with a summary line under each box, the Match prefix /
/// Match suffix / Ignore punctuation / Ignore white-space options, and a search that covers every
/// story. Match decisions are delegated to the shared planner (<see cref="FindReplaceDialogPlanner"/>
/// and <see cref="FindReplaceStoryPlanner"/>); this class only owns the native controls and the
/// TextPointer traversal of the body. Includes a Go To section that jumps to a heading (via
/// <see cref="DocumentOutline"/>) or to the document start/end. Opened with Ctrl+F / Ctrl+H.
/// </summary>
internal sealed partial class FindReplaceDialog : Free.Shared.Ribbon.Wpf.DialogWindow
{
    private static readonly FindReplaceDialogSurfaceSpec Surface = FindReplaceDialogPlanner.Surface;
    private readonly DocumentView _editor;
    private readonly TextBox _findBox = new() { MinWidth = Surface.Metrics.FieldMinWidth };
    private readonly TextBox _replaceBox = new() { MinWidth = Surface.Metrics.FieldMinWidth };
    private readonly TextBlock _findFormatSummary = NewFormatSummary();
    private readonly TextBlock _replaceFormatSummary = NewFormatSummary();
    private readonly Dictionary<FindReplaceOptionKind, CheckBox> _options = [];
    private readonly ComboBox _goToTarget = new() { MinWidth = Surface.Metrics.FieldMinWidth, Margin = new Thickness(0, 6, 0, 0) };
    private readonly TextBlock _status = new() { Foreground = Brushes.Gray, Margin = new Thickness(0, 6, 0, 0), TextWrapping = TextWrapping.Wrap };
    private readonly FindReplaceDialogText _text = new(UiText.Get);
    private readonly FindReplaceDialogSession _session;

    /// <summary>The clipboard's text for the <c>^c</c> (Clipboard Contents) code; null when it holds none or is busy.</summary>
    private static string? ReadClipboardText()
    {
        try
        {
            return Clipboard.ContainsText() ? Clipboard.GetText() : null;
        }
        catch (System.Runtime.InteropServices.COMException)
        {
            return null;
        }
    }

    public FindReplaceDialog(
        Window owner,
        DocumentView editor,
        FindReplaceOpenMode openMode = FindReplaceOpenMode.Find)
    {
        _editor = editor;
        _session = new FindReplaceDialogSession(
            new WpfFindReplaceCommandHost(editor, _text),
            openMode,
            FindReplaceDialogPlanner.ResolvePolicyText(UiText.Get),
            _text,
            () => editor.Model,
            ReadClipboardText);
        Owner = owner;
        Title = Surface.Title;
        Width = Surface.Metrics.WindowWidth;
        SizeToContent = SizeToContent.Height;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;

        AutomationProperties.SetAutomationId(_findBox, Surface.Field(FindReplaceDialogFieldKind.Find).AutomationId);
        AutomationProperties.SetAutomationId(_replaceBox, Surface.Field(FindReplaceDialogFieldKind.Replace).AutomationId);
        AutomationProperties.SetAutomationId(_goToTarget, Surface.GoToTargetAutomationId);
        AutomationProperties.SetAutomationId(_findFormatSummary, FindReplaceDialogPlanner.FindFormatSummaryAutomationId);
        AutomationProperties.SetAutomationId(_replaceFormatSummary, FindReplaceDialogPlanner.ReplaceFormatSummaryAutomationId);

        var grid = new Grid { Margin = new Thickness(Surface.Metrics.OuterMargin) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        AddRow(grid, Surface.Field(FindReplaceDialogFieldKind.Find).Label, _findBox);
        AddInFieldColumn(grid, _findFormatSummary);
        AddRow(grid, Surface.Field(FindReplaceDialogFieldKind.Replace).Label, _replaceBox);
        AddInFieldColumn(grid, _replaceFormatSummary);

        foreach (var choice in Surface.Options)
            AddOption(grid, choice.Kind, choice.AutomationId);

        // "Use wildcards", "Sounds like" and "Find all word forms" grey out the other options
        // (incompatible, mirrors Word); see FindReplaceDialogPlanner.IsOptionEnabled.
        foreach (var exclusive in new[]
                 {
                     FindReplaceOptionKind.UseWildcards,
                     FindReplaceOptionKind.SoundsLike,
                     FindReplaceOptionKind.FindAllWordForms,
                 })
        {
            _options[exclusive].Checked += (_, _) => ApplyOptionPolicy();
            _options[exclusive].Unchecked += (_, _) => ApplyOptionPolicy();
        }
        ApplyOptionPolicy();

        // Special / Format / No Formatting act on whichever box last had focus, as in Word.
        var tools = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 4, 0, 0) };
        tools.Children.Add(BuildSpecialButton());
        tools.Children.Add(MakeToolButton(
            _text.Get(FindReplaceTextId.FormatButton),
            FindReplaceDialogPlanner.FormatButtonAutomationId,
            (_, _) => ChooseFormat()));
        tools.Children.Add(MakeToolButton(
            _text.Get(FindReplaceTextId.NoFormattingButton),
            FindReplaceDialogPlanner.NoFormattingButtonAutomationId,
            (_, _) => ShowFormatState(_session.ClearFormat(LastFocusedField))));
        AddInFieldColumn(grid, tools);

        var buttons = new WrapPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, Surface.Metrics.ActionTopMargin, 0, 0) };
        foreach (var action in Surface.Actions)
            buttons.Children.Add(MakeButton(action.Kind == FindReplaceDialogActionKind.FindPrevious
                ? action with { Label = _text.Get(FindReplaceTextId.FindPreviousButton) } : action,
                (_, _) => { if (action.Kind == FindReplaceDialogActionKind.Close) Close(); else Execute(action.Kind); }));
        AddInFieldColumn(grid, buttons);

        var outer = new StackPanel();
        outer.Children.Add(grid);
        outer.Children.Add(BuildGoToSection());
        var statusHost = new Border { Margin = new Thickness(Surface.Metrics.OuterMargin, 0, Surface.Metrics.OuterMargin, 12), Child = _status };
        outer.Children.Add(statusHost);
        Content = outer;

        Loaded += (_, _) => ActivateFor(_session.State.OpenMode);
    }

    internal void ActivateFor(FindReplaceOpenMode openMode)
    {
        var state = _session.ActivateFor(openMode);
        DialogFocus.FocusAndSelect(state.OpenMode == FindReplaceOpenMode.Replace ? _replaceBox : _findBox);
    }

    // Track which text field was focused last so Special / Format act on the right box.
    private TextBox _lastFocusedBox = null!;

    private FindReplaceDialogFieldKind LastFocusedField =>
        ReferenceEquals(_lastFocusedBox, _replaceBox)
            ? FindReplaceDialogFieldKind.Replace
            : FindReplaceDialogFieldKind.Find;

    private UIElement BuildSpecialButton()
    {
        _lastFocusedBox = _findBox;
        _findBox.GotFocus += (_, _) => _lastFocusedBox = _findBox;
        _replaceBox.GotFocus += (_, _) => _lastFocusedBox = _replaceBox;

        var menu = new ContextMenu();
        var btn = new Button
        {
            Content = Surface.SpecialButtonLabel,
            HorizontalAlignment = HorizontalAlignment.Left,
            Padding = new Thickness(6, 3, 6, 3),
        };
        AutomationProperties.SetAutomationId(btn, Surface.SpecialButtonAutomationId);
        btn.Click += (_, _) =>
        {
            // Word offers a different list per box, and wildcard operators when wildcards are on.
            SyncSessionInput();
            menu.Items.Clear();
            foreach (var item in _session.BuildSpecialItems(LastFocusedField))
            {
                var entry = new MenuItem { Header = item.Label };
                var insertValue = item.Insert; // capture
                entry.Click += (_, _) => InsertSpecial(insertValue);
                menu.Items.Add(entry);
            }

            menu.PlacementTarget = btn;
            menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
            menu.IsOpen = true;
        };
        return btn;
    }

    private void InsertSpecial(string text)
    {
        var box = _lastFocusedBox ?? _findBox;
        var plan = _session.PlanSpecialInsertion(box.Text, box.CaretIndex, text);
        box.Text = plan.Text;
        box.CaretIndex = plan.CaretIndex;
        box.Focus();
    }

    private void ChooseFormat()
    {
        var field = LastFocusedField;
        if (FindFormatDialog.Choose(this, field, _session.FormatFor(field), _editor.Model, _text) is { } format)
            ShowFormatState(_session.SetFormat(field, format));
    }

    private void ShowFormatState(FindReplaceDialogState state)
    {
        ShowSummary(_findFormatSummary, state.FindFormatSummary);
        ShowSummary(_replaceFormatSummary, state.ReplaceFormatSummary);
    }

    private static void ShowSummary(TextBlock summary, string text)
    {
        summary.Text = text;
        summary.Visibility = text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private static TextBlock NewFormatSummary() => new()
    {
        Foreground = Brushes.Gray,
        TextWrapping = TextWrapping.Wrap,
        Margin = new Thickness(0, 2, 0, 0),
        Visibility = Visibility.Collapsed,
    };

    // The Go To section: a labelled combo of jump targets (document start/end + each heading) and a
    // Go button that jumps the caret/scroll there via DocumentView.BringBlockIntoView.
    private UIElement BuildGoToSection()
    {
        var panel = new StackPanel { Margin = new Thickness(Surface.Metrics.OuterMargin, 0, Surface.Metrics.OuterMargin, 0) };
        panel.Children.Add(new Separator { Margin = new Thickness(0, 0, 0, 6) });
        panel.Children.Add(new TextBlock { Text = Surface.GoToSectionLabel, FontWeight = FontWeights.SemiBold });

        var row = new Grid { Margin = new Thickness(0, 0, 0, 2) };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        Grid.SetColumn(_goToTarget, 0);
        row.Children.Add(_goToTarget);

        var goButton = MakeButton(Surface.GoToButtonLabel, (_, _) => GoTo(), Surface.GoToButtonAutomationId);
        Grid.SetColumn(goButton, 1);
        row.Children.Add(goButton);

        panel.Children.Add(row);
        _goToTarget.DropDownOpened += (_, _) => PopulateGoToTargets();
        PopulateGoToTargets();
        return panel;
    }

    private void PopulateGoToTargets()
    {
        var plan = _session.BuildGoToTargets(_editor.Model, _goToTarget.SelectedIndex);
        _goToTarget.ItemsSource = plan.Targets;
        _goToTarget.SelectedIndex = plan.SelectedIndex;
    }

    private void GoTo()
    {
        var plan = _session.PlanGoTo(
            _goToTarget.SelectedItem as FindReplaceGoToTarget,
            _editor.Model.Blocks.Count);
        if (plan is null)
            return;

        switch (plan.Kind)
        {
            case FindReplaceGoToTargetKind.DocumentStart:
                _editor.CaretPosition = _editor.Document.ContentStart;
                _editor.Document.ContentStart.Paragraph?.BringIntoView();
                _editor.Focus();
                break;
            case FindReplaceGoToTargetKind.DocumentEnd:
                _editor.CaretPosition = _editor.Document.ContentEnd;
                _editor.Document.ContentEnd.Paragraph?.BringIntoView();
                _editor.Focus();
                break;
            default:
                _editor.BringBlockIntoView(plan.BlockIndex);
                break;
        }

        _status.Text = _session.State.StatusText;
    }

    private static void AddRow(Grid grid, string label, UIElement field)
    {
        var row = grid.RowDefinitions.Count;
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var text = new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, Surface.Metrics.RowTopMargin, 8, 0) };
        Grid.SetRow(text, row);
        Grid.SetColumn(text, 0);
        grid.Children.Add(text);
        Grid.SetRow(field, row);
        Grid.SetColumn(field, 1);
        if (field is FrameworkElement fe)
            fe.Margin = new Thickness(0, Surface.Metrics.RowTopMargin, 0, 0);
        grid.Children.Add(field);
    }

    private void AddOption(Grid grid, FindReplaceOptionKind kind, string automationId)
    {
        var box = new CheckBox
        {
            Content = FindReplaceDialogPlanner.LabelFor(kind, _text),
            Margin = new Thickness(0, _options.Count == 0 ? 6 : 4, 0, 0),
        };
        AutomationProperties.SetAutomationId(box, automationId);
        _options[kind] = box;
        AddInFieldColumn(grid, box);
    }

    private static void AddInFieldColumn(Grid grid, UIElement element)
    {
        var row = grid.RowDefinitions.Count;
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        Grid.SetRow(element, row);
        Grid.SetColumn(element, 1);
        grid.Children.Add(element);
    }

    private static Button MakeButton(string content, RoutedEventHandler onClick, string automationId)
    {
        var button = new Button { Content = content, MinWidth = Surface.Metrics.ButtonMinWidth, Margin = new Thickness(6, 0, 0, 0), Padding = new Thickness(6, 3, 6, 3) };
        AutomationProperties.SetAutomationId(button, automationId);
        button.Click += onClick;
        return button;
    }

    private static Button MakeToolButton(string content, string automationId, RoutedEventHandler onClick)
    {
        var button = new Button { Content = content, Margin = new Thickness(6, 0, 0, 0), Padding = new Thickness(6, 3, 6, 3) };
        AutomationProperties.SetAutomationId(button, automationId);
        button.Click += onClick;
        return button;
    }

    private static Button MakeButton(FindReplaceDialogActionSpec action, RoutedEventHandler onClick) =>
        MakeButton(action.Label, onClick, action.AutomationId);

    private void Execute(FindReplaceDialogActionKind action) =>
        _status.Text = _session.Execute(action, ReadInput()).StatusText;

    private FindReplaceDialogState SyncSessionInput() =>
        _session.SetInput(ReadInput());

    private FindReplaceDialogInput ReadInput() =>
        new(
            _findBox.Text,
            _replaceBox.Text,
            IsChecked(FindReplaceOptionKind.MatchCase),
            IsChecked(FindReplaceOptionKind.WholeWord),
            IsChecked(FindReplaceOptionKind.UseWildcards),
            IsChecked(FindReplaceOptionKind.MatchPrefix),
            IsChecked(FindReplaceOptionKind.MatchSuffix),
            IsChecked(FindReplaceOptionKind.IgnorePunctuation),
            IsChecked(FindReplaceOptionKind.IgnoreWhiteSpace),
            IsChecked(FindReplaceOptionKind.SoundsLike),
            IsChecked(FindReplaceOptionKind.FindAllWordForms));

    private bool IsChecked(FindReplaceOptionKind kind) => _options[kind].IsChecked == true;

    private void ApplyOptionPolicy()
    {
        var state = SyncSessionInput();
        foreach (var (kind, box) in _options)
        {
            box.IsEnabled = state.IsOptionEnabled(kind);
            if (box.IsChecked == true && !state.IsOptionChecked(kind))
                box.IsChecked = false;
        }
    }

    private sealed class WpfFindReplaceCommandHost(DocumentView editor, FindReplaceDialogText text)
        : IFindReplaceDialogCommandHost
    {
        private const int MaxReplacements = 100_000;

        // Find Next has left the body: the match it is "on" lives in a header/footer, a note, a
        // comment or a text box, none of which the body RichTextBox can select. The walk continues
        // from _storyPosition until the stories run out, then wraps back to the top of the body.
        private FindReplaceStoryMatch? _storyMatch;
        private FindReplaceSearchRequest? _storyRequest;
        private FindReplaceStoryPosition? _storyPosition;

        // Find Next has reached text in a table nested inside a table cell: the surface hosts such a table
        // in a read-only editor the body editor can never select into, so, like a story, the match is
        // walked and replaced in the model (through the shared body planner) and reported in the status.
        private FindReplaceNestedMatch? _nestedMatch;
        private FindReplaceSearchRequest? _nestedRequest;
        private FindReplaceNestedPosition? _nestedPosition;

        // Find Next landed on a body match that has no text extent (a comment mark is a textless run, so
        // selecting it selects nothing): its haystack span, so a following Replace still acts on it.
        // _markCaret is where the caret sat in the haystack right after Find Next selected it: the surface
        // parks it past every textless run at that spot, so it can lie beyond the match's own span when
        // several objects are adjacent. The caret is "still on the mark" while it reads the same.
        private (int Start, int Length)? _markMatch;
        private FindReplaceSearchRequest? _markRequest;
        private int _markCaret;

        public string? LastMatchStatus { get; private set; }

        public bool FindNext(FindReplaceSearchRequest request)
        {
            LastMatchStatus = null;
            if (_reverseBody is { } cursor && cursor.Start.CompareTo(editor.Selection.Start) == 0
                && cursor.End.CompareTo(editor.Selection.End) == 0)
            {
                if (cursor.Sources.Any(source => !source.Owner.IsCurrent || source.Owner.Paragraph.PlainText != source.Raw)) return false;
                var match = cursor.Match;
                var block = match.Nested?.Block ?? match.Ordinary!.Value.Block;
                var resume = match.Nested is { } nested && Equals(_nestedRequest, request) ? nested.End : (FindReplaceNestedPosition?)null;
                var next = FindReplaceBodyPlanner.FindNextOrdered(editor.Model, request, block, match.Last, match.End,
                    match.LastMarkRun, resumeNested: resume);
                editor.ClearNestedFindCue();
                if (next is not null) return SelectCanonicalBody(request, next, null);
                if (SelectStory(request, null)) return true;
                next = FindReplaceBodyPlanner.FindNextOrdered(editor.Model, request, block, match.Last, match.End,
                    match.LastMarkRun, wrapped: true, resumeNested: resume);
                return next is not null && SelectCanonicalBody(request, next, null);
            }
            _reverseBody = null;
            editor.ClearNestedFindCue();
            return Advance(request);
        }

        private sealed record ReverseBodyState(FindReplaceBodyPlanner.OrderedMatch Match,
            IReadOnlyList<(ParagraphFormattingTarget Owner, string Raw)> Sources, TextPointer Start, TextPointer End);
        private ReverseBodyState? _reverseBody;
        private (TextPointer Start, TextPointer End)? _storySurfacePosition;

        public bool FindPrevious(FindReplaceSearchRequest request)
        {
            LastMatchStatus = null;
            var retained = _reverseBody is { } cursor && cursor.Start.CompareTo(editor.Selection.Start) == 0
                && cursor.End.CompareTo(editor.Selection.End) == 0 ? cursor : null;
            if (retained is not null && retained.Sources.Any(source => !source.Owner.IsCurrent || source.Owner.Paragraph.PlainText != source.Raw)) return false;
            if (_storySurfacePosition is { } storySurface
                && (storySurface.Start.CompareTo(editor.Selection.Start) != 0 || storySurface.End.CompareTo(editor.Selection.End) != 0))
                ClearStoryCursor();
            if (_storyMatch is { } oldStory && _storyRequest is { } oldRequest)
            {
                if (!FindReplaceStoryPlanner.IsCurrent(editor.Model, oldRequest, oldStory)) return false;
                if (SelectPreviousStory(request, oldStory.Beginning)) return true;
                ClearStoryCursor();
                return SelectPreviousOrderedBody(request, null, null, null, wrapped: false)
                    ?? SelectPreviousStory(request, null);
            }
            // Commit only a newly acquired native selection. A remembered match must keep its exact
            // canonical owners; exporting the surface is never a way to refresh a foreign owner.
            if (retained is null) editor.CommitToModel();
            editor.ClearNestedFindCue();
            var projection = Project(request);
            FindReplaceMatch? location = null;
            if (retained is null)
                location = editor.TryLocateTableCellFindMatch(editor.Selection.Start, editor.Selection.Start)
                    ?? editor.TryLocateBodyFindMatch(editor.Selection.Start, editor.Selection.Start);
            if (retained is null && location is null) return false;
            if (SelectPreviousOrderedBody(request, retained, location, projection, wrapped: false) is { } selected) return selected;
            if (SelectPreviousStory(request, null)) return true;
            return SelectPreviousOrderedBody(request, retained, location, projection, wrapped: true) ?? false;
        }

        private bool SelectPreviousStory(FindReplaceSearchRequest request, FindReplaceStoryPosition? before)
        {
            if (FindReplaceStoryPlanner.FindPrevious(editor.Model, request, before) is not { } match) return false;
            _reverseBody = null; _nestedMatch = null; _nestedRequest = null; _nestedPosition = null;
            _storyMatch = match; _storyRequest = request; _storyPosition = match.End;
            _storySurfacePosition = (editor.Selection.Start, editor.Selection.End);
            LastMatchStatus = FindReplaceStoryPlanner.DescribeMatch(match, text); return true;
        }

        // Null means the canonical walk is exhausted; false means its actual candidate could not
        // be selected. A refused candidate must not silently retarget another story or wrap.
        private bool? SelectPreviousOrderedBody(FindReplaceSearchRequest request, ReverseBodyState? retained,
            FindReplaceMatch? location, FindReplaceBodyProjection? projection, bool wrapped)
        {
            var block = retained?.Match.Nested?.Block ?? retained?.Match.Ordinary?.Block ?? location?.Block ?? int.MaxValue;
            var source = retained?.Match.First ?? (location is { } acquired ? ResolveOrdinarySource(acquired) : null);
            var offset = retained?.Match.Start ?? location?.Start ?? int.MaxValue;
            var beforeMark = retained?.Match.BeginningMarkRunIndex ?? int.MaxValue;
            FindReplaceNestedPosition? hay = retained?.Match.Nested is { } nested && Equals(_nestedRequest, request)
                ? nested.Beginning : null;
            var found = FindReplaceBodyPlanner.FindPreviousOrdered(editor.Model, request, block, source, offset,
                beforeMark, wrapped, hay);
            if (found is null) return null;
            return SelectCanonicalBody(request, found, projection);
        }

        private bool SelectCanonicalBody(FindReplaceSearchRequest request, FindReplaceBodyPlanner.OrderedMatch found,
            FindReplaceBodyProjection? projection)
        {
            projection ??= Project(request);
            if (found.Nested is { Path.Count: >= 2 } child)
            {
                _nestedMatch = child; _nestedRequest = request; _nestedPosition = child.End;
                LastMatchStatus = FindReplaceBodyPlanner.DescribeNested(child, text);
                RememberReverseBody(found); editor.RevealNestedFindMatch(child); return true;
            }
            if (editor.FindReplaceCanonicalEnd(found) is not { } limit) return false;
            var matches = FormattedTextSearch.FindAllBackward(projection.Segments, request.ToCriteria(), projection.OffsetOf(limit));
            var ascending = matches.Reverse().ToArray();
            foreach (var candidate in matches)
            {
                if (!projection.TryGetRange(candidate.Start, candidate.Length, out var from, out var to)) continue;
                var mapped = editor.TryLocateTableCellFindMatch(from, to) ?? editor.TryLocateBodyFindMatch(from, to);
                if (mapped is not { } address) continue;
                if (address.Length == 0)
                    address = FindReplaceBodyPlanner.WithMarkRun(editor.Model, request, address,
                        editor.CountEarlierObjectMatchesAtSameOffset(projection, ascending, candidate));
                if (!SameCanonicalMatch(found, address)) continue;
                ClearStoryCursor(); editor.Selection.Select(from, to); editor.Focus();
                _markMatch = null; _markRequest = null;
                if (editor.Selection.IsEmpty)
                { _markMatch = candidate; _markRequest = request; _markCaret = projection.OffsetOf(editor.CaretPosition); }
                _nestedRequest = request; RememberReverseBody(found); return true;
            }
            return false;
        }

        private FreeW.Core.Model.Paragraph? ResolveOrdinarySource(FindReplaceMatch match)
        {
            if (match.Block < 0 || match.Block >= editor.Model.Blocks.Count) return null;
            if (!match.IsInTableCell) return editor.Model.Blocks[match.Block] as FreeW.Core.Model.Paragraph;
            return editor.Model.Blocks[match.Block] is FreeW.Core.Model.Table table
                && match.TableRow is { } row && row >= 0 && row < table.Rows.Count
                && match.TableCol is { } column && TableGridProjection.StartingAt(table.Rows[row], column)?.Cell is { } cell
                && match.TableParagraphIndex is { } index && index >= 0 && index < cell.Paragraphs.Count ? cell.Paragraphs[index] : null;
        }

        private bool SameCanonicalMatch(FindReplaceBodyPlanner.OrderedMatch expected, FindReplaceMatch address)
        {
            if (!ReferenceEquals(ResolveOrdinarySource(address), expected.First) || address.Start != expected.Start) return false;
            var last = address.IsSpanning
                ? address.IsInTableCell ? ResolveOrdinarySource(address with { TableParagraphIndex = address.EndParagraphIndex })
                    : address.EndBlock is { } endBlock && endBlock >= 0 && endBlock < editor.Model.Blocks.Count
                        ? editor.Model.Blocks[endBlock] as FreeW.Core.Model.Paragraph : null
                : ResolveOrdinarySource(address);
            return ReferenceEquals(last, expected.Last)
                && (address.IsSpanning ? address.EndOffset : address.Start + address.Length) == expected.End
                && (expected.FirstMarkRun < 0 || address.MarkRunIndex == expected.FirstMarkRun);
        }

        private void RememberReverseBody(FindReplaceBodyPlanner.OrderedMatch match)
        {
            var sources = new List<(ParagraphFormattingTarget, string)>();
            var block = match.Nested?.Block ?? match.Ordinary!.Value.Block;
            if (editor.Model.Blocks[block] is FreeW.Core.Model.Table root)
            {
                var path = match.Nested?.Path;
                var ancestors = new List<(int RowIndex, int CellStartColumn, int NestedTableIndex)>();
                var table = root; int row; int column; FreeW.Core.Model.TableCell? cell;
                if (path is { Count: > 0 })
                {
                    for (var index = 0; index < path.Count - 1; index++)
                    {
                        var step = path[index]; var owner = table.Rows[step.Row].Cells[step.Cell];
                        var logicalColumn = TableGridProjection.ProjectRow(table.Rows[step.Row]).First(item => ReferenceEquals(item.Cell, owner)).StartColumn;
                        ancestors.Add((step.Row, logicalColumn, step.NestedIndex)); table = owner.NestedTables[step.NestedIndex];
                    }
                    var last = path[^1]; row = last.Row; cell = table.Rows[row].Cells[last.Cell];
                    column = TableGridProjection.ProjectRow(table.Rows[row]).First(item => ReferenceEquals(item.Cell, cell)).StartColumn;
                }
                else
                {
                    row = match.Ordinary!.Value.TableRow!.Value; column = match.Ordinary!.Value.TableCol!.Value;
                    cell = TableGridProjection.StartingAt(table.Rows[row], column)!.Value.Cell;
                }
                var first = cell.Paragraphs.IndexOf(match.First); var lastIndex = cell.Paragraphs.IndexOf(match.Last);
                if (first < 0 || lastIndex < first) throw new InvalidOperationException("The reverse Find lost its canonical cell source.");
                for (var index = first; index <= lastIndex; index++)
                    sources.Add((ParagraphFormattingTarget.ForCellPath(editor.Model, block, ancestors, row, column, index, cell.Paragraphs[index]), cell.Paragraphs[index].PlainText));
            }
            else
            {
                var last = editor.Model.Blocks.IndexOf(match.Last);
                for (var index = block; index <= last; index++)
                {
                    if (editor.Model.Blocks[index] is not FreeW.Core.Model.Paragraph paragraph) throw new InvalidOperationException("The reverse Find crosses a non-paragraph owner.");
                    sources.Add((ParagraphFormattingTarget.ForBody(editor.Model, index, paragraph), paragraph.PlainText));
                }
            }
            _reverseBody = new(match, sources.AsReadOnly(), editor.Selection.Start, editor.Selection.End);
        }

        public bool ReplaceNext(FindReplaceReplaceRequest request)
        {
            LastMatchStatus = null;
            editor.ClearNestedFindCue();
            var search = request.ToSearchRequest();
            if (!editor.RestrictEditingPolicy.Allows(RestrictEditingOperationKind.BodyTextEdit))
                return Advance(search);

            if (_storyMatch is { } story && Equals(_storyRequest, search))
            {
                editor.CommitToModel();
                if (FindReplaceStoryPlanner.IsCurrent(editor.Model, search, story))
                {
                    var replacement = FindReplaceStoryPlanner.PlanReplacement(
                        editor.Model, story, request, RevisionContext());
                    if (replacement.Command is { } command)
                        editor.Commands.Execute(command);
                    _storyPosition = replacement.Resume();
                }

                return Advance(search);
            }

            if (_nestedMatch is { } nested && Equals(_nestedRequest, search))
            {
                ReplaceNestedMatch(nested, request);
                return Advance(search);
            }

            var onMark = _markMatch is not null && Equals(_markRequest, search) && editor.Selection.IsEmpty;
            if (!editor.Selection.IsEmpty || onMark)
            {
                var projection = Project(search);
                (int Start, int Length) selected;
                if (onMark)
                {
                    // Find Next landed on a match with no text extent (a comment mark): the surface cannot
                    // select it, so the caret sitting on it is the selection.
                    var caret = projection.OffsetOf(editor.CaretPosition);
                    var (markStart, markLength) = _markMatch!.Value;
                    selected = CaretIsOnMark(caret, markStart, markLength)
                        ? FindReplaceDialogPlanner.FindAllInSegments(projection.Segments, search)
                            .FirstOrDefault(match => match.Start == markStart && match.Length == markLength)
                        : default;
                }
                else
                {
                    var selectionStart = projection.OffsetOf(editor.Selection.Start);
                    var selectionEnd = projection.OffsetOf(editor.Selection.End);
                    selected = FindReplaceDialogPlanner.FindAllInSegments(projection.Segments, search)
                        .FirstOrDefault(match =>
                            match.Start == selectionStart && match.Start + match.Length == selectionEnd);
                }

                if (selected.Length > 0)
                {
                    // Text plus formatting is several bus commands; the user asked for one Replace.
                    int resume;
                    editor.Commands.BeginUndoGroup(notifyOnEachExecute: true);
                    try
                    {
                        resume = ReplaceBodyMatch(ref projection, selected, request, out _);
                    }
                    finally
                    {
                        if (editor.Commands.IsUndoGroupOpen)
                            editor.Commands.CommitUndoGroup("Replace");
                    }

                    ClearStoryCursor();
                    projection = Project(search);
                    return SelectBody(projection, search, resume)
                        || SelectStory(search, null)
                        || SelectBody(projection, search, 0);
                }
            }

            return Advance(search);
        }

        public FindReplaceAllExecutionResult ReplaceAll(FindReplaceReplaceRequest request)
        {
            LastMatchStatus = null;
            editor.ClearNestedFindCue();
            ClearStoryCursor();
            var restrictToSelection = !editor.Selection.IsEmpty;
            if (!editor.RestrictEditingPolicy.Allows(RestrictEditingOperationKind.BodyTextEdit))
                return new FindReplaceAllExecutionResult(0, restrictToSelection);

            // The selection as a model range. A selection the body session cannot address (inside a
            // table cell) falls back to the surface loop below, the only case that still edits
            // match by match.
            var selection = restrictToSelection ? editor.FindReplaceSelectionRange() : null;
            if (restrictToSelection && selection is null)
                return ReplaceAllOnSurface(request);

            var count = 0;

            // ONE pass: the model is read back from the surface once, every body match is computed
            // from one projection per flow and applied back to front inside a single block-list
            // command, and the surface is rendered once when the group commits. The group keeps the
            // body edit and the story edits together as one undo entry; notifyOnEachExecute stays
            // off because nothing here is found by re-reading the rendered surface between edits.
            editor.CommitToModel();
            editor.Commands.BeginUndoGroup();
            try
            {
                var body = FindReplaceBodyPlanner.PlanReplaceAll(
                    editor.Model, request, RevisionContext(), selection);
                editor.Commands.Execute(body);
                count += body.ReplacedCount;

                // r179: every story outside editor.Document: the headers and footers of every
                // section, footnotes, endnotes, comments and text boxes. Skipped when the operation
                // is restricted to a selection -- a selection is a body concept, and reaching outside
                // it is the r178 bug the Avalonia side already had.
                if (!restrictToSelection)
                {
                    count += FindReplaceStoryPlanner.ReplaceAll(
                        editor.Model,
                        request,
                        editor.Commands.Execute,
                        RevisionContext());
                }

                editor.Commands.CommitUndoGroup("Replace All");
            }
            catch
            {
                // r177: ROLL BACK, do not merely abort. AbortUndoGroup discards the group without
                // reverting anything already applied (its own doc comment says so and tells the
                // caller to handle cleanup -- nothing here did). Because notifyOnEachExecute is true
                // above, every replacement before the failing one is already written and on screen;
                // abandoning the group left them permanently in the document AND absent from the
                // undo stack, so Ctrl+Z skipped straight past them and the user had no way back.
                // Replace All is one operation to the user: if it cannot finish, it must leave the
                // document as it found it.
                // r178: only roll back if the group is still open. The throw can come from
                // CommitUndoGroup itself -- it clears the batch BEFORE raising Changed, and Changed
                // runs the renderer synchronously -- in which case the work is already committed and
                // undoable, and an unguarded RollbackUndoGroup threw "No undo group is open" over the
                // top of the real failure. AbortUndoGroup was idempotent so this never showed before
                // r177 swapped it. Same guard DocumentUndoGroupExecutor.Execute already uses.
                if (editor.Commands.IsUndoGroupOpen)
                {
                    editor.Commands.RollbackUndoGroup();
                    // The rollback is silent by design, and this loop has been rendering into the
                    // live FlowDocument all along (notifyOnEachExecute above), so the surface is now
                    // ahead of the reverted model. Pull it back, or the next edit commits the
                    // rolled-back text straight into the document.
                    editor.RefreshFromModel();
                }

                throw;
            }

            return new FindReplaceAllExecutionResult(count, restrictToSelection);
        }

        /// <summary>
        /// Replace All inside a selection the body session cannot express as a model range (one that
        /// sits in a table cell). Matches are found on the rendered surface and replaced through the
        /// editor one at a time, so the surface has to be re-rendered and re-projected after each --
        /// acceptable only because the scope is a single selection, never the document.
        /// </summary>
        private FindReplaceAllExecutionResult ReplaceAllOnSurface(FindReplaceReplaceRequest request)
        {
            var search = request.ToSearchRequest();
            var projection = Project(search);
            var from = projection.OffsetOf(editor.Selection.Start);
            var limit = projection.OffsetOf(editor.Selection.End);
            var count = 0;

            // notifyOnEachExecute: true -- each replacement is FOUND by walking the rendered surface,
            // so the redraw between edits must happen mid-batch or the next edit's CommitToModel()
            // re-reads the stale surface (see DocumentCommandBus.BeginUndoGroup's doc comment).
            editor.Commands.BeginUndoGroup(notifyOnEachExecute: true);
            try
            {
                for (var visited = 0; visited < MaxReplacements; visited++)
                {
                    var start = from;
                    var match = FindReplaceDialogPlanner.FindAllInSegments(projection.Segments, search)
                        .FirstOrDefault(candidate => candidate.Start >= start);
                    if (match.Length == 0 || match.Start >= limit)
                        break;

                    var lengthBefore = projection.Length;
                    from = ReplaceBodyMatch(ref projection, match, request, out var replaced);
                    limit += projection.Length - lengthBefore;
                    if (replaced)
                        count++;
                }

                editor.Commands.CommitUndoGroup("Replace All");
            }
            catch
            {
                if (editor.Commands.IsUndoGroupOpen)
                {
                    editor.Commands.RollbackUndoGroup();
                    editor.RefreshFromModel();
                }

                throw;
            }

            return new FindReplaceAllExecutionResult(count, InSelection: true);
        }

        /// <summary>
        /// Moves to the next match: the rest of the body from the caret, then every other story, then
        /// the body again from its top. While the walk is inside the other stories it stays there
        /// until they are exhausted.
        /// </summary>
        private bool Advance(FindReplaceSearchRequest request)
        {
            var projection = Project(request);
            if (_storyMatch is not null && Equals(_storyRequest, request))
            {
                if (SelectStory(request, _storyPosition))
                    return true;

                ClearStoryCursor();
                return SelectBody(projection, request, 0)
                    || SelectNested(request, null)
                    || SelectStory(request, null);
            }

            if (_nestedMatch is not null && Equals(_nestedRequest, request))
            {
                if (SelectNested(request, _nestedPosition))
                    return true;

                ClearStoryCursor();
                return SelectStory(request, null)
                    || SelectBody(projection, request, 0)
                    || SelectNested(request, null);
            }

            ClearStoryCursor();
            var from = projection.OffsetOf(
                editor.Selection.IsEmpty ? editor.CaretPosition : editor.Selection.End);
            if (_markMatch is { } mark
                && Equals(_markRequest, request)
                && editor.Selection.IsEmpty
                && CaretIsOnMark(from, mark.Start, mark.Length))
            {
                // The caret still sits on the textless match Find Next last reported: move past it.
                from = mark.Start + mark.Length;
            }

            return SelectBody(projection, request, from)
                || SelectNested(request, null)
                || SelectStory(request, null)
                || SelectBody(projection, request, 0);
        }

        /// <summary>
        /// Moves the walk to the next match inside a nested table at or after <paramref name="from"/>
        /// (the first when null). The match is not selected on the surface; the status line says where it is.
        /// </summary>
        private bool SelectNested(FindReplaceSearchRequest request, FindReplaceNestedPosition? from)
        {
            editor.CommitToModel();
            if (FindReplaceBodyPlanner.FindNextNested(editor.Model, request, from) is not { } match)
                return false;

            _nestedMatch = match;
            _nestedRequest = request;
            _nestedPosition = match.End;
            if (match.SourceFirstParagraph is { } first && match.SourceLastParagraph is { } last)
                RememberReverseBody(new(null, match, first, last, match.Start, match.EndOffset, -1, -1)
                    { BeginningMarkRunIndex = match.FirstMarkRunIndex >= 0 ? match.FirstMarkRunIndex : int.MaxValue });
            LastMatchStatus = FindReplaceBodyPlanner.DescribeNested(match, text);

            // The body editor cannot select into the nested table, so the match shows as the selection of
            // the read-only editor hosting that table (when it can be found); the status line says where it is.
            editor.RevealNestedFindMatch(match);
            return true;
        }

        /// <summary>
        /// Replaces the nested-table match Find Next reported through the shared body planner (the edit
        /// Replace All makes to it) and sets the walk to resume past what was written.
        /// </summary>
        private void ReplaceNestedMatch(FindReplaceNestedMatch reported, FindReplaceReplaceRequest request)
        {
            editor.CommitToModel();
            var search = request.ToSearchRequest();
            var start = new FindReplaceNestedPosition(reported.Block, reported.Flow, reported.HayStart, reported.Segment);
            if (FindReplaceBodyPlanner.FindNextNested(editor.Model, search, start) is not { } current
                || current.Block != reported.Block
                || current.Flow != reported.Flow || current.Segment != reported.Segment
                || current.HayStart != reported.HayStart
                || current.HayLength != reported.HayLength)
            {
                return;
            }

            var tracked = RevisionContext();
            var plan = FindReplaceDialogPlanner.PlanReplacement(request, current.MatchedText);
            var command = FindReplaceBodyPlanner.PlanReplaceNested(editor.Model, request, current, tracked);
            var resume = current.HayStart + current.HayLength;
            if (command.ReplacedCount > 0)
            {
                editor.Commands.Execute(command);

                // Untracked the written text replaces the match; tracked the struck-through original stays
                // in the haystack (masked) next to it.
                if (plan.ReplacesText)
                    resume = current.HayStart + plan.Text.Length + (tracked is null ? 0 : current.HayLength);
            }

            _nestedPosition = new FindReplaceNestedPosition(current.Block, current.Flow, resume, current.Segment);
        }

        private bool CaretIsOnMark(int caretOffset, int markStart, int markLength) =>
            caretOffset == _markCaret
            || (caretOffset >= markStart && caretOffset <= markStart + markLength);

        private FindReplaceBodyProjection Project(FindReplaceSearchRequest request) =>
            editor.BuildFindReplaceProjection(
                includeFormatting: request.Format is not null,
                fieldMarks: FindSpecialCodes.RequiresFieldMarks(request.Term, request.Options.ToTextSearchOptions()));

        private bool SelectBody(FindReplaceBodyProjection projection, FindReplaceSearchRequest request, int from)
        {
            _markMatch = null;
            _markRequest = null;
            foreach (var (start, length) in FindReplaceDialogPlanner.FindAllInSegments(projection.Segments, request))
            {
                if (start < from || !projection.TryGetRange(start, length, out var matchStart, out var matchEnd))
                    continue;

                editor.Selection.Select(matchStart, matchEnd);
                editor.Focus();
                if (editor.Selection.IsEmpty)
                {
                    _markMatch = (start, length);
                    _markRequest = request;
                    _markCaret = projection.OffsetOf(editor.CaretPosition);
                }

                return true;
            }

            return false;
        }

        private bool SelectStory(FindReplaceSearchRequest request, FindReplaceStoryPosition? from)
        {
            editor.CommitToModel();
            if (FindReplaceStoryPlanner.FindNext(editor.Model, request, from) is not { } match)
                return false;

            _storyMatch = match;
            _storyRequest = request;
            _storyPosition = match.End;
            _storySurfacePosition = (editor.Selection.Start, editor.Selection.End);
            LastMatchStatus = FindReplaceStoryPlanner.DescribeMatch(match, text);
            return true;
        }

        private void ClearStoryCursor()
        {
            _storyMatch = null;
            _storyRequest = null;
            _storyPosition = null;
            _storySurfacePosition = null;
            _nestedMatch = null;
            _nestedRequest = null;
            _nestedPosition = null;
        }

        private FindReplaceRevisionContext? RevisionContext() =>
            editor.TrackChangesEnabled
                ? new FindReplaceRevisionContext(editor.RevisionAuthor, editor.RevisionDateXmlForEdit())
                : null;

        /// <summary>
        /// Replaces one body match through the editor (so Track Changes, restrict-editing and undo all
        /// behave as for typing) and returns the haystack offset the search resumes from, with
        /// <paramref name="projection"/> rebuilt against the re-rendered surface.
        /// </summary>
        /// <remarks>
        /// Every edit re-renders and drops the selection, so each step re-selects by offset. The
        /// replaced stretch is located by how much the haystack grew: untracked that is exactly the
        /// new text; tracked it also holds the struck-through original, which projects as
        /// placeholders nothing can match -- so a replacement that re-creates the search term cannot
        /// be found again either way.
        /// </remarks>
        private int ReplaceBodyMatch(
            ref FindReplaceBodyProjection projection,
            (int Start, int Length) match,
            FindReplaceReplaceRequest request,
            out bool replaced)
        {
            replaced = false;
            var skip = match.Start + match.Length;
            var found = projection.Text.Substring(match.Start, match.Length);
            var plan = FindReplaceDialogPlanner.PlanReplacement(request, found);
            var includeFormatting = request.FindFormat is not null;
            var fieldMarks = FindSpecialCodes.RequiresFieldMarks(request.Term, request.Options.ToTextSearchOptions());
            var regionLength = match.Length;

            // A comment reference is a textless run: selecting it selects nothing, so the surface cannot
            // delete it. A manual page / column break written by the replacement is a run too, not text.
            // The shared body planner (Replace All's edit) handles both, so such a match is that planner's
            // edit, located in the model instead of on the surface.
            var needsModelEdit = found.Contains(FindSpecialCodes.CommentMark) || plan.InsertsBreak;

            // Inside a table cell the surface cannot format the written text, so a Replace with
            // formatting (or one that only reformats the found text) is the shared body planner's edit --
            // the same one Replace All makes for that match.
            if ((plan.Format is not null || !plan.ReplacesText || needsModelEdit)
                && projection.TryGetRange(match.Start, match.Length, out var cellStart, out var cellEnd))
            {
                editor.CommitToModel();
                var located = editor.TryLocateTableCellFindMatch(cellStart, cellEnd)
                    ?? (needsModelEdit ? editor.TryLocateBodyFindMatch(cellStart, cellEnd) : null);
                if (located is { Length: 0, IsSpanning: false } objectOnly)
                {
                    // Two textless objects at one offset select the same (empty) range on the surface; the
                    // match's place among them names the one the planner consumes.
                    var all = FindReplaceDialogPlanner.FindAllInSegments(projection.Segments, request.ToSearchRequest()).ToList();
                    located = FindReplaceBodyPlanner.WithMarkRun(
                        editor.Model,
                        request.ToSearchRequest(),
                        objectOnly,
                        editor.CountEarlierObjectMatchesAtSameOffset(projection, all, match));
                }

                if (located is { } location
                    && FindReplaceBodyPlanner.PlanReplaceMatch(editor.Model, request, location, RevisionContext())
                        is { ReplacedCount: > 0 } command)
                {
                    var before = projection;
                    editor.Commands.Execute(command);
                    projection = editor.BuildFindReplaceProjection(includeFormatting, fieldMarks);
                    replaced = true;
                    return match.Start + (plan.ReplacesText
                        ? Math.Max(0, match.Length + projection.Length - before.Length)
                        : match.Length);
                }
            }

            // The planner declined it (Track Changes cannot strike an object through, or the paragraph
            // does not map to the model): the surface cannot remove the mark either, so step over it.
            if (needsModelEdit)
                return skip;

            if (plan.ReplacesText)
            {
                if (!projection.TryGetRange(match.Start, match.Length, out var matchStart, out var matchEnd))
                    return skip;

                var before = projection;
                editor.Selection.Select(matchStart, matchEnd);
                editor.ReplaceSelectionForFind(plan.Text);
                projection = editor.BuildFindReplaceProjection(includeFormatting, fieldMarks);

                // Unchanged text means the editor refused the edit (a locked region, say): step over
                // the match rather than report a replacement that did not happen.
                if (plan.Text != found && projection.Text == before.Text)
                    return skip;

                regionLength = Math.Max(0, match.Length + projection.Length - before.Length);
            }

            replaced = true;
            if (plan.Format is { } format)
            {
                var (start, length) = TrimPlaceholders(projection.Text, match.Start, regionLength);
                if (format.ParagraphStyleId is { Length: > 0 } styleId && Select(projection, start, length))
                {
                    editor.SetParagraphStyle(styleId);
                    projection = editor.BuildFindReplaceProjection(includeFormatting, fieldMarks);
                }

                if (format.HasCharacterFormatting && Select(projection, start, length))
                {
                    editor.ApplyFindCharacterFormatToSelection(format);
                    projection = editor.BuildFindReplaceProjection(includeFormatting, fieldMarks);
                }
            }

            return match.Start + regionLength;
        }

        private bool Select(FindReplaceBodyProjection projection, int start, int length)
        {
            if (!projection.TryGetRange(start, length, out var rangeStart, out var rangeEnd))
                return false;

            editor.Selection.Select(rangeStart, rangeEnd);
            return !editor.Selection.IsEmpty;
        }

        private static (int Start, int Length) TrimPlaceholders(string text, int start, int length)
        {
            var end = Math.Min(text.Length, start + length);
            start = Math.Min(start, end);
            while (start < end && text[start] == FindSpecialCodes.ObjectPlaceholder)
                start++;
            while (end > start && text[end - 1] == FindSpecialCodes.ObjectPlaceholder)
                end--;
            return (start, end - start);
        }
    }
}
