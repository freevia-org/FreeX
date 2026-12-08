using System.Globalization;
using Avalonia.Controls;
using Free.Shared.AppServices;

namespace Free.Shared.Shell.Avalonia;

public sealed record AvaloniaAutosaveRecoveryMessages(
    string Title,
    string NoCandidatesMessage,
    string FailureMessageFormat);

/// <summary>
/// Avalonia host policy for startup and user-invoked autosave recovery.
/// Product adapters retain their offer text, typed restore callbacks, and recovery sessions.
/// </summary>
public static class AvaloniaAutosaveRecoveryHost
{
    public static async Task<bool> OfferStartupAsync<TPlan, TOffer>(
        Window owner,
        Func<bool> currentWindowHasExplicitDocument,
        Func<IReadOnlyList<TPlan>> planRecoveries,
        Func<TPlan, int, TOffer> createOffer,
        Func<TOffer, ValueTask<bool>> promptAsync,
        Func<TPlan, bool> recoverInCurrentWindow,
        Func<TPlan, Task<bool>> recoverInNewWindowAsync,
        Action<TPlan, bool, bool> completeRecoveryResult)
        where TPlan : IAutosaveRecoveryPlan
    {
        ArgumentNullException.ThrowIfNull(currentWindowHasExplicitDocument);
        Validate(
            owner,
            planRecoveries,
            createOffer,
            promptAsync,
            recoverInCurrentWindow,
            recoverInNewWindowAsync,
            completeRecoveryResult);

        try
        {
            var hasExplicitDocument = currentWindowHasExplicitDocument();
            var result = await AutosaveRecoveryWorkflow.RunAsync(
                planRecoveries(),
                AutosaveRecoveryPromptMode.StartupQuotedDisplayName,
                createOffer,
                promptAsync,
                async (recovery, useCurrentWindow) =>
                {
                    if (useCurrentWindow && !hasExplicitDocument)
                        return recoverInCurrentWindow(recovery);

                    var recovered = await recoverInNewWindowAsync(recovery);
                    completeRecoveryResult(recovery, true, recovered);
                    return recovered;
                });

            return result.AnyAccepted;
        }
        catch
        {
            // Startup recovery is best-effort and must never block opening the application.
            return false;
        }
    }

    public static Task<bool> RecoverManuallyAsync<TPlan, TOffer>(
        Window owner,
        AvaloniaAutosaveRecoveryMessages messages,
        Func<IReadOnlyList<TPlan>> planRecoveries,
        Func<TPlan, int, TOffer> createOffer,
        Func<TOffer, ValueTask<bool>> promptAsync,
        Func<Task<bool>>? confirmDiscardOrSaveAsync,
        Func<TPlan, bool> recoverInCurrentWindow,
        Func<TPlan, Task<bool>> recoverInNewWindowAsync,
        Action<TPlan, bool, bool> completeRecoveryResult)
        where TPlan : IAutosaveRecoveryPlan =>
        RecoverManuallyAsync(
            owner,
            messages,
            planRecoveries,
            createOffer,
            promptAsync,
            confirmDiscardOrSaveAsync,
            recoverInCurrentWindow,
            recoverInNewWindowAsync,
            completeRecoveryResult,
            AvaloniaAutosaveRecoveryDialogs.Instance);

