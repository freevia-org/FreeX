using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using FreeX.App.Services;
using FreeX.App.Presentation.PivotUI;

namespace FreeX.App.Avalonia;

public sealed partial class MainWindow
{
    private async Task ShowRecommendedPivotTablesAsync()
    {
        if (!TryCommitPendingFormulaEdit())
            return;

        var createModel = PivotApplication.PrepareCreate(_session.ActiveSheet.Id, _session.SelectedRange);
        if (!createModel.CanShow || createModel.SourceRange is not { } sourceRange)
        {
            ShowPivotApplicationIssue(createModel.Message);
            return;
        }

        var sourceSheet = _session.Workbook.GetSheet(sourceRange.Start.Sheet);
        if (sourceSheet is null)
            return;

        var layouts = PivotCreatePlanner.CreateRecommendedLayouts(sourceSheet, sourceRange);
        var options = layouts.Select(layout => new RecommendedPivotTableDialogOption(
            layout.Title,
            $"{UiText.Get("PivotLoc_BucketRows")}: {string.Join(", ", layout.RowFieldIndexes.Select(index => createModel.Fields[index].Header))}   " +
            $"{UiText.Get("PivotLoc_BucketValues")}: {string.Join(", ", layout.DataFieldIndexes.Select(index => createModel.Fields[index].Header))}"))
            .ToList();
        var selection = await ShowRecommendedPivotTablesDialogAsync(options);
        if (selection.Result == RecommendedPivotTablesDialogResult.BlankPivotTable)
        {
            await ShowInsertPivotTableDialogAsync();
            return;
        }

        if (selection.Result != RecommendedPivotTablesDialogResult.RecommendedPivotTable ||
            selection.SelectedRecommendationIndex is not { } selectedIndex ||
            (uint)selectedIndex >= (uint)layouts.Count)
        {
            return;
        }

        var roles = PivotCreatePlanner.RolesForRecommendedLayout(createModel.Fields, layouts[selectedIndex]);
        ApplyPivotApplicationPlan(
            PivotApplication.PlanCreate(
                _session.ActiveSheet.Id,
                new PivotCreateSubmission(
                    createModel.SourceRangeText,
                    PivotDestinationKind.NewWorksheet,
                    createModel.DestinationRangeText,
                    OpenFieldList: true,
                    Roles: roles)));
    }

