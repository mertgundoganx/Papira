using System.Globalization;
using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;

namespace Papira.Infrastructure;

/// <summary>
/// Carries on with work that nests as deep as its input does on a thread with a stack of its own, once
/// the stack of the calling thread runs low. A stack that overflows ends the process, and nothing can
/// catch it; how deep markup or a layout may nest is bounded, but how much stack the caller's thread has is
/// not — a thread of the pool on macOS has half a megabyte.
/// </summary>
internal static class FreshStack
{
    private const int StackSize = 16 * 1024 * 1024;

    /// <summary>True where the work about to start should move to a fresh stack rather than go deeper here.</summary>
    public static bool Needed => !RuntimeHelpers.TryEnsureSufficientExecutionStack() && !OperatingSystem.IsBrowser() && !OperatingSystem.IsWasi();

    /// <summary>Runs the work on a thread with a large stack of its own, and waits for it.</summary>
    public static T Run<T>(Func<T> work)
    {
        var culture = CultureInfo.CurrentCulture;
        var uiCulture = CultureInfo.CurrentUICulture;
        var rootFontSize = Papira.Html.HtmlValues.RootFontSize;
        T result = default!;
        ExceptionDispatchInfo? failure = null;

        var thread = new Thread(
            () =>
            {
                // The work reads numbers and dates as the caller would.
                CultureInfo.CurrentCulture = culture;
                CultureInfo.CurrentUICulture = uiCulture;
                // What rem refers to is said for the thread the composer runs on; it goes with the work.
                Papira.Html.HtmlValues.EnterRoot(rootFontSize);
                try
                {
                    result = work();
                }
#pragma warning disable CA1031 // Whatever the work throws is thrown again on the calling thread.
                catch (Exception exception)
#pragma warning restore CA1031
                {
                    failure = ExceptionDispatchInfo.Capture(exception);
                }
            },
            StackSize)
        {
            IsBackground = true,
            Name = "Papira deep layout",
        };

        thread.Start();
        thread.Join();
        failure?.Throw();
        return result;
    }

    /// <summary>Runs the work on a thread with a large stack of its own, and waits for it.</summary>
    public static void Run(Action work) => Run<object?>(() =>
    {
        work();
        return null;
    });
}