    internal static async Task<bool> RecoverManuallyAsync<TPlan, TOffer>(
        Window owner,
        AvaloniaAutosaveRecoveryMessages messages,
        Func<IReadOnlyList<TPlan>> planRecoveries,
        Func<TPlan, int, TOffer> createOffer,
        Func<TOffer, ValueTask<bool>> promptAsync,
        Func<Task<bool>>? confirmDiscardOrSaveAsync,
        Func<TPlan, bool> recoverInCurrentWindow,
        Func<TPlan, Task<bool>> recoverInNewWindowAsync,
        Action<TPlan, bool, bool> completeRecoveryResult,
        IAvaloniaAutosaveRecoveryDialogs dialogs)
        where TPlan : IAutosaveRecoveryPlan
    {
        ArgumentNullException.ThrowIfNull(messages);
        Validate(
            owner,
            planRecoveries,
            createOffer,
            promptAsync,
            recoverInCurrentWindow,
            recoverInNewWindowAsync,
            completeRecoveryResult);
        ArgumentNullException.ThrowIfNull(dialogs);

        try
        {
            var recoveries = planRecoveries();
            if (recoveries.Count == 0)
            {
                await dialogs.ShowNoCandidatesAsync(owner, messages.NoCandidatesMessage, messages.Title);
                return false;
            }

            var result = await AutosaveRecoveryWorkflow.RunAsync(
                recoveries,
                AutosaveRecoveryPromptMode.Manual,
                createOffer,
                promptAsync,
                async (recovery, useCurrentWindow) =>
                {
                    if (useCurrentWindow)
                    {
                        if (confirmDiscardOrSaveAsync is not null &&
                            !await confirmDiscardOrSaveAsync())
                        {
                            completeRecoveryResult(recovery, false, false);
                            return false;
                        }

                        return recoverInCurrentWindow(recovery);
                    }

                    var recovered = await recoverInNewWindowAsync(recovery);
                    completeRecoveryResult(recovery, true, recovered);
                    return recovered;
                });

            return result.AnyRecovered;
        }
        catch (Exception ex)
        {
            await dialogs.ShowFailureAsync(
                owner,
                string.Format(CultureInfo.CurrentCulture, messages.FailureMessageFormat, ex.Message),
                messages.Title);
            return false;
        }
    }

    /// <summary>Recovery presentation for a separately owned canonical document session. The operation
    /// owns its dirty/adoption gate and reports cancellation separately from failure. Neither one
    /// proves snapshot corruption, so only a successful operation completes/deletes the candidate.</summary>
    public static Task<bool> RecoverOwnedAsync(
        Window owner,
        AutosaveRecoveryProfile profile,
        Func<IReadOnlyList<AutosaveRecoveryPlan>> planRecoveries,
        Func<bool> hasExplicitDocument,
        Func<bool> isCurrent,
        Func<AutosaveRecoveryPlan, bool, Task<AutosaveRecoveryOperationOutcome>> recoverAsync,
        bool manual,
        Func<string, string?>? getText = null,
        Func<string, bool?>? promptOverride = null) =>
        RecoverOwnedAsync(owner, profile, planRecoveries, hasExplicitDocument, isCurrent, recoverAsync,
            manual, getText, offer => promptOverride?.Invoke(offer.Prompt) is { } response
                ? ValueTask.FromResult(response)
                : new ValueTask<bool>(AvaloniaAutosaveRecoveryPromptDialog.ShowAsync(owner, offer.Prompt, profile, getText)),
            AvaloniaAutosaveRecoveryDialogs.Instance);

