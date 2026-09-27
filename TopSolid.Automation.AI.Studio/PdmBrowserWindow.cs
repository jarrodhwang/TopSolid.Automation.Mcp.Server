using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Newtonsoft.Json.Linq;
using TopSolid.Automation.AI.Studio.Appearance;
using TopSolid.Automation.AI.Studio.Chat;
using TopSolid.Automation.AI.Studio.Localization;
using TopSolid.Automation.AI.Studio.Mcp;
using TopSolid.Automation.AI.Studio.Preview;

namespace TopSolid.Automation.AI.Studio;

// One card surface for native navigation, receipt-backed selection and read-only preview.
internal class PdmBrowserWindow : Window
{
    internal sealed record RootEntry(JObject Row, string Kind);
    internal sealed record RootPage(IReadOnlyList<RootEntry> Entries, bool HasMore);
    private sealed record Card(string Name, string Kind, string Path, string Icon, JObject? Row, string? ChoiceKey = null);
    private sealed class Scope(Card? parent, CamMethodBrowser.Pages? pages = null)
    {
        internal Card? Parent = parent;
        internal CamMethodBrowser.Pages? Pages = pages;
        internal List<Card> Cards = [];
        internal string Search = "";
        internal Card? Selection;
    }
    private readonly IMcpClient client;
    private readonly Func<JObject, bool>? isSelectable;
    private readonly Func<JObject, CancellationToken, Task<JObject?>>? resolveSelection;
    private readonly Func<CancellationToken, Task<RootPage>>? loadMoreRootPage;
    // WPF uses device-independent pixels: 12pt is approximately 16px at 96 DPI.
    private readonly ListBox cards = new() { BorderThickness = new Thickness(0), Background = Brushes.Transparent, FontSize = 16, HorizontalContentAlignment = HorizontalAlignment.Stretch };
    private readonly TextBox search = new() { FontSize = 14, MinHeight = 32, Padding = new Thickness(6, 3, 6, 3), VerticalContentAlignment = VerticalAlignment.Center };
    private readonly TextBlock path = new() { FontSize = 14, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(2, 3, 2, 4) };
    private readonly TextBlock status = new() { TextWrapping = TextWrapping.Wrap, Visibility = Visibility.Collapsed, Margin = new Thickness(2) };
    private readonly Button choose, back, more, retry;
    private readonly GraphicPreviewPane preview;
    private readonly CancellationTokenSource lifetime = new();
    private readonly Stack<Scope> history = new();
    private Scope scope = new(null);
    private UserQuestion? question;
    private TaskCompletionSource<QuestionAnswer?>? answerWait;
    private bool rendering, busy, closed, rootMore;
    private int generation;
    internal JObject? Selected { get; private set; }
    internal QuestionAnswer? Answer { get; private set; }
    protected ListBox ListControl => cards;
    protected Button ChooseButton => choose;

