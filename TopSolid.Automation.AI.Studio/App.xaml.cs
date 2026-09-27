using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using System.IO;
using Newtonsoft.Json.Linq;
using TopSolid.Automation.AI.Studio.Diagnostics;
using TopSolid.Automation.AI.Studio.Appearance;
using TopSolid.Automation.AI.Studio.Connections;
using TopSolid.Automation.AI.Studio.Licensing;
using TopSolid.Automation.AI.Studio.Localization;
using TopSolid.Automation.AI.Studio.Mcp;
using TopSolid.Automation.AI.Studio.Settings;

namespace TopSolid.Automation.AI.Studio
{
    /// <summary>
    /// Interaction logic for App.xaml
    /// </summary>
    public partial class App : Application
    {
        public static DiagnosticLog DiagnosticLog { get; } = new();
        private readonly CrashpadHandler crashpad;
        private int safeShutdownRequested;

        public App()
        {
            // Use the Windows-selected Direct3D adapter (NVIDIA/AMD/Intel), retaining WPF's device-loss/software fallback.
            // Offscreen fixture applications set SoftwareOnly explicitly; production never does.
            RenderOptions.ProcessRenderMode = RenderMode.Default;
            crashpad = new CrashpadHandler(SaveCrashLog, SafeShutdown);
            DispatcherUnhandledException += OnDispatcherUnhandledException;
            AppDomain.CurrentDomain.UnhandledException += OnUnhandledException;
            TaskScheduler.UnobservedTaskException += OnUnobservedTaskException;
            DiagnosticLog.Write("info", "application.starting");
        }

        protected override async void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            using var cancellation = new CancellationTokenSource();
            var client = new StdioMcpClient();
            LicenseWindow? startup = null;
            TopSolidThemeFollower? theme = null;
            var handedOff = false;
            try
            {
                var settings = new SettingsStore().Load();
                StudioStrings.Apply(settings.InterfaceLanguage);
                startup = new LicenseWindow();
                startup.EnableConnectionSettings(() => new Connections.TopSolidConnectionWindow(new SettingsStore().Load(), new SettingsStore()) { Owner = startup }.ShowDialog() == true);
                theme = new TopSolidThemeFollower(startup, settings.AppearanceMode);
                startup.Closed += (_, _) => { if (!handedOff) cancellation.Cancel(); };
                startup.Show();
                await Dispatcher.Yield(DispatcherPriority.ContextIdle);
                var retry = false;
                do
                {
                    retry = false;
                    settings = new SettingsStore().Load();
                    startup.ShowChecking();
                    var path = AppSettings.ResolveServerPath(settings.McpServerPath, AppContext.BaseDirectory);
                    await LicenseStartup.RunAsync(async token =>
                    {
                        await client.ConnectAsync(path, settings.TopSolidConnection, settings.TopSolidGatewayToken, token);
                        var connection = await client.CallToolAsync("topsolid_get_status", new JObject(), token);
                        if (!TopSolidConnectionStatus.IsConnected(connection))
                            throw new IOException("TopSolid connection is not available.");
                        return await client.GetLicenseStatusAsync(token);
                    }, status =>
                    {
                        DiagnosticLog.Write("info", "license.startupAllowed", "TopSolid license validity confirmed.");
                        var window = new MainWindow(autoConnect: true, connectedClient: client, licenseStatus: status);
                        MainWindow = window;
                        window.Show();
                        handedOff = true;
                        ShutdownMode = ShutdownMode.OnMainWindowClose;
                        startup.Close();
                    }, async status =>
                    {
                        DiagnosticLog.Write("warning", "license.startupBlocked", status.RequiredLicenseValid == false ? "TopSolid license is not active." : "TopSolid license could not be verified.");
                        // Release the failed helper before opening the separate connection editor.
                        await client.DisposeAsync();
                        if (status.RequiredLicenseValid is null)
                        {
                            var configured = new TopSolidConnectionWindow(new SettingsStore().Load(), new SettingsStore())
                            {
                                Owner = startup
                            }.ShowDialog() == true;
                            if (configured)
                            {
                                retry = true;
                                return;
                            }
                        }
                        startup.ShowResult(status, closeApplication: true);
                        retry = await startup.WaitForRetry();
                    }, cancellation.Token);
                } while (retry && !cancellation.IsCancellationRequested);
            }
            catch (Exception error)
            {
                DiagnosticLog.WriteException("application.startupFailed", error, "Studio startup failed");
                startup?.Close();
                crashpad.HandleDispatcherException(error);
            }
            finally
            {
                theme?.Dispose();
                if (!handedOff) await client.DisposeAsync();
            }
            if (!handedOff) Shutdown(1);
        }

        private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs args)
        {
            // Keep the dispatcher alive long enough for the operator to save
            // diagnostics or close the application safely.
            args.Handled = true;
            crashpad.HandleDispatcherException(args.Exception);
        }

        private void OnUnhandledException(object? sender, UnhandledExceptionEventArgs args)
        {
            crashpad.HandleUnhandledException(args);
        }

        private static void OnUnobservedTaskException(object? sender, UnobservedTaskExceptionEventArgs args)
        {
            DiagnosticLog.WriteException("application.unobservedTaskException", args.Exception,
                "Unobserved task exception");
            args.SetObserved();
        }

        private bool SaveCrashLog(Window owner)
        {
            if (MainWindow is MainWindow main && main.IsLoaded)
                return main.SaveDiagnosticLog(owner);

            var picker = new Microsoft.Win32.SaveFileDialog
            {
                Title = StudioStrings.Get("Dialog.SaveLog"),
                Filter = StudioStrings.Get("Dialog.RawLogFilter"),
                DefaultExt = ".log",
                AddExtension = true,
                OverwritePrompt = true,
                FileName = $"TopSolid-AI-crash-log-{DateTime.Now:yyyyMMdd-HHmmss}.log"
            };
            if (picker.ShowDialog(owner) != true)
            {
                DiagnosticLog.Write("info", "crashpad.logExportCancelled");
                return false;
            }

            var content = DiagnosticLog.ReadCurrentLog() ?? DiagnosticLog.ReadCurrentTail() ?? "No current-session diagnostic records were available.";
            var path = Path.GetFullPath(picker.FileName);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, content, new System.Text.UTF8Encoding(false));
            DiagnosticLog.Write("info", "crashpad.rawLogExported", data: new Newtonsoft.Json.Linq.JObject { ["path"] = path });
            return true;
        }

        private async void SafeShutdown()
        {
            if (Interlocked.Exchange(ref safeShutdownRequested, 1) != 0) return;
            try
            {
                if (MainWindow is MainWindow main)
                    await main.CloseForCrashAsync();
            }
            catch (Exception error)
            {
                DiagnosticLog.WriteException("application.safeShutdownFailed", error,
                    "The application could not complete graceful cleanup before exit.");
            }
            finally
            {
                if (!Dispatcher.HasShutdownStarted && !Dispatcher.HasShutdownFinished) Shutdown(1);
            }
        }
    }

}
