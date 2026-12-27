using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using FreeW.App.Avalonia.Editing;
using FreeW.App.Presentation.Backstage;
using FreeW.App.Presentation.Shell;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia;

/// <summary>
/// Lightweight Avalonia print preview surface. It reuses the live paginated <see cref="DocumentView"/>
/// renderer over a document snapshot, while direct native printing remains a host-specific follow-up.
/// </summary>
internal sealed class PrintPreviewDialog : Window
{
    private readonly DocumentView _preview = new() { SuppressLegacyFormFieldShading = true };
    private readonly TextBlock _pageCount = new();
    private readonly ScrollViewer _scroll = new()
    {
        HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
    };
    private readonly ScaleTransform _zoom = new(1, 1);
    private readonly TextBox _pageNumber = new() { Width = 52 };
    private readonly Button _previous = new() { Content = "\u2039" };
    private readonly Button _next = new() { Content = "\u203A" };
    private readonly TextBlock _zoomLabel = new();
    private readonly ToggleButton _fitPage = new();
    private readonly ToggleButton _fitWidth = new();
    private double _scale = ZoomLevels.Default;
    private PreviewFitMode _fitMode;
    private Size _lastViewport;
    private double? _navigationOffset;
    private int _currentPage;
    private int _displayedPageCount;
    private readonly TextBlock _actionStatus = new()
    {
        Foreground = Brushes.Firebrick,
        IsVisible = false,
        Margin = new Thickness(8, 0),
        TextWrapping = TextWrapping.Wrap,
        VerticalAlignment = VerticalAlignment.Center,
    };
    private readonly Func<Task>? _createPdf;
    private readonly Func<Task>? _directPrint;
    private readonly FreeWPrintPreviewSession _session;

    public PrintPreviewDialog(
        TextDocument document,
        string displayName,
        Func<Task>? createPdf = null,
        BackstageDirectPrintCapability? directPrintCapability = null,
        Func<Task>? directPrint = null,
        FreeW.App.Presentation.DocumentView.ReviewDisplayState? reviewDisplayState = null,
        bool showMarkupBalloons = false,
        bool printBackgroundColorsAndImages = false,
        string? currentFileName = null)
    {
        ArgumentNullException.ThrowIfNull(document);

        _createPdf = createPdf;
        _directPrint = directPrint;
        _session = new FreeWPrintPreviewSession(
            displayName,
            document.Page,
            directPrintCapability ?? BackstageDirectPrintCapability.Deferred(),
            canCreatePdf: createPdf is not null,
            canDirectPrint: directPrint is not null);
        var state = _session.State;

        Title = state.Title;
        Width = 980;
        Height = 720;
        MinWidth = 760;
        MinHeight = 520;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        AutomationProperties.SetAutomationId(this, "FreeWPrintPreviewDialog");

        _preview.CurrentFileName = currentFileName;
        _preview.LoadDocument(document);
        _preview.ShowDocumentPageBackground = printBackgroundColorsAndImages;
        _preview.ViewMode = DocumentViewMode.PrintLayout;
        _preview.Focusable = false;
        if (reviewDisplayState is { } liveReviewState)
        {
            // Seed the preview's review-display state (Display for Review + the three Show Markup
            // toggles) from the live editor. The layout/line-breaking pass gates hidden/deleted runs
            // by this policy (see DocumentView.RevisionDecision(...).IsTextVisible), so a mismatch here
            // means the preview's content and page count would disagree with what ExportPdfAsync/
            // PrintAsync actually render from the live editor instance.
            _preview.ApplyDisplayForReview(liveReviewState.DisplayMode);
            _preview.ApplyShowMarkupInsertionsAndDeletions(liveReviewState.ShowInsertionsAndDeletions);
            _preview.ApplyShowMarkupComments(liveReviewState.ShowComments);
            _preview.ApplyShowMarkupFormatting(liveReviewState.ShowFormatting);
        }

        // r198: Balloons is a fourth Show Markup toggle, but it lives on DocumentView rather than in
        // ReviewDisplayState, so it was the one the block above missed. BuildPdfContent() gates the
        // right-margin balloon strip (and the page widening that makes room for it) on this flag, and
        // both ExportPdfAsync and PrintAsync render from the live editor -- so leaving the preview at
        // its default false made the preview omit a column the real output prints.
        _preview.ApplyShowMarkupBalloons(showMarkupBalloons);
        AutomationProperties.SetAutomationId(_preview, "PrintPreviewDocumentView");

        Content = BuildShell(state);
        Opened += (_, _) => UpdatePageCount();
        // Page layout can settle after the window opens, particularly when the
        // viewport or section sizes change. Refresh the controls after layout.
        LayoutUpdated += (_, _) =>
        {
            if (_displayedPageCount != _preview.PageCount)
                UpdatePageCount();
        };
        _scroll.ScrollChanged += (_, _) =>
        {
            UpdateScrollPage();
            if (_lastViewport != _scroll.Viewport)
            {
                _lastViewport = _scroll.Viewport;
                Dispatcher.UIThread.Post(RefreshFit, DispatcherPriority.Loaded);
            }
        };
        KeyDown += OnKeyDown;
    }

