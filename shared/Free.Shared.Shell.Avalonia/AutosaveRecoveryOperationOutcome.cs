namespace Free.Shared.Shell.Avalonia;

/// <summary>Result of an invocation-scoped guarded document operation. A failed operation does not
/// establish a corrupt snapshot: saving the departing document or native adoption may have failed.</summary>
public enum AutosaveRecoveryOperationOutcome
{
    Canceled,
    Failed,
    Succeeded,
}
