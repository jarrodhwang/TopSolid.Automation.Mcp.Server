using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Newtonsoft.Json.Linq;
using TopSolid.Automation.AI.Studio.Chat;
using TopSolid.Automation.AI.Studio.Localization;
using TopSolid.Automation.AI.Studio.Mcp;

namespace TopSolid.Automation.AI.Studio;

/// <summary>One typed editor shared by Properties and selected Parameters.</summary>
internal sealed class CamParameterInput : UserControl
{
    private readonly CamParameterDraft draft;
    private readonly TextBox? text;
    private readonly ComboBox? options;
    private JObject? selection;
    internal JObject? SelectedReceipt => selection == null ? null : (JObject)selection.DeepClone();
    private readonly TextBlock feedback = new() { TextWrapping = TextWrapping.Wrap, FontSize = 11 };
    internal bool Picking { get; private set; }
    internal event Action? Changed;
    internal CamParameterInput(CamParameterDraft draft, Func<CamParameterDraft, Task<JObject?>>? pick = null)
    {
        this.draft = draft; var panel = new StackPanel(); Content = panel;
        AutomationProperties.SetName(this, draft.Name);
        if (draft.IsSelection)
        {
            var button = new Button { Content = StudioStrings.Get("Cam.PickNative"), MinHeight = 32, IsEnabled = pick != null };
            AutomationProperties.SetName(button, draft.Name + " · " + StudioStrings.Get("Cam.PickNative"));
            button.Click += async (_, _) => {
                Picking = true; button.IsEnabled = false; feedback.Text = StudioStrings.Get("Cam.PickingNative"); Changed?.Invoke();
                try {
                    var result = await pick!(draft);
                    if (result != null && (string?)result["status"] != "cancelled") { _ = draft.SelectionArguments(result); selection = (JObject)result.DeepClone(); }
                    feedback.Text = selection == null ? "" : StudioStrings.Get("Cam.SelectionCount", StudioStrings.Get("Cam.Selection." + (string?)selection["kind"]), (int?)selection["count"] ?? 0);
                } catch (OperationCanceledException) { feedback.Text = StudioStrings.Get("Cam.Cancelled"); }
                catch (Exception error) when (error is System.IO.IOException or InvalidOperationException or ArgumentException or TimeoutException) { feedback.Text = error.Message; }
                finally { Picking = false; button.IsEnabled = pick != null; Changed?.Invoke(); }
            };
            panel.Children.Add(button); panel.Children.Add(feedback); return;
        }
        if (draft.Options is { Count: > 0 } choices && (!draft.IsComposite || draft.CanMode))
        {
            options = new ComboBox { IsEditable = false, MinHeight = 32, Margin = new Thickness(0, 0, 0, draft.IsComposite && draft.CanValue ? 5 : 0) };
            foreach (var option in choices.OfType<JObject>()) {
                var value = option["value"]!;
                var item = new ComboBoxItem { Tag = value.DeepClone(), Content = value.Type == JTokenType.Boolean ? CamParameterPresentation.Boolean((bool)value) : (string?)option["label"] ?? (string?)option["name"] ?? value.ToString() };
                options.Items.Add(item); if (JToken.DeepEquals(value, draft.IsComposite ? draft.Row["integerValue"] : draft.Initial)) options.SelectedItem = item;
            }
            options.SelectionChanged += (_, _) => Changed?.Invoke(); panel.Children.Add(options);
            AutomationProperties.SetName(options, draft.Name + (draft.IsComposite ? " · " + StudioStrings.Get("Cam.Mode") : ""));
        }
        if (draft.CanValue || !draft.IsComposite && options == null)
        {
            text = new TextBox { Text = draft.InitialText, MinHeight = 32, MaxLength = 4000, VerticalContentAlignment = VerticalAlignment.Center,
                AcceptsReturn = draft.Type == "Text", TextWrapping = TextWrapping.Wrap, MaxHeight = 110, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
            var line = new DockPanel();
            if (draft.Unit.Length > 0) { var unit = new TextBlock { Text = draft.Unit, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 0, 0) }; DockPanel.SetDock(unit, Dock.Right); line.Children.Add(unit); }
            line.Children.Add(text); panel.Children.Add(line); text.TextChanged += (_, _) => Changed?.Invoke();
            AutomationProperties.SetName(text, draft.Name + " " + draft.Unit);
        }
    }
    internal JObject Arguments() => draft.IsSelection ? draft.SelectionArguments(selection) : draft.Arguments(text?.Text ?? "", (options?.SelectedItem as ComboBoxItem)?.Tag as JToken);
    internal void Restore(JObject change, JObject? stagedSelection = null)
    {
        if (draft.IsSelection) {
            if (stagedSelection == null) return;
            var restored = draft.SelectionArguments(stagedSelection);
            if (!JToken.DeepEquals(restored, change)) throw new ArgumentException("The staged selection changed.");
            selection = (JObject)stagedSelection.DeepClone();
            feedback.Text = StudioStrings.Get("Cam.SelectionCount", StudioStrings.Get("Cam.Selection." + (string?)selection["kind"]), (int?)selection["count"] ?? 0);
            Changed?.Invoke(); return;
        }
        draft.ValidateArguments(change);
        if (text != null && change[draft.Field] != null) text.Text = draft.CanValue ? CamParameterPresentation.ToDisplay(draft.Numeric, (double)change[draft.Field]!).ToString("G15", System.Globalization.CultureInfo.CurrentCulture) : change[draft.Field]!.ToString();
        if (options != null) options.SelectedItem = options.Items.OfType<ComboBoxItem>().FirstOrDefault(i => JToken.DeepEquals(i.Tag as JToken, change[draft.IsComposite ? "integerValue" : draft.Field]));
    }
    internal static async Task<JObject?> Pick(Window owner, CamParameterDraft draft, IMcpClient client, CancellationToken token)
    {
        if (!client.Tools.Any(t => t.Name == "topsolid_pick_cam_parameter_value")) throw new InvalidOperationException(StudioStrings.Get("Cam.EditUnavailable"));
        var previousState = owner.WindowState; owner.WindowState = WindowState.Minimized;
        try {
            var result = await client.CallToolAsync("topsolid_pick_cam_parameter_value", new JObject { ["element"] = draft.Receipt["sourceArguments"]!["element"]!.DeepClone(), ["name"] = draft.Row["name"]!.DeepClone() }, token);
            var data = PdmInventory.Data(result);
            if (result.IsError || data == null) throw new InvalidOperationException((string?)data?["message"] ?? (string?)(data?["error"] as JObject)?["message"] ?? StudioStrings.Get("Cam.EditUnavailable"));
            return data;
        } finally { owner.WindowState = previousState; owner.Activate(); }
    }
}
