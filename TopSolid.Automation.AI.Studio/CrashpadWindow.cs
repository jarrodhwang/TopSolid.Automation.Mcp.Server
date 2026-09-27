using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using TopSolid.Automation.AI.Studio.Appearance;
using TopSolid.Automation.AI.Studio.Diagnostics;
using TopSolid.Automation.AI.Studio.Localization;

namespace TopSolid.Automation.AI.Studio;

/// <summary>Last-resort recovery UI for a handled unexpected Studio failure.</summary>
internal sealed class CrashpadWindow : Window
{
    private readonly Func<Window, bool> saveLog;
    private readonly Action safeExit;
    private readonly Button saveButton;
    private readonly TextBlock status;
    private int actionRunning;
    private bool exitRequested;

    public CrashpadWindow(Exception exception, Func<Window, bool> saveLog, Action safeExit)
    {
        ArgumentNullException.ThrowIfNull(exception);
        this.saveLog = saveLog ?? throw new ArgumentNullException(nameof(saveLog));
        this.safeExit = safeExit ?? throw new ArgumentNullException(nameof(safeExit));

        StudioStrings.InitializeResources(this);
        SetResourceReference(TitleProperty, "Crashpad.Title");
        Icon = TopSolidIcons.Get("error");
        Width = 700;
        Height = 470;
        MinWidth = 560;
        MinHeight = 360;
        ShowInTaskbar = true;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        TopSolidTheme.ApplyWindow(this);

        var root = new DockPanel();
        var actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };

        saveButton = new Button { MinWidth = 130, IsDefault = true };
        saveButton.SetResourceReference(ContentControl.ContentProperty, "Crashpad.SaveLog");
        DialogLayout.Command(saveButton, "save");
        saveButton.Click += SaveLog_Click;
        actions.Children.Add(saveButton);

        var exit = new Button { MinWidth = 150, Margin = new Thickness(10, 0, 0, 0) };
        exit.SetResourceReference(ContentControl.ContentProperty, "Crashpad.Exit");
        DialogLayout.Command(exit, "cancel");
        exit.Click += (_, _) => ExitSafely();
        actions.Children.Add(exit);
        var footer = DialogLayout.Footer(actions);
        DockPanel.SetDock(footer, Dock.Bottom);
        root.Children.Add(footer);

        var title = new TextBlock { FontSize = 16, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap };
        title.SetResourceReference(TextBlock.TextProperty, "Crashpad.Title");
        var header = DialogLayout.Toolbar(DialogLayout.Heading(Icon, title));
        DockPanel.SetDock(header, Dock.Top);
        root.Children.Add(header);

        var body = new StackPanel();
        var message = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 14 };
        message.SetResourceReference(TextBlock.TextProperty, "Crashpad.Message");
        body.Children.Add(message);

        var note = new TextBlock { Margin = new Thickness(0, 10, 0, 10), TextWrapping = TextWrapping.Wrap };
        note.SetResourceReference(TextBlock.TextProperty, "Crashpad.Note");
        note.SetResourceReference(TextBlock.ForegroundProperty, "MutedTextBrush");
        body.Children.Add(note);

        var details = new Expander { IsExpanded = false };
        details.SetResourceReference(HeaderedContentControl.HeaderProperty, "Ui.Error.Details");
        var detailText = new TextBox
        {
            Text = exception.ToString()[..Math.Min(exception.ToString().Length, 24000)],
            IsReadOnly = true,
            FontFamily = new FontFamily("Consolas"),
            FontSize = 12,
            MaxHeight = 210,
            TextWrapping = TextWrapping.Wrap,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto
        };
        details.Content = detailText;
        body.Children.Add(details);

        status = new TextBlock { Margin = new Thickness(0, 12, 0, 0), TextWrapping = TextWrapping.Wrap };
        status.SetResourceReference(TextBlock.ForegroundProperty, "MutedTextBrush");
        body.Children.Add(status);
        root.Children.Add(DialogLayout.Body(new ScrollViewer
        {
            Content = body,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
        }));
        Content = root;
        Closing += (_, args) =>
        {
            if (exitRequested) return;
            args.Cancel = true;
            RequestSafeExit();
        };
    }

    private void SaveLog_Click(object sender, RoutedEventArgs e)
    {
        if (Interlocked.Exchange(ref actionRunning, 1) != 0) return;
        saveButton.IsEnabled = false;
        try
        {
            if (saveLog(this))
            {
                status.Text = StudioStrings.Get("Crashpad.LogSaved");
                App.DiagnosticLog.Write("info", "crashpad.logSaved");
            }
            else
            {
                status.Text = StudioStrings.Get("Crashpad.LogNotSaved");
            }
        }
        catch (Exception error)
        {
            App.DiagnosticLog.WriteException("crashpad.logSaveFailed", error, "Crashpad log export failed.");
            status.Text = StudioStrings.Get("Crashpad.LogSaveFailed");
        }
        finally
        {
            saveButton.IsEnabled = true;
            Volatile.Write(ref actionRunning, 0);
        }
    }

    private void ExitSafely() => RequestSafeExit();

    private void RequestSafeExit()
    {
        if (exitRequested) return;
        exitRequested = true;
        App.DiagnosticLog.Write("warning", "crashpad.safeExitRequested");
        Dispatcher.BeginInvoke(new Action(() =>
        {
            try { if (IsVisible) Close(); }
            finally { safeExit(); }
        }), System.Windows.Threading.DispatcherPriority.Send);
    }
}
