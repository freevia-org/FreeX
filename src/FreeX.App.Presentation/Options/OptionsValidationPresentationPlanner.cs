using Free.Shared.Localization;
using FreeX.Core.Commands;

namespace FreeX.App.Presentation.Options;

public enum OptionsValidationFocusTarget
{
    DefaultFontSize,
    DefaultSheetCount,
    MaxIterations,
    MaxChange,
    CalculationThreads
}

public static class OptionsValidationPresentationPlanner
{
    public static ValidationPresentationDescriptor<OptionsValidationFocusTarget> DescribeGeneralInput(
        bool invalidFontSize) =>
        invalidFontSize
            ? new(
                LocalizedTextDescriptor.Resource("Options_InvalidDefaultFontSizeMessage"),
                OptionsValidationFocusTarget.DefaultFontSize)
            : new(
                LocalizedTextDescriptor.Resource("Options_InvalidSheetCountMessage"),
                OptionsValidationFocusTarget.DefaultSheetCount);

    public static ValidationPresentationDescriptor<OptionsValidationFocusTarget> DescribeCalculationInput(
        CalculationOptionsInputError error) =>
        error switch
        {
            CalculationOptionsInputError.InvalidMaxIterations => new(
                LocalizedTextDescriptor.Resource("Options_InvalidMaxIterationsMessage"),
                OptionsValidationFocusTarget.MaxIterations),
            CalculationOptionsInputError.InvalidThreadCount => new(
                LocalizedTextDescriptor.Resource("Options_InvalidCalculationThreadsMessage"),
                OptionsValidationFocusTarget.CalculationThreads),
            _ => new(
                LocalizedTextDescriptor.Resource("Options_InvalidMaxChangeMessage"),
                OptionsValidationFocusTarget.MaxChange),
        };
}