    private async Task<(RecommendedPivotTablesDialogResult Result, int? SelectedRecommendationIndex)>
        ShowRecommendedPivotTablesDialogAsync(IReadOnlyList<RecommendedPivotTableDialogOption>? recommendations = null)
    {
        recommendations ??= [];
        var result = RecommendedPivotTablesDialogResult.None;
        int? selectedRecommendationIndex = null;
        var dialog = new Window
        {
            Title = UiText.Get(RecommendedPivotTablesDialogPlanner.TitleKey),
            // The WPF dialog sizes to content with a 340px OUTER minimum, and the empty state is far
            // shorter than that, so the window opens at the minimum. Avalonia sizes are client sizes:
            // take the Windows caption/frame off both axes so no empty band is left under the button
            // row and the content is as wide as the WPF client area.
            Width = RecommendedPivotTablesDialogPlanner.Width - WpfNoResizeFrameWidth,
            MinWidth = RecommendedPivotTablesDialogPlanner.Width - WpfNoResizeFrameWidth,
            MaxWidth = RecommendedPivotTablesDialogPlanner.Width - WpfNoResizeFrameWidth,
            Height = RecommendedPivotTablesDialogPlanner.MinHeight - WpfNoResizeClientFrameHeight,
            MinHeight = RecommendedPivotTablesDialogPlanner.MinHeight - WpfNoResizeClientFrameHeight,
            MaxHeight = RecommendedPivotTablesDialogPlanner.MinHeight - WpfNoResizeClientFrameHeight,
            SizeToContent = SizeToContent.Manual,
            CanResize = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            ShowInTaskbar = false,
        };
        AutomationProperties.SetAutomationId(dialog, RecommendedPivotTablesDialogPlanner.DialogAutomationId);

        var recommendationButtons = new List<Button>(recommendations.Count);
        var root = new Grid { Margin = new Thickness(16) };
        root.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
        root.RowDefinitions.Add(new RowDefinition(new GridLength(1, GridUnitType.Star)));
        root.RowDefinitions.Add(new RowDefinition(GridLength.Auto));

        root.Children.Add(new TextBlock
        {
            Text = UiText.Get(RecommendedPivotTablesDialogPlanner.TitleKey),
            FontSize = 18,
            FontFamily = FormulaBarFontFamily,
            FontWeight = FontWeight.SemiBold,
            Margin = new Thickness(0, 0, 0, 12)
        });

        var recommendationsPanel = recommendations.Count == 0
            ? CreateRecommendedPivotTablesEmptyState()
            : CreateRecommendedPivotTablesPanel(recommendations, recommendationButtons, index =>
            {
                selectedRecommendationIndex = index;
                result = RecommendedPivotTablesDialogResult.RecommendedPivotTable;
                dialog.Close();
            });
        Grid.SetRow(recommendationsPanel, 1);
        root.Children.Add(recommendationsPanel);

        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 12, 0, 0)
        };
        var blankPivotTable = new Button
        {
            Content = UiText.Get(RecommendedPivotTablesDialogPlanner.BlankPivotTableKey),
            Width = RecommendedPivotTablesDialogPlanner.BlankPivotTableButtonWidth,
            IsDefault = recommendations.Count == 0,
        };
        // WPF push buttons here are default-height (20px) system buttons with fixed widths.
        ApplyPivotButtonChrome(
            blankPivotTable,
            RecommendedPivotTablesDialogPlanner.BlankPivotTableButtonWidth,
            isDefault: recommendations.Count == 0);
        blankPivotTable.Padding = new Thickness(1);
        blankPivotTable.Margin = new Thickness(0, 0, 8, 0);
        AutomationProperties.SetAutomationId(blankPivotTable, RecommendedPivotTablesDialogPlanner.BlankPivotTableAutomationId);
        AutomationProperties.SetName(blankPivotTable, UiText.Get(RecommendedPivotTablesDialogPlanner.BlankPivotTableAutomationNameKey));
        AutomationProperties.SetHelpText(blankPivotTable, UiText.Get(RecommendedPivotTablesDialogPlanner.BlankPivotTableAutomationHelpTextKey));
        blankPivotTable.Click += (_, _) =>
        {
            result = RecommendedPivotTablesDialogResult.BlankPivotTable;
            dialog.Close();
        };

        var cancel = new Button
        {
            Content = UiText.Get("Common_Cancel"),
            Width = RecommendedPivotTablesDialogPlanner.CancelButtonWidth,
            IsCancel = true
        };
        ApplyPivotButtonChrome(cancel, RecommendedPivotTablesDialogPlanner.CancelButtonWidth);
        cancel.Padding = new Thickness(1);
        buttons.Children.Add(blankPivotTable);
        buttons.Children.Add(cancel);
        Grid.SetRow(buttons, 2);
        root.Children.Add(buttons);

        dialog.Content = root;
        dialog.Opened += (_, _) => (recommendationButtons.FirstOrDefault() ?? blankPivotTable).Focus();
        await dialog.ShowDialog(this);
        return (result, selectedRecommendationIndex);
    }

    private Control CreateRecommendedPivotTablesPanel(
        IReadOnlyList<RecommendedPivotTableDialogOption> recommendations,
        ICollection<Button> buttons,
        Action<int> selectRecommendation)
    {
        var stack = new StackPanel { Margin = new Thickness(8, 0) };
        for (var index = 0; index < recommendations.Count; index++)
        {
            var recommendation = recommendations[index];
            var content = new StackPanel { Spacing = 3 };
            content.Children.Add(new TextBlock
            {
                Text = recommendation.Title,
                FontFamily = FormulaBarFontFamily,
                FontWeight = FontWeight.SemiBold,
                TextWrapping = TextWrapping.Wrap
            });
            content.Children.Add(new TextBlock
            {
                Text = recommendation.Description,
                FontFamily = FormulaBarFontFamily,
                FontSize = 12,
                TextWrapping = TextWrapping.Wrap
            });

            var button = new Button
            {
                Content = content,
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
                Padding = new Thickness(10, 7),
                Margin = new Thickness(0, 0, 0, 6),
                IsDefault = index == 0
            };
            ApplyPivotButtonChrome(button, RecommendedPivotTablesDialogPlanner.Width - 64, isDefault: index == 0);
            AutomationProperties.SetAutomationId(
                button,
                $"{RecommendedPivotTablesDialogPlanner.RecommendationButtonAutomationIdPrefix}{index + 1}Button");
            AutomationProperties.SetName(button, recommendation.Title);
            AutomationProperties.SetHelpText(button, recommendation.Description);
            var recommendationIndex = index;
            button.Click += (_, _) => selectRecommendation(recommendationIndex);
            buttons.Add(button);
            stack.Children.Add(button);
        }

        return new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Content = stack
        };
    }

    private static Border CreateRecommendedPivotTablesEmptyState()
    {
        var stack = new StackPanel
        {
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(24)
        };
        stack.Children.Add(new TextBlock
        {
            Text = UiText.Get(RecommendedPivotTablesDialogPlanner.NoRecommendationsHeadingKey),
            FontWeight = FontWeight.SemiBold,
            FontSize = 14,
            FontFamily = FormulaBarFontFamily,
            TextAlignment = TextAlignment.Center,
            Margin = new Thickness(0, 0, 0, 8)
        });
        stack.Children.Add(new TextBlock
        {
            Text = UiText.Get(RecommendedPivotTablesDialogPlanner.NoRecommendationsBodyKey),
            FontSize = 12,
            FontFamily = FormulaBarFontFamily,
            TextWrapping = TextWrapping.Wrap,
            TextAlignment = TextAlignment.Center
        });

        return new Border
        {
            // WPF SystemColors.ControlDarkBrush (#A0A0A0) on ControlLightLight (white).
            BorderBrush = Brush(160, 160, 160),
            BorderThickness = new Thickness(1),
            Background = Brushes.White,
            Child = stack
        };
    }
}
