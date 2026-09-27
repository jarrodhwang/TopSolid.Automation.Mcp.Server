using TopSolid.Automation.AI.Studio.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using TopSolid.Automation.AI.Studio;
using TopSolid.Automation.AI.Studio.Localization;

namespace TopSolid.Automation.Tests;

internal static class CrashpadTests
{
    public static Task TerminatingExceptionIsPersistedWithoutUnsafeUi()
    {
        var directory = Path.Combine(Path.GetTempPath(), "TopSolid.Automation.Tests", Guid.NewGuid().ToString("N"));
        var log = new DiagnosticLog(directory, "crashpad-test");
        var safeExitCalled = false;
        try
        {
            var handler = new CrashpadHandler(_ => false, () => safeExitCalled = true, log);
            handler.HandleUnhandledException(new UnhandledExceptionEventArgs(
                new InvalidOperationException("crashpad-test-marker"), isTerminating: true));

            var content = log.ReadCurrentLog() ?? "";
            Check.True(content.Contains("application.crash", StringComparison.Ordinal),
                "Terminating exception was not written to the current session log");
            Check.True(content.Contains("crashpad-test-marker", StringComparison.Ordinal),
                "Terminating exception details were not retained");
            Check.True(!safeExitCalled, "The terminating background handler must not invoke UI shutdown callbacks");
        }
        finally
        {
            if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true);
        }
        return Task.CompletedTask;
    }

    public static Task UiExposesSaveAndSafeExitActions()
    {
        RenderOptions.ProcessRenderMode = System.Windows.Interop.RenderMode.SoftwareOnly;
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            var dispatcher = Dispatcher.CurrentDispatcher;
            dispatcher.BeginInvoke(async () =>
            {
                Application? application = null;
                try
                {
                    application = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                    application.Resources.MergedDictionaries.Add(new ResourceDictionary
                    {
                        Source = new Uri("/TopSolid.Automation.AI.Studio;component/Appearance/TopSolidStyles.xaml", UriKind.Relative)
                    });
                    StudioStrings.Apply("en");
                    var saved = false;
                    var exited = false;
                    var window = new CrashpadWindow(new InvalidOperationException("fixture-error"), _ => { saved = true; return true; }, () => exited = true)
                    {
                        ShowInTaskbar = false,
                        ShowActivated = false,
                        Left = -20000,
                        Top = -20000
                    };
                    window.Show();
                    await dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
                    var buttons = FindVisualChildren<Button>(window).ToArray();
                    var save = buttons.FirstOrDefault(button => button.MinWidth == 130);
                    var exit = buttons.FirstOrDefault(button => button.MinWidth == 150);
                    Check.True(save != null && exit != null, "Crashpad dialog must expose save-log and safe-exit actions");
                    save!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Check.True(saved, "Crashpad save action did not invoke the diagnostic export callback");
                    exit!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    await dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
                    Check.True(exited && !window.IsVisible, "Crashpad safe-exit action did not close the dialog");
                    completion.TrySetResult();
                }
                catch (Exception error) { completion.TrySetException(error); }
                finally { application?.Shutdown(); dispatcher.BeginInvokeShutdown(DispatcherPriority.Background); }
            });
            Dispatcher.Run();
        }) { IsBackground = true, Name = "TopSolid crashpad UI fixture" };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return completion.Task;
    }

    private static IEnumerable<T> FindVisualChildren<T>(DependencyObject root) where T : DependencyObject
    {
        for (var index = 0; index < VisualTreeHelper.GetChildrenCount(root); index++)
        {
            var child = VisualTreeHelper.GetChild(root, index);
            if (child is T match) yield return match;
            foreach (var descendant in FindVisualChildren<T>(child)) yield return descendant;
        }
    }
}