    private void OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape)
            return;

        Close();
        e.Handled = true;
    }

    private Control BuildShell(FreeWPrintPreviewState state)
    {
        var root = new DockPanel
        {
            Background = new SolidColorBrush(Color.FromRgb(0xE6, 0xE6, 0xE6)),
        };

        var toolbar = BuildToolbar();
        DockPanel.SetDock(toolbar, Dock.Top);
        root.Children.Add(toolbar);
        var navigation = BuildNavigation();
        DockPanel.SetDock(navigation, Dock.Top);
        root.Children.Add(navigation);

        var grid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("260,*"),
        };

        var summary = BuildSummaryPane(state);
        Grid.SetColumn(summary, 0);
        grid.Children.Add(summary);

        _scroll.Content = new Border
        {
            Padding = new Thickness(36, 24),
            Child = new LayoutTransformControl { LayoutTransform = _zoom, Child = _preview },
        };
        Grid.SetColumn(_scroll, 1);
        grid.Children.Add(_scroll);

        root.Children.Add(grid);
        return root;
    }

    private Control BuildNavigation()
    {
        var bar = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 6,
            Margin = new Thickness(12, 4),
        };
        ToolTip.SetTip(_previous, UiText.Get("PrintPreview_PreviousPage_Label"));
        ToolTip.SetTip(_next, UiText.Get("PrintPreview_NextPage_Label"));
        AutomationProperties.SetName(_previous, UiText.Get("PrintPreview_PreviousPage_Label"));
        AutomationProperties.SetName(_next, UiText.Get("PrintPreview_NextPage_Label"));
        AutomationProperties.SetName(_pageNumber, UiText.Get("PrintPreview_PageNumber_Label"));
        _previous.Click += (_, _) => GoToPage(_currentPage - 1);
        _next.Click += (_, _) => GoToPage(_currentPage + 1);
        _pageNumber.KeyDown += (_, e) =>
        {
            if (e.Key != Key.Enter)
                return;
            if (int.TryParse(_pageNumber.Text, out var page))
                GoToPage(Math.Clamp(page, 1, Math.Max(1, _preview.PageCount)) - 1);
            UpdateNavigation();
            e.Handled = true;
        };
        bar.Children.Add(_previous);
        bar.Children.Add(_pageNumber);
        bar.Children.Add(_next);
        foreach (var (symbol, label, step) in new (string, string, Func<double, double>)[]
        {
            ("\u2212", "Shell_ZoomOut_Label", value => value - ZoomLevels.Step),
            ("+", "Shell_ZoomIn_Label", value => value + ZoomLevels.Step),
        })
        {
            var button = new Button { Content = symbol };
            ToolTip.SetTip(button, UiText.Get(label));
            AutomationProperties.SetName(button, UiText.Get(label));
            button.Click += (_, _) => SetZoom(step(_scale));
            bar.Children.Add(button);
        }
        _zoomLabel.VerticalAlignment = VerticalAlignment.Center;
        bar.Children.Add(_zoomLabel);
        _fitPage.Content = UiText.Get("PrintPreview_FitPage_Label");
        _fitWidth.Content = UiText.Get("PrintPreview_FitWidth_Label");
        _fitPage.Click += (_, _) => SetFitMode(PreviewFitMode.Page);
        _fitWidth.Click += (_, _) => SetFitMode(PreviewFitMode.Width);
        bar.Children.Add(_fitPage);
        bar.Children.Add(_fitWidth);
        return new Border { Background = Brushes.White, Child = bar };
    }

    internal void GoToPage(int pageIndex)
    {
        _currentPage = Math.Clamp(pageIndex, 0, Math.Max(0, _preview.PageCount - 1));
        _session.GoToPage(_currentPage + 1);
        if (ApplyFitScale())
        {
            Dispatcher.UIThread.Post(ScrollToCurrentPage, DispatcherPriority.Loaded);
            return;
        }
        ScrollToCurrentPage();
    }

    private void ScrollToCurrentPage()
    {
        var y = _currentPage == 0 ? 0 : _preview.PreviewPageTopDip(_currentPage) * _scale + 24;
        var max = Math.Max(0, _scroll.Extent.Height - _scroll.Viewport.Height);
        _navigationOffset = Math.Min(y, max);
        _scroll.Offset = new Vector(_scroll.Offset.X, _navigationOffset.Value);
        UpdateNavigation();
    }

    internal int CurrentPageIndex => _currentPage;
    internal double ZoomScale => _scale;

    internal void SetZoom(double scale)
    {
        _fitMode = PreviewFitMode.None;
        ApplyScale(double.IsFinite(scale) ? Math.Clamp(Math.Round(scale, 2), 0.05, ZoomLevels.Max) : ZoomLevels.Default);
        Dispatcher.UIThread.Post(ScrollToCurrentPage, DispatcherPriority.Loaded);
    }

    internal void SetFitMode(PreviewFitMode mode)
    {
        _fitMode = mode;
        RefreshFit();
        UpdateNavigation();
    }

    private void RefreshFit()
    {
        if (ApplyFitScale())
            Dispatcher.UIThread.Post(ScrollToCurrentPage, DispatcherPriority.Loaded);
    }

    private bool ApplyFitScale()
    {
        if (_fitMode == PreviewFitMode.None || _scroll.Viewport.Width <= 0 || _scroll.Viewport.Height <= 0)
            return false;
        var paper = _preview.PreviewPageSizeDip(_currentPage);
        var scale = ResolveFitScale(_fitMode, paper.Width, paper.Height, _scroll.Viewport);
        if (Math.Abs(scale - _scale) < 0.001)
            return false;
        ApplyScale(scale);
        return true;
    }

    internal static double ResolveFitScale(PreviewFitMode mode, double width, double height, Size viewport)
    {
        // Include the preview border padding and the document's desk around the paper.
        var horizontal = Math.Max(1, viewport.Width - 72) / Math.Max(1, width + 48);
        var vertical = Math.Max(1, viewport.Height - 48) / Math.Max(1, height + 48);
        return Math.Clamp(mode == PreviewFitMode.Page ? Math.Min(horizontal, vertical) : horizontal, 0.05, ZoomLevels.Max);
    }

    private void ApplyScale(double scale)
    {
        _scale = scale;
        _zoom.ScaleX = _scale;
        _zoom.ScaleY = _scale;
        UpdateNavigation();
    }

    private void UpdateScrollPage()
    {
        var y = _scroll.Offset.Y;
        if (_navigationOffset is { } requested && Math.Abs(y - requested) < 0.5)
            return;
        _navigationOffset = null;
        var page = _preview.PreviewPageAtDip(Math.Max(0, y - 24) / _scale);
        if (page != _currentPage)
        {
            _currentPage = page;
            _session.GoToPage(_currentPage + 1);
            RefreshFit();
        }
        UpdateNavigation();
    }

    private void UpdateNavigation()
    {
        _pageNumber.Text = (_currentPage + 1).ToString();
        _previous.IsEnabled = _currentPage > 0;
        _next.IsEnabled = _currentPage + 1 < _preview.PageCount;
        _zoomLabel.Text = ZoomLevels.FormatPercent(_scale);
        _fitPage.IsChecked = _fitMode == PreviewFitMode.Page;
        _fitWidth.IsChecked = _fitMode == PreviewFitMode.Width;
    }

    private Control BuildToolbar()
    {
        var action = _session.State.PrimaryAction;
        var toolbar = new DockPanel
        {
            Background = Brushes.White,
            LastChildFill = true,
            Margin = new Thickness(0),
        };

        var printButton = new Button
        {
            Content = action.Label,
            IsEnabled = action.IsEnabled,
            Margin = new Thickness(12, 8, 6, 8),
            Padding = new Thickness(14, 6),
        };
        AutomationProperties.SetAutomationId(printButton, "PrintPreviewPrintButton");
        AutomationProperties.SetAutomationId(_actionStatus, "PrintPreviewActionStatus");
        ToolTip.SetTip(
            printButton,
            action.Description);
        if (action.Action == FreeWPrintPreviewPrimaryAction.DirectPrint)
            printButton.Click += OnPrimaryActionClick;
        else if (action.Action == FreeWPrintPreviewPrimaryAction.CreatePdf)
            printButton.Click += OnPrimaryActionClick;
        DockPanel.SetDock(printButton, Dock.Left);
        toolbar.Children.Add(printButton);

        var closeButton = new Button
        {
            Content = UiText.Get("Dialog_Close_Label"),
            Margin = new Thickness(6, 8, 12, 8),
            Padding = new Thickness(14, 6),
        };
        AutomationProperties.SetAutomationId(closeButton, "PrintPreviewCloseButton");
        closeButton.Click += (_, _) => Close();
        DockPanel.SetDock(closeButton, Dock.Right);
        toolbar.Children.Add(closeButton);

        _pageCount.VerticalAlignment = VerticalAlignment.Center;
        _pageCount.Foreground = new SolidColorBrush(Color.FromRgb(0x35, 0x3C, 0x45));
        AutomationProperties.SetAutomationId(_pageCount, "PrintPreviewPageCount");
        toolbar.Children.Add(_pageCount);
        toolbar.Children.Add(_actionStatus);

        return toolbar;
    }

    // Avalonia click handlers are async void. A printer driver, picker, or PDF writer can fail after
    // the first await; if that exception escapes the handler, Avalonia has no dispatcher-level
    // exception boundary and the whole process terminates. Keep the exception inside the dialog and
    // leave the preview open so the user can retry or close it.
    private async void OnPrimaryActionClick(object? sender, RoutedEventArgs e) =>
        await ExecutePrimaryActionAsync();

    internal async Task ExecutePrimaryActionAsync()
    {
        var action = _session.State.PrimaryAction.Action switch
        {
            FreeWPrintPreviewPrimaryAction.DirectPrint => _directPrint,
            FreeWPrintPreviewPrimaryAction.CreatePdf => _createPdf,
            _ => null,
        };
        if (action is null)
            return;

        _actionStatus.IsVisible = false;
        _actionStatus.Text = string.Empty;
        try
        {
            await action();
        }
        catch (OperationCanceledException)
        {
            // Closing an OS picker or cancelling printer discovery is not an error.
        }
        catch (Exception ex)
        {
            _actionStatus.Text = UiText.Format("PrintPreview_ActionFailed_Status_Format", ex.Message);
            _actionStatus.IsVisible = true;
        }
    }

    private static Control BuildSummaryPane(FreeWPrintPreviewState state)
    {
        var panel = new StackPanel
        {
            Spacing = 10,
        };

        panel.Children.Add(new TextBlock
        {
            Text = UiText.Get("PrintPreview_Settings_Heading"),
            FontSize = 18,
            FontWeight = FontWeight.SemiBold,
            Foreground = new SolidColorBrush(Color.FromRgb(0x19, 0x1F, 0x28)),
        });
        panel.Children.Add(new TextBlock
        {
            Text = state.Description,
            TextWrapping = TextWrapping.Wrap,
            Foreground = new SolidColorBrush(Color.FromRgb(0x5E, 0x67, 0x74)),
        });

        foreach (var field in state.Fields)
        {
            panel.Children.Add(new TextBlock
            {
                Text = field.Label,
                FontWeight = FontWeight.SemiBold,
                Foreground = new SolidColorBrush(Color.FromRgb(0x35, 0x3C, 0x45)),
                Margin = new Thickness(0, 8, 0, 0),
            });
            panel.Children.Add(new TextBlock
            {
                Text = field.Value,
                TextWrapping = TextWrapping.Wrap,
                Foreground = new SolidColorBrush(Color.FromRgb(0x5E, 0x67, 0x74)),
            });
        }

        return new Border
        {
            Background = Brushes.White,
            Padding = new Thickness(18),
            Child = panel,
        };
    }

    private void UpdatePageCount()
    {
        _displayedPageCount = Math.Max(1, _preview.PageCount);
        _pageCount.Text = _session.SetPageCount(_displayedPageCount).PageCountText;
        _currentPage = Math.Clamp(_currentPage, 0, _displayedPageCount - 1);
        _session.GoToPage(_currentPage + 1);
        UpdateNavigation();
        RefreshFit();
    }
}

internal enum PreviewFitMode { None, Page, Width }
