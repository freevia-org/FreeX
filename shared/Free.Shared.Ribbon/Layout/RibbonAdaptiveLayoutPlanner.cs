namespace Free.Shared.Ribbon;

/// <summary>
/// Pure width-based adaptive ribbon planning shared by renderers. App-specific tab policy can still
/// layer overrides on top, but this first-pass fallback order is renderer-neutral.
/// </summary>
public static class RibbonAdaptiveLayoutPlanner
{
    public static RibbonAdaptiveGroupState[] Plan(
        double availableWidth,
        IReadOnlyList<RibbonAdaptiveGroup> groups,
        double fixedChromeWidth = 0) =>
        Plan(availableWidth, groups, fixedChromeWidth, scalingPolicy: null);

    /// <summary>
    /// Plans group states, applying <paramref name="scalingPolicy"/> (matched against
    /// <see cref="RibbonAdaptiveGroup.CatalogId"/>, else <see cref="RibbonAdaptiveGroup.Name"/>) before
    /// the generic right-to-left fallback.
    /// </summary>
    public static RibbonAdaptiveGroupState[] Plan(
        double availableWidth,
        IReadOnlyList<RibbonAdaptiveGroup> groups,
        double fixedChromeWidth,
        IReadOnlyList<RibbonScalingStep>? scalingPolicy)
    {
        availableWidth = Math.Max(0, availableWidth - Math.Max(0, fixedChromeWidth));
        var states = new RibbonAdaptiveGroupState[groups.Count];
        Array.Fill(states, RibbonAdaptiveGroupState.Full);

        if (groups.Count == 0)
            return states;

        var width = 0d;
        for (var index = 0; index < groups.Count; index++)
            width += WidthFor(groups[index], RibbonAdaptiveGroupState.Full);

        if (width <= availableWidth)
            return states;

        // An authored scaling policy reproduces the host application's own reduction sequence. Each
        // step only applies when it moves the group to a smaller state that the group supports (its
        // measured width shrinks); groups the policy does not mention fall through to the generic
        // fallback below once the policy is exhausted.
        if (scalingPolicy is { Count: > 0 })
        {
            foreach (var step in scalingPolicy)
            {
                if (width <= availableWidth)
                    return states;

                var index = IndexOf(groups, step.GroupId);
                if (index < 0 || (int)states[index] >= (int)step.State)
                    continue;

                var currentWidth = WidthFor(groups[index], states[index]);
                var targetWidth = WidthFor(groups[index], step.State);
                if (targetWidth >= currentWidth - MinimumUsefulWidthDelta)
                    continue;

                states[index] = step.State;
                width = width - currentWidth + targetWidth;
            }
        }

        while (width > availableWidth &&
               RibbonAdaptiveStateTransitions.TryFindNextFallback(
                   states,
                   groups,
                   preserveFirstGroup: false,
                   protectedGroupIndexes: null,
                   availableWidth,
                   widthResolver: null,
                   out var transition))
        {
            var currentWidth = WidthFor(groups[transition.Index], transition.PreviousState);
            var targetWidth = WidthFor(groups[transition.Index], transition.NextState);
            states[transition.Index] = transition.NextState;
            width = width - currentWidth + targetWidth;
        }

        return states;
    }

    private const double MinimumUsefulWidthDelta = 0.5;

    private static int IndexOf(IReadOnlyList<RibbonAdaptiveGroup> groups, string groupId)
    {
        for (var index = 0; index < groups.Count; index++)
        {
            if (string.Equals(groups[index].CatalogId ?? groups[index].Name, groupId, StringComparison.Ordinal))
                return index;
        }

        return -1;
    }

    private static double WidthFor(RibbonAdaptiveGroup group, RibbonAdaptiveGroupState state) =>
        state switch
        {
            RibbonAdaptiveGroupState.Full => group.FullWidth,
            RibbonAdaptiveGroupState.SmallWithLabels => group.SmallWithLabelsWidth,
            RibbonAdaptiveGroupState.IconOnly => group.IconOnlyWidth,
            RibbonAdaptiveGroupState.Collapsed => group.CollapsedWidth,
            _ => group.FullWidth
        };
}
