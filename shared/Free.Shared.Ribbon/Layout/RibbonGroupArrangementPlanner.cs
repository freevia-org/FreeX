namespace Free.Shared.Ribbon;

/// <summary>
/// Resolves the controls a renderer lays out for a group in one adaptive state: the authored order,
/// or the group's <see cref="RibbonGroup.Arrangements"/> entry for that state, as rows separated by
/// <see cref="RibbonRowBreak"/>.
/// </summary>
public static class RibbonGroupArrangementPlanner
{
    public static IReadOnlyList<RibbonControl> ControlsFor(RibbonGroup group, RibbonAdaptiveGroupState state)
    {
        var arrangement = group.Arrangements?.FirstOrDefault(candidate => candidate.State == state);
        if (arrangement is null)
            return group.Controls;

        var byCommand = new Dictionary<string, RibbonControl>(StringComparer.Ordinal);
        foreach (var control in group.Controls)
        {
            if (control is RibbonRowBreak or RibbonSeparator || string.IsNullOrEmpty(control.CommandId.Value))
                continue;
            byCommand.TryAdd(control.CommandId.Value, control);
        }

        var controls = new List<RibbonControl>();
        foreach (var row in arrangement.Rows)
        {
            if (controls.Count > 0)
                controls.Add(new RibbonRowBreak());
            foreach (var commandId in row)
            {
                if (!byCommand.TryGetValue(commandId, out var control))
                    throw new InvalidOperationException(
                        $"Ribbon group '{group.Id}' arranges unknown command '{commandId}' for {state}.");
                controls.Add(control);
            }
        }

        return controls;
    }
}
