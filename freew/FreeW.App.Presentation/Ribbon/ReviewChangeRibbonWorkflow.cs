using Free.Shared.Ribbon;

namespace FreeW.App.Presentation.Ribbon;

public sealed record ReviewChangeRibbonPorts(
    Action? PreviousChange,
    Action? NextChange,
    Action? AcceptSelectedChange,
    Action? RejectSelectedChange)
{
    public Func<bool>? CanResolveRevisions { get; init; }
}

/// <summary>
/// Owns Review &gt; Changes navigation and selected-change routing for both renderers. The host
/// supplies Reviewing Pane selection operations; missing native selection endpoints fail closed.
/// </summary>
public static class ReviewChangeRibbonWorkflow
{
    public static void Register(
        FreeWRibbonCommandBindingPorts bindings,
        ReviewChangeRibbonPorts ports)
    {
        ArgumentNullException.ThrowIfNull(bindings);
        ArgumentNullException.ThrowIfNull(ports);

        BindOptional(FreeWRibbonCommandAction.PreviousChange, ports.PreviousChange);
        BindOptional(FreeWRibbonCommandAction.NextChange, ports.NextChange);
        var accept = BindOptional(FreeWRibbonCommandAction.AcceptThis, ports.AcceptSelectedChange, resolution: true);
        var reject = BindOptional(FreeWRibbonCommandAction.RejectThis, ports.RejectSelectedChange, resolution: true);
        bindings.Register("freew.accept-change", accept);
        bindings.Register("freew.reject-change", reject);

        IRibbonCommand BindOptional(FreeWRibbonCommandAction action, Action? execute, bool resolution = false)
        {
            IRibbonCommand command = execute is null
                ? FreeWRibbonExecutionProfile.UnavailableCommand
                : resolution ? new ResolutionCommand(execute, ports.CanResolveRevisions) : new ActionRibbonCommand(execute);
            return bindings.Bind(action, command);
        }
    }

    private sealed class ResolutionCommand(Action execute, Func<bool>? allowed) : IRibbonStatefulCommand
    {
        public RibbonCommandState GetState() => new(IsEnabled: allowed?.Invoke() ?? true);
        public void Execute(RibbonCommandContext context)
        {
            if (allowed?.Invoke() == false) return;
            execute();
        }
    }
}
