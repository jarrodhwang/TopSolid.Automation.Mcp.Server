using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using TopSolid.Automation.AI.Studio.Appearance;
using TopSolid.Automation.AI.Studio.Localization;
using TopSolid.Automation.Mcp.Contracts;

namespace TopSolid.Automation.AI.Studio;

/// <summary>Startup progress, blocked-start explanation and read-only license inspection share one native dialog.</summary>
public sealed class LicenseWindow : Window
{
    private readonly TextBlock message = new() { FontSize = 15, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock note = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 12) };
    private readonly TextBlock checkedAt = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 10, 0, 0) };
    private readonly ProgressBar progress = new() { IsIndeterminate = true, Height = 5, Margin = new Thickness(0, 4, 0, 12) };
    private readonly Grid summary = new();
    private readonly Button close = new() { IsCancel = true, IsDefault = true, MinWidth = 110 };
    private readonly TaskCompletionSource closed = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly Button connectionSettings = new() { Margin = new Thickness(0, 0, 10, 0), Visibility = Visibility.Collapsed };
    private TaskCompletionSource<bool> retry = new(TaskCreationOptions.RunContinuationsAsynchronously);
    internal void EnableConnectionSettings(Func<bool> configure)
    {
        connectionSettings.SetResourceReference(ContentProperty, "Ui.Nav.TopSolidConnection");
        connectionSettings.Click += (_, _) => { if (configure()) retry.TrySetResult(true); };
    }
    internal async Task<bool> WaitForRetry() => await Task.WhenAny(retry.Task, closed.Task) == retry.Task && await retry.Task;
    internal void ShowChecking()
    {
        snapshot = null; connectionSettings.Visibility = Visibility.Collapsed;
        retry = new(TaskCreationOptions.RunContinuationsAsynchronously); Render();
    }
    private TopSolidLicenseStatus? snapshot;
    private bool exitAfterClose;
    internal Task ClosedTask => closed.Task;
    internal TopSolidLicenseStatus? Snapshot => snapshot;

    public LicenseWindow()
    {
        StudioStrings.InitializeResources(this);
        SetResourceReference(TitleProperty, "Ui.License.Title");
        Icon = TopSolidIcons.Get("license");
        Width = 560; Height = 320; MinWidth = 500; MinHeight = 280; ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        TopSolidTheme.ApplyWindow(this);
        var root = new DockPanel();
        var title = new TextBlock { FontSize = 16, FontWeight = FontWeights.SemiBold };
        title.SetResourceReference(TextBlock.TextProperty, "Ui.License.Title");
        var header = DialogLayout.Toolbar(DialogLayout.Heading(Icon, title)); DockPanel.SetDock(header, Dock.Top); root.Children.Add(header);
        var actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        actions.Children.Add(connectionSettings);
        DialogLayout.Command(close, "cancel"); close.Click += (_, _) => Close(); actions.Children.Add(close);
        var footer = DialogLayout.Footer(actions); DockPanel.SetDock(footer, Dock.Bottom); root.Children.Add(footer);
        var body = new StackPanel();
        body.Children.Add(message); body.Children.Add(note); body.Children.Add(progress);
        body.Children.Add(summary); body.Children.Add(checkedAt);
        note.SetResourceReference(TextBlock.ForegroundProperty, "MutedTextBrush");
        checkedAt.SetResourceReference(TextBlock.ForegroundProperty, "MutedTextBrush");
        root.Children.Add(DialogLayout.Body(new ScrollViewer { Content = body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled })); Content = root;
        StudioStrings.Changed += Render;
        Closed += (_, _) => { StudioStrings.Changed -= Render; closed.TrySetResult(); };
        Render();
    }

    public void ShowResult(TopSolidLicenseStatus status, bool closeApplication = false)
    {
        snapshot = status; exitAfterClose = closeApplication; Render();
        connectionSettings.Visibility = closeApplication ? Visibility.Visible : Visibility.Collapsed;
    }

    private void Render()
    {
        var checking = snapshot == null;
        progress.Visibility = checking ? Visibility.Visible : Visibility.Collapsed;
        progress.IsIndeterminate = checking;
        close.Content = StudioStrings.Get(checking ? "Common.Cancel" : exitAfterClose ? "License.Exit" : "Common.Close");
        message.Text = StudioStrings.Get(checking ? "License.Checking" : snapshot!.CanStart ? "License.Allowed" :
            snapshot.RequiredLicenseValid == false ? "License.Denied" : "License.Unavailable");
        note.Text = StudioStrings.Get(checking ? "License.CheckingNote" : snapshot!.CanStart ? "License.Required" :
            snapshot.RequiredLicenseValid == false ? "License.DeniedNote" : "License.UnavailableNote");
        checkedAt.Text = snapshot?.CheckedAtUtc > DateTimeOffset.MinValue ? StudioStrings.Get("License.CheckedAt", snapshot.CheckedAtUtc.ToLocalTime().ToString("g", CultureInfo.CurrentCulture)) : "";
        checkedAt.Visibility = string.IsNullOrEmpty(checkedAt.Text) ? Visibility.Collapsed : Visibility.Visible;
        summary.Children.Clear(); summary.RowDefinitions.Clear(); summary.ColumnDefinitions.Clear();
        summary.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(155) });
        summary.ColumnDefinitions.Add(new ColumnDefinition());
        if (snapshot != null)
        {
            Field(summary, "License.Active", ActiveStatus(snapshot.RequiredLicenseValid));
            Field(summary, "License.Expiration", Expiration(snapshot));
        }
    }

    private static void Field(Grid target, string key, string value)
    {
        var row = target.RowDefinitions.Count;
        target.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var label = new TextBlock { Text = StudioStrings.Get(key), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 5, 12, 5) };
        label.SetResourceReference(TextBlock.ForegroundProperty, "MutedTextBrush");
        var text = new TextBlock { Text = value, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 5, 0, 5) };
        Grid.SetRow(label, row); Grid.SetRow(text, row); Grid.SetColumn(text, 1); target.Children.Add(label); target.Children.Add(text);
    }
    private static string Expiration(TopSolidLicenseStatus status)
    {
        var expiration = status.Licenses.Where(license => license.Active && license.ExpirationDate.HasValue)
            .Select(license => license.ExpirationDate!.Value).OrderBy(date => date).FirstOrDefault();
        return expiration == default ? StudioStrings.Get("License.NoExpiration") : expiration.ToString("yyyy-MM-dd", CultureInfo.CurrentCulture);
    }
    private static string ActiveStatus(bool? value) => StudioStrings.Get(value == true ? "License.Yes" : value == false ? "License.No" : "License.NotVerified");
}
