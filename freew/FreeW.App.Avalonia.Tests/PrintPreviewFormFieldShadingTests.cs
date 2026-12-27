using Avalonia;
using Avalonia.Automation;
using Avalonia.Headless;
using Avalonia.LogicalTree;
using FreeW.App.Avalonia;
using FreeW.App.Avalonia.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

public sealed class PrintPreviewFormFieldShadingTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task PreviewOmitsScreenOnlyShadingWithoutChangingTheLivePreference(bool visible)
    {
        var session = HeadlessUnitTestSession.GetOrStartForAssembly(typeof(FreeWHeadlessApp).Assembly);
        return session.Dispatch(() =>
        {
            var live = new DocumentView();
            live.LoadDocument(TextDocument.CreateEmpty());
            live.InsertLegacyFormField(LegacyFormFieldKind.Text);
            live.Measure(new Size(800, 1200));
            var field = LegacyFormField.Enumerate(live.Document).Single().Run;
            var originalField = field.ComplexField;
            var originalText = field.Text;
            var previous = DocumentView.LegacyFormFieldShadingVisible;
            try
            {
                if (previous != visible)
                    live.ToggleLegacyFormFieldShading();

                var dialog = new PrintPreviewDialog(live.Document, "Test.docx");
                var preview = dialog.GetLogicalDescendants().OfType<DocumentView>()
                    .Single(view => AutomationProperties.GetAutomationId(view) == "PrintPreviewDocumentView");
                preview.ShouldDrawLegacyFormFieldShading(true).Should().BeFalse();
                live.ShouldDrawLegacyFormFieldShading(true).Should().Be(visible);
                live.ShouldDrawLegacyFormFieldShading(false).Should().BeFalse();
                DocumentView.LegacyFormFieldShadingVisible.Should().Be(visible);
                field.ComplexField.Should().BeSameAs(originalField);
                field.Text.Should().Be(originalText);
                LegacyFormField.Enumerate(preview.Document).Single().Run.Text.Should().Be(originalText);

                live.ToggleLegacyFormFieldShading();
                live.ShouldDrawLegacyFormFieldShading(true).Should().Be(!visible);
                preview.ShouldDrawLegacyFormFieldShading(true).Should().BeFalse();
                DocumentView.LegacyFormFieldShadingVisible.Should().Be(!visible);
            }
            finally
            {
                if (DocumentView.LegacyFormFieldShadingVisible != previous)
                    live.ToggleLegacyFormFieldShading();
            }
        }, CancellationToken.None);
    }
}
