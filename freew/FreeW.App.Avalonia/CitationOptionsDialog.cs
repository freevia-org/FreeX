using Avalonia;
using Avalonia.Controls;
using Free.Shared.Shell.Avalonia;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia;

internal sealed class CitationOptionsDialog : FreeWDialogWindow
{
    private readonly CitationFieldOptions[] _options;
    private readonly ComboBox _source = new();
    private readonly TextBox _pages = new(), _prefix = new(), _suffix = new();
    private readonly CheckBox _author = new() { Content = "Suppress author" };
    private readonly CheckBox _year = new() { Content = "Suppress year" };
    private readonly CheckBox _title = new() { Content = "Suppress title" };
    private int _index;

    public IReadOnlyList<CitationFieldOptions>? Result { get; private set; }

    public CitationOptionsDialog(IReadOnlyList<CitationFieldOptions> options)
    {
        _options = options.ToArray();
        Title = "Edit Citation";
        Width = 380;
        SizeToContent = SizeToContent.Height;
        CanResize = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        var panel = new StackPanel { Margin = new Thickness(16) };
        void Add(string label, Control control)
        {
            panel.Children.Add(new TextBlock { Text = label, Margin = new Thickness(0, 8, 0, 3) });
            panel.Children.Add(control);
        }
        _source.ItemsSource = _options.Select(option => option.Tag).ToArray();
        _source.SelectedIndex = 0;
        Add("Source", _source);
        Add("Pages", _pages);
        Add("Prefix", _prefix);
        Add("Suffix", _suffix);
        panel.Children.Add(_author);
        panel.Children.Add(_year);
        panel.Children.Add(_title);
        var ok = new Button { Content = "OK", Width = 80, IsDefault = true };
        var cancel = new Button { Content = "Cancel", Width = 80, IsCancel = true };
        AvaloniaCompactDialogChrome.ApplyButton(ok, AvaloniaCompactDialogChrome.WindowsStyle, minWidth: 84, isDefault: true);
        AvaloniaCompactDialogChrome.ApplyButton(cancel, AvaloniaCompactDialogChrome.WindowsStyle, minWidth: 84);
        ok.Click += (_, _) => { Save(); Result = _options; Close(); };
        cancel.Click += (_, _) => Close();
        var buttons = AvaloniaCompactDialogChrome.CreateActionRow([ok, cancel], new Thickness(0, 12, 0, 0));
        panel.Children.Add(buttons);
        Content = panel;
        LoadOption();
        _source.SelectionChanged += (_, _) =>
        {
            if (_source.SelectedIndex < 0 || _source.SelectedIndex == _index) return;
            Save();
            _index = _source.SelectedIndex;
            LoadOption();
        };
    }

    private void Save() => _options[_index] = _options[_index] with
    {
        Pages = _pages.Text ?? "", Prefix = _prefix.Text ?? "", Suffix = _suffix.Text ?? "",
        SuppressAuthor = _author.IsChecked == true, SuppressYear = _year.IsChecked == true,
        SuppressTitle = _title.IsChecked == true
    };

    private void LoadOption()
    {
        var option = _options[_index];
        _pages.Text = option.Pages;
        _prefix.Text = option.Prefix;
        _suffix.Text = option.Suffix;
        _author.IsChecked = option.SuppressAuthor;
        _year.IsChecked = option.SuppressYear;
        _title.IsChecked = option.SuppressTitle;
    }
}
