using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

using FreeX.Core.Model;

namespace FreeX.App.Host;

public sealed record InsertChartDialogResult(
    ChartType ChartType,
    bool UseRecommendedLayout,
    ChartLineGrouping LineGrouping = ChartLineGrouping.Standard,
    bool LineMarkers = false);

public sealed partial class InsertChartDialog : Window
{
    private readonly ListBox _recommendedGallery = new();
    private readonly ListBox _categoryList = new();
    private readonly ListBox _subtypeGallery = new();
    private readonly CheckBox _recommendedBox = new() { Content = UiText.Get("InsertChart_UseRecommendedLayout") };

    public InsertChartDialogResult Result { get; private set; } = CreateRecommendedResult();

    public InsertChartDialog(IReadOnlyList<ChartType>? recommendedTypes = null)
    {
        Title = UiText.Get("InsertChart_Title");
        Width = 660;
        Height = 430;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;

        var root = new DockPanel { Margin = new Thickness(16), LastChildFill = false };
        var tabs = new TabControl { Height = 310, Margin = new Thickness(0, 0, 0, 12) };
        _recommendedGallery.ItemsSource = ChartTypePickerPlanner.GetRecommendedGalleryChoices(
            recommendedTypes ?? ChartTypePickerPlanner.GetRecommendedOptions(WpfResourceKeyTextResolver.Instance).Select(option => option.Type),
            WpfResourceKeyTextResolver.Instance);
        _recommendedGallery.DisplayMemberPath = nameof(ChartTypeGalleryChoice.SubtypeName);
        _recommendedGallery.SelectedIndex = 0;
        _recommendedGallery.MouseDoubleClick += Gallery_MouseDoubleClick;
        _subtypeGallery.MouseDoubleClick += Gallery_MouseDoubleClick;
        tabs.Items.Add(new TabItem
        {
            Header = UiText.Get("InsertChart_RecommendedChartsTab"),
            Content = CreateRecommendedChartsPanel(_recommendedGallery)
        });
        tabs.Items.Add(new TabItem
        {
            Header = UiText.Get("InsertChart_AllChartsTab"),
            Content = CreateAllChartsPanel(_categoryList, _subtypeGallery)
        });
        DockPanel.SetDock(tabs, Dock.Top);
        root.Children.Add(tabs);
        _recommendedBox.IsChecked = true;
        _recommendedBox.Margin = new Thickness(0, 0, 0, 10);
        DockPanel.SetDock(_recommendedBox, Dock.Top);
        root.Children.Add(_recommendedBox);
        var buttons = CreateButtonRow(Accept);
        DockPanel.SetDock(buttons, Dock.Bottom);
        root.Children.Add(buttons);
        Content = root;
        Loaded += (_, _) => FocusInitialKeyboardTarget();
    }

    public static InsertChartDialogResult CreateResult(ChartType chartType) =>
        new(chartType, UseRecommendedLayout: false);

    public static InsertChartDialogResult CreateRecommendedResult() =>
        new(ChartTypePickerPlanner.GetRecommendedOptions(WpfResourceKeyTextResolver.Instance).First().Type, UseRecommendedLayout: true);

    private void Accept()
    {
        var choice = SelectedGalleryChoice(_recommendedGallery, _subtypeGallery);
        Result = new InsertChartDialogResult(
            choice?.Type ?? ChartType.Column,
            _recommendedBox.IsChecked == true,
            choice?.LineGrouping ?? ChartLineGrouping.Standard,
            choice?.LineMarkers == true);
        DialogResult = true;
    }

    private void Gallery_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        Accept();
        e.Handled = true;
    }

    private void FocusInitialKeyboardTarget()
    {
        _recommendedGallery.Focus();
        Keyboard.Focus(_recommendedGallery);
    }

    private static ChartTypeGalleryChoice? SelectedGalleryChoice(ListBox recommendedGallery, ListBox subtypeGallery) =>
        subtypeGallery.SelectedItem as ChartTypeGalleryChoice
        ?? recommendedGallery.SelectedItem as ChartTypeGalleryChoice;

}