    internal PdmBrowserWindow(IMcpClient client, IEnumerable<RootEntry>? roots = null,
        Func<JObject, bool>? isSelectable = null, Func<JObject, CancellationToken, Task<JObject?>>? resolveSelection = null,
        string? chooseKey = null, Func<CancellationToken, Task<RootPage>>? loadMoreRootPage = null, UserQuestion? question = null)
    {
        this.client = client; this.isSelectable = isSelectable; this.resolveSelection = resolveSelection; this.loadMoreRootPage = loadMoreRootPage;
        CamUi.Window(this, "Cam.PdmExplorer", 1100, 760);
        var shell = new DockPanel { Margin = new Thickness(8) };
        var details = new DockPanel(); var toolbar = new DockPanel { Margin = new Thickness(0, 0, 0, 4) };
        back = CamUi.Button("Selection.Back", GoBack);
        back.Content = new Image { Source = TopSolidIcons.Get("navigation-back"), Width = 22, Height = 22 };
        back.ToolTip = StudioStrings.Get("Selection.Back"); AutomationProperties.SetName(back, back.ToolTip.ToString());
        choose = CamUi.Button(chooseKey ?? "Question.Confirm", () => { }); choose.IsDefault = true;
        choose.Content = new Image { Source = TopSolidIcons.Get("approve"), Width = 20, Height = 20 };
        choose.ToolTip = StudioStrings.Get("Question.Confirm"); AutomationProperties.SetName(choose, choose.ToolTip.ToString());
        more = CamUi.Button("Cam.BrowserMore", () => { }); retry = CamUi.Button("Cam.BrowserRefresh", () => { }); retry.Visibility = Visibility.Collapsed;
        foreach (var button in new[] { back, choose, more, retry }) { button.Padding = new Thickness(8, 3, 8, 3); button.Margin = new Thickness(2, 0, 2, 0); }
        DockPanel.SetDock(back, Dock.Left); toolbar.Children.Add(back);
        foreach (var button in new[] { choose, more, retry }) { DockPanel.SetDock(button, Dock.Right); toolbar.Children.Add(button); }
        var searchBox = new Grid(); searchBox.Children.Add(search);
        var hint = new TextBlock { Text = StudioStrings.Get("Question.Search"), Foreground = Brushes.Gray, IsHitTestVisible = false, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 8, 0) };
        searchBox.Children.Add(hint); AutomationProperties.SetName(search, hint.Text); toolbar.Children.Add(searchBox);
        DockPanel.SetDock(toolbar, Dock.Top); details.Children.Add(toolbar);
        DockPanel.SetDock(path, Dock.Top); details.Children.Add(path);
        DockPanel.SetDock(status, Dock.Bottom); details.Children.Add(status);
        AutomationProperties.SetName(cards, StudioStrings.Get("Cam.PdmExplorer"));
        VirtualizingStackPanel.SetIsVirtualizing(cards, true); VirtualizingStackPanel.SetVirtualizationMode(cards, VirtualizationMode.Recycling);
        ScrollViewer.SetHorizontalScrollBarVisibility(cards, ScrollBarVisibility.Disabled); details.Children.Add(cards);
        preview = new GraphicPreviewPane(client as IGraphicPreviewClient, null);
        preview.SetInteractionFooterVisible(false);
        shell.Children.Add(PreviewLayout.Wrap(this, details, preview, narrowTabs: true)); Content = shell;
        search.TextChanged += (_, _) => { hint.Visibility = search.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed; if (!rendering) { scope.Search = search.Text; RenderCards(); UpdateSelection(); } };
        cards.SelectionChanged += async (_, _) =>
        {
            if (rendering || busy) return;
            if (cards.SelectedItem is not ListBoxItem { Tag: Card card }) { UpdateSelection(); return; }
            scope.Selection = card;
            if (card.Kind is "project" or "library" or "folder" or "root")
            {
                if (this.question?.DialogFlowKey == "pdm-browse" && !this.question.Multiple) CompleteQuestion(card);
                else if (this.question == null) await EnterAsync(card);
                else UpdateSelection();
            }
            else UpdateSelection();
            UpdateCardChecks();
        };
        cards.MouseDoubleClick += async (_, _) => { if (!busy && scope.Selection?.Kind == "document") await ChooseAsync(); };
        choose.Click += async (_, _) => await ChooseAsync(); more.Click += async (_, _) => await LoadAsync(); retry.Click += async (_, _) => await LoadAsync();
        PreviewMouseDown += (_, e) =>
        {
            if (e.ChangedButton == MouseButton.XButton1 && !busy)
            {
                GoBack();
                e.Handled = true;
            }
        };
        PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) { Close(); e.Handled = true; } else if (e.Key == Key.Left && Keyboard.Modifiers == ModifierKeys.Alt) { GoBack(); e.Handled = true; } };
        Closed += (_, _) => { closed = true; generation++; lifetime.Cancel(); answerWait?.TrySetResult(null); preview.Dispose(); lifetime.Dispose(); };
        if (question != null) ReplaceFlowQuestion(question);
        else
        {
            var seeded = roots?.ToArray() ?? []; rootMore = loadMoreRootPage != null;
            if (seeded.Length > 0) AddRoots(seeded);
            else foreach (var kind in new[] { "project", "library" })
            {
                var label = StudioStrings.Get(kind == "project" ? "Cam.BrowserProjects" : "Cam.BrowserLibraries");
                scope.Cards.Add(new Card(label, "root", label, kind, new JObject { ["rootKind"] = kind }));
            }
            Render();
        }
    }
    internal static bool IsPdmQuestion(UserQuestion q) => q.Kind == "select" &&
        (q.Choices.Count == 0 ? q.ItemKind is "project" or "library" or "folder" or "document" : q.Choices.All(c => c.Kind is "project" or "library" or "folder" or "document"));
    internal static bool IsProjectList(UserQuestion q) => q.IsBrowse && IsPdmQuestion(q) && q.Choices.All(c => c.Kind is "project" or "library");
    internal static IReadOnlyList<RootEntry> RootsFromQuestion(UserQuestion q) => q.Choices.Where(c => c.Kind is "project" or "library" or "folder" or "document")
        .Select(c => new RootEntry((JObject)q.Answer(selectedKeys: [c.Key]).Data["selected"]![0]!["value"]!.DeepClone(), c.Kind)).ToArray();

    internal void ReplaceFlowQuestion(UserQuestion next)
    {
        generation++; busy = false; question = next; Answer = null; answerWait = new(TaskCreationOptions.RunContinuationsAsynchronously);
        scope = new Scope(null); history.Clear();
        foreach (var choice in next.Choices)
        {
            var row = next.Answer(selectedKeys: [choice.Key]).Data["selected"]?[0]?["value"] as JObject;
            scope.Cards.Add(new Card(choice.Label, choice.Kind, next.Context, choice.IconKey ?? choice.Kind, row, choice.Key));
        }
        cards.SelectionMode = next.Multiple ? SelectionMode.Multiple : SelectionMode.Single; Render();
        if (next.Choices.Count == 0) SetStatus(StudioStrings.Get("CamBrowse.Empty"));
    }
    internal Task<QuestionAnswer?> WaitForFlowAnswerAsync(CancellationToken token) => (answerWait ?? throw new InvalidOperationException("No pending PDM selection.")).Task.WaitAsync(token);
    private void CompleteQuestion(Card? card)
    {
        if (question == null || busy) return;
        var keys = question.Multiple ? cards.SelectedItems.OfType<ListBoxItem>().Select(i => ((Card)i.Tag).ChoiceKey!).ToArray() : card?.ChoiceKey is { } key ? new[] { key } : [];
        if (keys.Length == 0) return;
        Answer = question.Answer(selectedKeys: keys);
        if (question.DialogFlowKey != null) { busy = true; UpdateButtons(); answerWait?.TrySetResult(Answer); }
        else DialogResult = true;
    }
    private void AddRoots(IEnumerable<RootEntry> entries)
    {
        foreach (var entry in entries)
        {
            var row = (JObject)entry.Row.DeepClone(); row["kind"] = entry.Kind;
            if (scope.Cards.Any(c => (string?)c.Row?["pdmObjectId"] == (string?)row["pdmObjectId"])) continue;
            var name = (string?)row["name"] ?? "";
            scope.Cards.Add(new Card(name, entry.Kind, (string?)row["path"] ?? name, entry.Kind == "document" ? TopSolidIcons.DocumentKey(row) ?? "document" : entry.Kind, row));
        }
    }
    private async Task EnterAsync(Card card)
    {
        if (busy || history.Count >= 64) return;
        var id = (string?)card.Row?["pdmObjectId"];
        if (id != null && history.Append(scope).Any(s => (string?)s.Parent?.Row?["pdmObjectId"] == id)) { SetStatus(StudioStrings.Get("List.Incomplete")); return; }
        history.Push(scope);
        var tool = card.Kind == "root" ? (string?)card.Row?["rootKind"] == "library" ? "topsolid_list_libraries" : "topsolid_list_projects" : "topsolid_list_pdm_children";
        scope = new Scope(card, new CamMethodBrowser.Pages(client, tool, id)); generation++; Render(); await LoadAsync();
    }
    private void GoBack()
    {
        if (question?.CanGoBack == true && !busy) { busy = true; UpdateButtons(); answerWait?.TrySetResult(UserQuestion.Back()); return; }
        if (history.Count == 0) return;
        generation++; busy = false; scope = history.Pop(); Render();
    }
    private async Task LoadAsync()
    {
        if (busy || closed) return;
        busy = true; var version = generation; var current = scope; SetStatus(StudioStrings.Get("Cam.BrowserLoading")); UpdateButtons();
        try
        {
            if (question?.LoadMoreAsync is { } load)
            {
                var next = await load(lifetime.Token); if (closed || version != generation) return;
                var waiter = answerWait; next.DialogFlowKey = question.DialogFlowKey; ReplaceFlowQuestion(next); answerWait = waiter;
            }
            else if (current.Pages != null)
            {
                do
                {
                    var offset = current.Pages.Rows.Count; await current.Pages.Fetch(lifetime.Token); if (closed || version != generation) return;
                    foreach (var original in current.Pages.Rows.Skip(offset))
                    {
                        var row = (JObject)original.DeepClone();
                        var kind = current.Parent?.Kind == "root" ? (string?)current.Parent.Row?["rootKind"] ?? "project" : (string?)row["kind"] ?? "document";
                        row["kind"] = kind; if (kind == "document" && isSelectable != null && !isSelectable(row)) continue;
                        var name = (string?)row["name"] ?? ""; var location = current.Parent?.Path + " / " + name; row["path"] = location;
                        current.Cards.Add(new Card(name, kind, location, kind == "document" ? TopSolidIcons.DocumentKey(row) ?? "document" : kind, row));
                    }
                } while (current.Cards.Count == 0 && current.Pages.More);
            }
            else if (loadMoreRootPage != null && rootMore)
            {
                var page = await loadMoreRootPage(lifetime.Token); if (closed || version != generation) return;
                AddRoots(page.Entries); rootMore = page.HasMore;
            }
            SetStatus(""); RenderCards();
        }
        catch (OperationCanceledException) { }
        catch (Exception e) when (e is InvalidOperationException or ArgumentException or System.IO.IOException or Newtonsoft.Json.JsonException)
        { if (!closed && version == generation) { SetStatus(e.Message); retry.Visibility = Visibility.Visible; } }
        finally { if (!closed && version == generation) { busy = false; UpdateButtons(); } }
    }
    private void Render()
    {
        rendering = true; search.Text = scope.Search; rendering = false;
        path.Text = question?.Context ?? scope.Parent?.Path ?? StudioStrings.Get("Cam.PdmExplorer"); path.ToolTip = path.Text;
        SetStatus(""); RenderCards(); UpdateSelection();
    }
    private void RenderCards()
    {
        rendering = true;
        try
        {
            cards.Items.Clear();
            foreach (var card in scope.Cards.Where(c => string.IsNullOrWhiteSpace(search.Text) || (c.Name + " " + c.Path).Contains(search.Text.Trim(), StringComparison.CurrentCultureIgnoreCase)))
            {
                var content = new DockPanel { Margin = new Thickness(4), MinHeight = 30, LastChildFill = false };
                content.Children.Add(new Image { Source = TopSolidIcons.Get(card.Icon), Width = 22, Height = 22, Margin = new Thickness(2, 0, 7, 0), VerticalAlignment = VerticalAlignment.Center });
                var koreanUi = StudioStrings.CurrentLanguage == "ko";
                var label = new TextBlock { Text = card.Name, FontSize = 16,
                    FontWeight = koreanUi ? FontWeights.Medium : FontWeights.SemiBold,
                    FontFamily = new FontFamily(koreanUi ? "Malgun Gothic" : "Gmarket Sans, Noto Sans KR, Segoe UI"),
                    VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
                DockPanel.SetDock(label, Dock.Left); content.Children.Add(label);
                var item = new ListBoxItem { Content = content, Tag = card, Margin = new Thickness(0, 0, 0, 3), Padding = new Thickness(1), BorderThickness = new Thickness(1), HorizontalContentAlignment = HorizontalAlignment.Stretch, ToolTip = card.Path };
                item.SetResourceReference(StyleProperty, "PdmBrowserCard");
                item.SetResourceReference(Control.BorderBrushProperty, "BorderBrush"); AutomationProperties.SetName(item, card.Name);
                var check = new Button { Content = new Image { Source = TopSolidIcons.Get("approve"), Width = 18, Height = 18 },
                    Width = 28, Height = 28, Padding = new Thickness(2), Margin = new Thickness(3, 0, 3, 0),
                    Background = Brushes.Transparent, BorderThickness = new Thickness(0), Visibility = Visibility.Collapsed,
                    ToolTip = StudioStrings.Get("Question.Confirm"), Tag = item };
                AutomationProperties.SetName(check, StudioStrings.Get("Question.Confirm"));
                DockPanel.SetDock(check, Dock.Right); content.Children.Add(check);
                check.Click += async (_, e) =>
                {
                    e.Handled = true;
                    if (!item.IsSelected) { item.IsSelected = true; return; }
                    await ChooseAsync();
                };
                cards.Items.Add(item);
                if (ReferenceEquals(card, scope.Selection)) item.IsSelected = true;
            }
        }
        finally { rendering = false; }
        UpdateCardChecks();
        UpdateButtons();
    }

    private void UpdateCardChecks()
    {
        foreach (var item in cards.Items.OfType<ListBoxItem>())
            if (item.Content is DockPanel panel && panel.Children.OfType<Button>().FirstOrDefault() is { } check)
                check.Visibility = item.IsSelected ? Visibility.Visible : Visibility.Collapsed;
    }
    private Card? SelectedCard => cards.SelectedItem is ListBoxItem { Tag: Card card } ? card : question == null ? scope.Parent : null;
    private void UpdateSelection()
    {
        var card = SelectedCard;
        _ = preview.SetTargetAsync(card?.Kind == "document" && card.Row is { } row ?
            !string.IsNullOrWhiteSpace((string?)row["documentId"]) ? new JObject { ["documentId"] = row["documentId"]!.DeepClone() } :
            !string.IsNullOrWhiteSpace((string?)row["pdmObjectId"]) ? new JObject { ["pdmObjectId"] = row["pdmObjectId"]!.DeepClone() } : null : null);
        UpdateButtons();
    }
    private void UpdateButtons()
    {
        var row = SelectedCard?.Row;
        choose.Visibility = resolveSelection != null || question is { IsBrowse: false } ? Visibility.Visible : Visibility.Collapsed;
        choose.IsEnabled = !busy && row != null && SelectedCard?.Kind != "root" && (isSelectable?.Invoke(row) ?? true);
        back.IsEnabled = question != null ? !busy && question.CanGoBack : history.Count > 0;
        more.Visibility = (question?.HasMore ?? (scope.Pages?.More ?? rootMore)) ? Visibility.Visible : Visibility.Collapsed;
        more.IsEnabled = !busy; retry.IsEnabled = !busy; cards.IsEnabled = !busy;
    }
    private async Task ChooseAsync()
    {
        if (!choose.IsEnabled) return;
        if (question != null) { CompleteQuestion(SelectedCard); return; }
        if (SelectedCard is not { Row: { } row } card || resolveSelection == null) return;
        busy = true; UpdateButtons();
        try
        {
            var selected = (JObject)row.DeepClone(); selected["kind"] = card.Kind; selected["path"] = card.Path;
            var result = await resolveSelection(selected, lifetime.Token); if (!closed && result != null) { Selected = result; DialogResult = true; }
        }
        catch (OperationCanceledException) { }
        catch (Exception e) when (e is InvalidOperationException or ArgumentException or System.IO.IOException or Newtonsoft.Json.JsonException) { if (!closed) SetStatus(e.Message); }
        finally { if (!closed) { busy = false; UpdateButtons(); } }
    }
    private void SetStatus(string text) { status.Text = text; status.Visibility = text.Length == 0 ? Visibility.Collapsed : Visibility.Visible; retry.Visibility = Visibility.Collapsed; }
}
