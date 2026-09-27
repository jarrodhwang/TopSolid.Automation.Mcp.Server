using System.Windows;
using System.Windows.Threading;

namespace TopSolid.Automation.AI.Studio.Diagnostics;

/// <summary>
/// Converts unexpected WPF failures into one operator-facing recovery dialog.
/// Terminating AppDomain failures are deliberately log-only because .NET may
/// tear down the process before another WPF window can be shown safely.
/// </summary>
internal sealed class CrashpadHandler
{
    private readonly Func<Window, bool> saveLog;
    private readonly Action safeExit;
    private readonly DiagnosticLog diagnosticLog;
    private int dialogOpen;

    public CrashpadHandler(Func<Window, bool> saveLog, Action safeExit, DiagnosticLog? diagnosticLog = null)
    {
        this.saveLog = saveLog ?? throw new ArgumentNullException(nameof(saveLog));
        this.safeExit = safeExit ?? throw new ArgumentNullException(nameof(safeExit));
        this.diagnosticLog = diagnosticLog ?? App.DiagnosticLog;
    }

    public void HandleDispatcherException(Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);
        diagnosticLog.WriteException("application.dispatcherCrash", exception,
            "Unhandled WPF dispatcher exception");
        Show(exception);
    }

    public void HandleUnhandledException(UnhandledExceptionEventArgs args)
    {
        ArgumentNullException.ThrowIfNull(args);
        if (args.ExceptionObject is Exception exception)
            diagnosticLog.WriteException("application.crash", exception, "Unhandled application exception");
        else
            diagnosticLog.Write("error", "application.crash", "Unhandled application exception: " + args.ExceptionObject);

        // When IsTerminating is true, showing a WPF dialog races process
        // teardown and can make the crash path less reliable than the log.
        if (!args.IsTerminating && args.ExceptionObject is Exception nonTerminating)
            Show(nonTerminating);
    }

    private void Show(Exception exception)
    {
        var application = Application.Current;
        if (application == null || application.Dispatcher.HasShutdownStarted || application.Dispatcher.HasShutdownFinished)
            return;
        if (Interlocked.Exchange(ref dialogOpen, 1) != 0) return;

        void Open()
        {
            try
            {
                if (application.Dispatcher.HasShutdownStarted || application.Dispatcher.HasShutdownFinished) return;
                var dialog = new CrashpadWindow(exception, saveLog, safeExit);
                var owner = application.Windows.OfType<Window>()
                    .FirstOrDefault(window => window != dialog && window.IsVisible && window.IsActive);
                if (owner != null) dialog.Owner = owner;
                dialog.ShowDialog();
            }
            catch (Exception dialogError)
            {
                // A second failure must never replace the original diagnostic.
                diagnosticLog.WriteException("application.crashDialogFailed", dialogError,
                    "The unexpected-error dialog could not be displayed.");
            }
            finally
            {
                Volatile.Write(ref dialogOpen, 0);
            }
        }

        if (application.Dispatcher.CheckAccess()) Open();
        else _ = application.Dispatcher.InvokeAsync(Open, DispatcherPriority.Send);
    }
}
