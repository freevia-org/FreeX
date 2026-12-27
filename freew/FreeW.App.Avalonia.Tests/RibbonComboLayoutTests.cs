using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.LogicalTree;
using Avalonia.VisualTree;
using Free.Shared.Ribbon;
using Free.Shared.Ribbon.Avalonia;

namespace FreeW.App.Avalonia.Tests;

public sealed class RibbonComboLayoutTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(FreeWHeadlessApp).Assembly);

    [Fact]
    public async Task Compact_editable_ribbon_combo_keeps_its_editor_visible()
    {
        if (!OperatingSystem.IsLinux() && !OperatingSystem.IsMacOS())
            return;

        await Session.Dispatch(() =>
        {
            var tab = new RibbonDefinitionBuilder()
                .Tab("home", "Home", "H", t => t.Group("font", "Font", "F", 1, g =>
                    g.ComboBox("font", "Font", c => c with { Items = ["Calibri"] })))
                .Build().FindTab("home")!;
            var content = AvaloniaRibbonRenderer.BuildTabContent(tab);
            var window = new Window { Width = 420, Height = 160, Content = content };
            window.Show();
            window.Measure(new Size(420, 160));
            window.Arrange(new Rect(0, 0, 420, 160));
            try
            {
                var combo = content.GetLogicalDescendants().OfType<ComboBox>().Single();
                var editor = combo.GetVisualDescendants().OfType<TextBox>()
                    .Single(box => box.Name == "PART_EditableTextBox");
                Assert.Equal(0d, editor.MinHeight);
                Assert.Equal(combo.FontSize, editor.FontSize);
                Assert.True(editor.Bounds.Height <= combo.Bounds.Height);
                Assert.True(editor.Bounds.Width > 0);
            }
            finally
            {
                window.Close();
            }
        }, CancellationToken.None);
    }
}
