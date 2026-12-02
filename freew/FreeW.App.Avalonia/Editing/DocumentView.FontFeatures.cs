using Avalonia.Media;
using FreeW.App.Presentation.DocumentView;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Editing;

public sealed partial class DocumentView
{
    private static FontFeatureCollection BackendFontFeatures(RunFormatting logicalFormatting)
    {
        var optional = RunOptionalFontFeaturePlanner.Build(logicalFormatting, DefaultFontSizePt);
        var features = optional.Features.Select(feature => new FontFeature
        {
            Tag = feature.Tag, Value = feature.Value, Start = 0, End = int.MaxValue,
        });
        // Keep the existing single-glyph planner/HasFeatures contract separate: its consumers use
        // that admission test for stylistic sets and number variants, not default optional masks.
        return new FontFeatureCollection(features.Concat(RunOpenTypeFeaturePlanner.Build(logicalFormatting)
            .AvaloniaFeatureSettings.Select(FontFeature.Parse)));
    }
}
