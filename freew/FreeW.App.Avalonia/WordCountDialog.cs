using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Free.Shared.Shell.Avalonia;
using FreeW.App.Presentation.Dialogs;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia;

/// <summary>Read-only document statistics, including optional footnotes and endnotes.</summary>
internal sealed class WordCountDialog : FreeWDialogWindow
{
    private static readonly AvaloniaCompactDialogChromeStyle DialogChromeStyle = AvaloniaCompactDialogChrome.WindowsStyle;
    private readonly TextDocument _document;
    private readonly Dictionary<string, TextBlock> _valueBlocks = new();

    internal CheckBox IncludeNotes { get; }

    public WordCountDialog(TextDocument document)
    {
        _document = document;
        var plan = StatisticsDialogPlanner.Build(document, includeNotes: false, StatisticsDialogDepth.Detailed);
        Title = plan.Title;
        Width = 340;
        SizeToContent = SizeToContent.Height;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        CanResize = false;

        var grid = new Grid
        {
            Margin = new Thickness(16, 14, 16, 0),
            ColumnDefinitions = new ColumnDefinitions("Auto,*"),
        };

        var rowIndex = 0;
        foreach (var row in plan.Rows)
        {
            if (row.StartsNewSection)
            {
                grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
                var separator = new Border
                {
                    Height = 1,
                    Margin = new Thickness(0, 6),
                    Background = new SolidColorBrush(Color.FromRgb(0xE0, 0xE0, 0xE0)),
                };
                Grid.SetRow(separator, rowIndex++);
                Grid.SetColumnSpan(separator, 2);
                grid.Children.Add(separator);
            }

            _valueBlocks[row.Key] = AddStatRow(grid, rowIndex++, row);
        }

        grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
        IncludeNotes = new CheckBox
        {
            Content = StatisticsDialogPlanner.IncludeNotesLabel,
            Margin = new Thickness(0, 8, 0, 2),
            IsChecked = false,
        };
        IncludeNotes.IsCheckedChanged += (_, _) => RefreshValues();
        Grid.SetRow(IncludeNotes, rowIndex);
        Grid.SetColumnSpan(IncludeNotes, 2);
        grid.Children.Add(IncludeNotes);

        var ok = new Button { Content = UiText.Get("Common_OkText"), IsDefault = true, IsCancel = true, MinWidth = 72 };
        AvaloniaCompactDialogChrome.ApplyButton(ok, DialogChromeStyle, minWidth: 72, isDefault: true);
        ok.Click += (_, _) => Close();

        var buttons = AvaloniaCompactDialogChrome.CreateActionRow([ok], new Thickness(16, 12, 16, 14));
        DockPanel.SetDock(buttons, global::Avalonia.Controls.Dock.Bottom);
        Content = new DockPanel
        {
            LastChildFill = true,
            Children = { buttons, grid },
        };
    }

    private void RefreshValues()
    {
        var plan = StatisticsDialogPlanner.Build(_document, IncludeNotes.IsChecked == true, StatisticsDialogDepth.Detailed);
        foreach (var row in plan.Rows)
            _valueBlocks[row.Key].Text = row.Value;
    }

    internal string? ValueFor(string key) => _valueBlocks[key].Text;

    private static TextBlock AddStatRow(Grid grid, int row, StatisticsDialogRow plan)
    {
        grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));

        var name = new TextBlock
        {
            Text = plan.Label,
            Margin = new Thickness(0, 4, 12, 4),
            VerticalAlignment = VerticalAlignment.Center,
        };
        Grid.SetRow(name, row);
        Grid.SetColumn(name, 0);

        var amount = new TextBlock
        {
            Text = plan.Value,
            FontWeight = FontWeight.SemiBold,
            Margin = new Thickness(0, 4, 0, 4),
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center,
        };
        Grid.SetRow(amount, row);
        Grid.SetColumn(amount, 1);

        grid.Children.Add(name);
        grid.Children.Add(amount);
        return amount;
    }
}
