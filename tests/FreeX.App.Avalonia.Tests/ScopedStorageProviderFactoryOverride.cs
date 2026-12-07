using System.Reflection;
using global::Avalonia.Controls.Platform;
using global::Avalonia.Threading;

namespace FreeX.App.Avalonia.Tests;

/// <summary>
/// Test-only access to the normal7 runtime's unstable locator scope. The locator is intentionally
/// absent from its public reference API. This uses its real scope and public factory seam; it does
/// not alter framework references, production code, provider selection, or interface guards.
/// Runtime source contract: AvaloniaLocator.EnterScope(), Current/CurrentMutable,
/// Bind&lt;TService&gt;(), and RegistrationHelper&lt;TService&gt;.ToConstant&lt;TImpl&gt;(TImpl).
/// </summary>
internal static class ScopedStorageProviderFactoryOverride
{
    public static IDisposable Enter(IStorageProviderFactory factory)
    {
        ArgumentNullException.ThrowIfNull(factory);
        VerifyUiThread();
        var locatorType = typeof(global::Avalonia.AvaloniaObject).Assembly
            .GetType("Avalonia.AvaloniaLocator", throwOnError: true)!;
        var current = locatorType.GetProperty("Current", BindingFlags.Public | BindingFlags.Static)
            ?? throw new InvalidOperationException("Pinned locator Current contract is unavailable.");
        var mutable = locatorType.GetProperty("CurrentMutable", BindingFlags.Public | BindingFlags.Static)
            ?? throw new InvalidOperationException("Pinned locator CurrentMutable contract is unavailable.");
        var priorCurrent = current.GetValue(null)
            ?? throw new InvalidOperationException("The headless runtime has no current locator.");
        var priorMutable = mutable.GetValue(null)
            ?? throw new InvalidOperationException("The headless runtime has no mutable locator.");
        var enterScope = locatorType.GetMethod("EnterScope", BindingFlags.Public | BindingFlags.Static,
            binder: null, types: Type.EmptyTypes, modifiers: null)
            ?? throw new InvalidOperationException("Pinned locator EnterScope contract is unavailable.");
        if (enterScope.ReturnType != typeof(IDisposable))
            throw new InvalidOperationException("Pinned locator scope return contract changed.");
        var scope = (IDisposable)(enterScope.Invoke(null, null)
            ?? throw new InvalidOperationException("The locator did not create its real scope."));
        var lease = new ScopeLease(scope, current, mutable, priorCurrent, priorMutable);
        try
        {
            var scopedMutable = mutable.GetValue(null)
                ?? throw new InvalidOperationException("The locator scope has no mutable instance.");
            var bind = locatorType.GetMethods(BindingFlags.Public | BindingFlags.Instance)
                .Single(method => method.Name == "Bind" && method.IsGenericMethodDefinition &&
                    method.GetGenericArguments().Length == 1 && method.GetParameters().Length == 0);
            var registration = bind.MakeGenericMethod(typeof(IStorageProviderFactory))
                .Invoke(scopedMutable, null)
                ?? throw new InvalidOperationException("The locator did not create a factory registration.");
            var toConstant = registration.GetType().GetMethods(BindingFlags.Public | BindingFlags.Instance)
                .Single(method => method.Name == "ToConstant" && method.IsGenericMethodDefinition &&
                    method.GetGenericArguments().Length == 1 && method.GetParameters().Length == 1);
            var boundLocator = toConstant.MakeGenericMethod(typeof(IStorageProviderFactory))
                .Invoke(registration, [factory]);
            if (!ReferenceEquals(boundLocator, scopedMutable))
                throw new InvalidOperationException("The factory was not registered on this locator scope.");
            return lease;
        }
        catch
        {
            lease.Dispose();
            throw;
        }
    }

    private static void VerifyUiThread()
    {
        if (!Dispatcher.UIThread.CheckAccess())
            throw new InvalidOperationException("Storage factory scope must enter and restore on the headless UI thread.");
    }

    private sealed class ScopeLease(
        IDisposable scope,
        PropertyInfo current,
        PropertyInfo mutable,
        object priorCurrent,
        object priorMutable) : IDisposable
    {
        private bool _disposed;
        public void Dispose()
        {
            if (_disposed) return;
            VerifyUiThread();
            scope.Dispose();
            _disposed = true;
            if (!ReferenceEquals(current.GetValue(null), priorCurrent) ||
                !ReferenceEquals(mutable.GetValue(null), priorMutable))
                throw new InvalidOperationException("The real locator scope did not restore both original resolvers.");
        }
    }
}