    internal static async Task<bool> RecoverOwnedAsync(
        Window owner,
        AutosaveRecoveryProfile profile,
        Func<IReadOnlyList<AutosaveRecoveryPlan>> planRecoveries,
        Func<bool> hasExplicitDocument,
        Func<bool> isCurrent,
        Func<AutosaveRecoveryPlan, bool, Task<AutosaveRecoveryOperationOutcome>> recoverAsync,
        bool manual,
        Func<string, string?>? getText,
        Func<AutosaveRecoveryOffer, ValueTask<bool>> promptAsync,
        IAvaloniaAutosaveRecoveryDialogs dialogs)
    {
        ArgumentNullException.ThrowIfNull(owner);
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentNullException.ThrowIfNull(planRecoveries);
        ArgumentNullException.ThrowIfNull(hasExplicitDocument);
        ArgumentNullException.ThrowIfNull(isCurrent);
        ArgumentNullException.ThrowIfNull(recoverAsync);
        ArgumentNullException.ThrowIfNull(promptAsync);
        ArgumentNullException.ThrowIfNull(dialogs);
        var text = profile.ResolveText(getText);
        var anyRecovered = false;
        try
        {
            EnsureCurrent();
            var explicitDocument = hasExplicitDocument();
            EnsureCurrent();
            var plans = planRecoveries();
            EnsureCurrent();
            if (manual && plans.Count == 0)
            {
                await dialogs.ShowNoCandidatesAsync(owner, text.NoDocumentsMessage, text.Title);
                return false;
            }
            var mode = manual ? AutosaveRecoveryPromptMode.Manual : AutosaveRecoveryPromptMode.StartupQuotedDisplayName;
            var result = await AutosaveRecoveryWorkflow.RunAsync(plans, mode,
                (plan, remaining) => profile.CreateOffer(plan, remaining, mode, getText),
                async offer =>
                {
                    EnsureCurrent();
                    var accepted = await promptAsync(offer);
                    // A stale chooser is cancellation, never an explicit startup decline.
                    EnsureCurrent();
                    return accepted;
                },
                async (plan, useCurrent) =>
                {
                    EnsureCurrent();
                    var outcome = await recoverAsync(plan, useCurrent && (manual || !explicitDocument));
                    EnsureCurrent();
                    if (!Enum.IsDefined(outcome)) throw new ArgumentOutOfRangeException(nameof(outcome));
                    if (outcome != AutosaveRecoveryOperationOutcome.Succeeded) return false;
                    anyRecovered = true;
                    profile.Complete(plan, accepted: true, recovered: true);
                    return true;
                });
            return result.AnyRecovered;
        }
        catch (OperationCanceledException) { return anyRecovered; }
        catch (Exception error)
        {
            if (manual && Current())
                await dialogs.ShowFailureAsync(owner,
                    string.Format(CultureInfo.CurrentCulture, text.FailureMessageFormat, error.Message), text.Title);
            return anyRecovered;
        }
        bool Current()
        {
            try { return isCurrent(); }
            catch { return false; }
        }
        void EnsureCurrent()
        {
            if (!Current()) throw new OperationCanceledException("The recovery invocation is no longer current.");
        }
    }

    private static void Validate<TPlan, TOffer>(
        Window owner,
        Func<IReadOnlyList<TPlan>> planRecoveries,
        Func<TPlan, int, TOffer> createOffer,
        Func<TOffer, ValueTask<bool>> promptAsync,
        Func<TPlan, bool> recoverInCurrentWindow,
        Func<TPlan, Task<bool>> recoverInNewWindowAsync,
        Action<TPlan, bool, bool> completeRecoveryResult)
    {
        ArgumentNullException.ThrowIfNull(owner);
        ArgumentNullException.ThrowIfNull(planRecoveries);
        ArgumentNullException.ThrowIfNull(createOffer);
        ArgumentNullException.ThrowIfNull(promptAsync);
        ArgumentNullException.ThrowIfNull(recoverInCurrentWindow);
        ArgumentNullException.ThrowIfNull(recoverInNewWindowAsync);
        ArgumentNullException.ThrowIfNull(completeRecoveryResult);
    }
}

internal interface IAvaloniaAutosaveRecoveryDialogs
{
    Task ShowNoCandidatesAsync(Window owner, string message, string title);

    Task ShowFailureAsync(Window owner, string message, string title);
}

internal sealed class AvaloniaAutosaveRecoveryDialogs : IAvaloniaAutosaveRecoveryDialogs
{
    public static AvaloniaAutosaveRecoveryDialogs Instance { get; } = new();

    private AvaloniaAutosaveRecoveryDialogs()
    {
    }

    public Task ShowNoCandidatesAsync(Window owner, string message, string title) =>
        AvaloniaUserMessageDialog.ShowAsync(
            owner,
            message,
            title,
            UserMessageIcon.Information);

    public Task ShowFailureAsync(Window owner, string message, string title) =>
        AvaloniaUserMessageDialog.ShowErrorAsync(owner, message, title);
}
