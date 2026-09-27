using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using Newtonsoft.Json.Linq;
using TopSolid.Automation.AI.Studio;
using TopSolid.Automation.AI.Studio.Appearance;
using TopSolid.Automation.AI.Studio.Mcp;
using TopSolid.Automation.AI.Studio.Localization;
using TopSolid.Automation.AI.Studio.Settings;

namespace TopSolid.Automation.Tests;

internal static partial class UiShellTests
{
    internal static bool CamColorsOnly;
    private static async Task VerifyCamColorsUi(string output)
    {
        var isolated=Path.Combine(Path.GetTempPath(),"Studio-color-ui-"+Guid.NewGuid().ToString("N"));
        var store=new SettingsStore(isolated);
        var window=new MainWindow(false,settingsOverride:store) {Width=1100,Height=780,Left=-20000,Top=-20000,ShowInTaskbar=false,ShowActivated=false};
        try
        {
            window.Show(); (Field(window,"themeFollower") as IDisposable)?.Dispose();
            var add=Control<Button>(window,"AttachButton"); var permission=Control<ComboBox>(window,"PermissionBox");
            Check.Equal(3,add.ContextMenu.Items.Count,"Add menu must contain Files/CAD/CAM only");
            var cad=Control<Button>(window,"CadModeButton"); var cam=Control<Button>(window,"CamModeButton");
            var cadMenu=(MenuItem)add.ContextMenu.Items[1]; var camMenu=(MenuItem)add.ContextMenu.Items[2];
            var message=Control<TextBox>(window,"MessageBox"); var send=Control<Button>(window,"SendButton");
            var setBusy=typeof(MainWindow).GetMethod("SetBusy",BindingFlags.Instance|BindingFlags.NonPublic)!;
            await Layout(window);
            Check.True(Control<TextBlock>(window,"ModelPlaceholder").IsVisible,"Unconfigured model selector has no visible label");
            Check.True(!cad.IsVisible && !cam.IsVisible && !cadMenu.IsChecked && !camMenu.IsChecked,"Disabled context indicators should remain hidden; the Add menu provides access");
            Check.True(!send.IsEnabled,"An empty chat draft enabled Send");
            foreach(var cadEnabled in new[]{false,true})
            foreach(var camEnabled in new[]{false,true})
            {
                if(cadMenu.IsChecked!=cadEnabled) cadMenu.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                if(camMenu.IsChecked!=camEnabled) camMenu.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                var restored=store.Load().ContextOptions;
                Check.True(restored.Cad==cadEnabled && restored.Cam==camEnabled,"Accessible toggle did not persist independent context state");
                Check.Equal(0,permission.SelectedIndex,"Context toggle changed permission mode");
                var suggestion=Control<Button>(window,"ContextSuggestion3");
                var key=camEnabled?"CamOperations":cadEnabled?"ListProjects":"Capabilities";
                Check.Equal(StudioStrings.Get("Chat."+key),suggestion.Content,"Starter prompt did not follow context");
                suggestion.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Check.Equal(StudioStrings.Get("Chat."+key+"Prompt"),message.Text,"Starter prompt did not populate the draft");
                Check.True(send.IsEnabled,"Suggested draft cannot be sent");
                message.Text=" \r\n\t"; Check.True(!send.IsEnabled,"Whitespace draft enabled Send");
            }
            message.Clear();
            var attachmentPath=Path.Combine(isolated,"chat-context.txt");
            File.WriteAllText(attachmentPath,"Context UI attachment fixture.");
            await (Task)typeof(MainWindow).GetMethod("AddAttachmentsAsync",BindingFlags.Instance|BindingFlags.NonPublic)!.Invoke(window,[new[]{attachmentPath}])!;
            Check.True(send.IsEnabled && Control<WrapPanel>(window,"AttachmentsPanel").IsVisible,"Attachment-only draft cannot be sent");
            var chip=(Border)Control<WrapPanel>(window,"AttachmentsPanel").Children[0];
            ((Button)((StackPanel)chip.Child).Children[2]).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check.True(!send.IsEnabled,"Removing the last attachment left Send enabled");
            message.Text="Keep this draft";
            setBusy.Invoke(window,[true]);
            Check.True(!cad.IsEnabled && !cam.IsEnabled && !send.IsEnabled && Control<Button>(window,"CancelButton").IsVisible,"Busy composer state is inconsistent");
            setBusy.Invoke(window,[false]);
            Check.True(send.IsEnabled && message.Text=="Keep this draft","Completing a request lost the next draft");
            typeof(MainWindow).GetField("loadingAttachments",BindingFlags.Instance|BindingFlags.NonPublic)!.SetValue(window,true);
            typeof(MainWindow).GetMethod("UpdateComposerState",BindingFlags.Instance|BindingFlags.NonPublic)!.Invoke(window,null);
            Check.True(!cad.IsEnabled && !cam.IsEnabled && !send.IsEnabled && !add.IsEnabled,"Attachment loading left composer controls active");
            typeof(MainWindow).GetField("loadingAttachments",BindingFlags.Instance|BindingFlags.NonPublic)!.SetValue(window,false);
            typeof(MainWindow).GetMethod("UpdateComposerState",BindingFlags.Instance|BindingFlags.NonPublic)!.Invoke(window,null);
            message.Clear();
            var modelSelector=Control<ComboBox>(window,"ModelBox");
            modelSelector.ItemsSource=TopSolid.Automation.AI.Studio.AI.ModelIconCatalog.CreateOptions(["fixture-long-local-model-name-with-size-quantization-and-company"],"Ollama","");
            modelSelector.SelectedIndex=0; await Layout(window);
            Check.True(!Control<TextBlock>(window,"ModelPlaceholder").IsVisible,"Placeholder covers the selected model");
            foreach(var dark in new[]{false,true})
            {
                TopSolidTheme.Apply(new(dark,dark?"Dark":"Classic","CAM colors UI fixture"));
                foreach(var index in new[]{1,2}) ((MenuItem)add.ContextMenu.Items[index]).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                var options=store.Load().ContextOptions;
                if(!options.Cad) ((MenuItem)add.ContextMenu.Items[1]).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                if(!options.Cam) ((MenuItem)add.ContextMenu.Items[2]).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                await Layout(window);
                Check.True(cad.IsVisible && cam.IsVisible && cadMenu.IsChecked && camMenu.IsChecked,"Active mode indicators missing");
                var before=permission.SelectedIndex;
                Control<Button>(window,"ClearButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Check.Equal(before,permission.SelectedIndex,"Mode changed Access policy");
                Check.True(store.Load().ContextOptions.Cad && store.Load().ContextOptions.Cam,"Chat clear reset modes");
                setBusy.Invoke(window,[true]);Check.True(!cam.IsEnabled&&!add.IsEnabled,"Mode changed during request");setBusy.Invoke(window,[false]);
                window.Width=1100;await Layout(window);Render(window,Path.Combine(output,$"cam-colors-composer-{(dark?"dark":"light")}.png"));
                window.Width=window.MinWidth;await Layout(window);
                var model=Control<ComboBox>(window,"ModelBox");var badge=cam;
                var modelBounds=model.TransformToAncestor(window).TransformBounds(new Rect(model.RenderSize));var badgeBounds=badge.TransformToAncestor(window).TransformBounds(new Rect(badge.RenderSize));
                Check.True(!modelBounds.IntersectsWith(badgeBounds),"Mode overlaps model selector at minimum width");
                Render(window,Path.Combine(output,$"cam-colors-narrow-{(dark?"dark":"light")}.png"));
                using var review=new CamColorReviewWindow(CamColorTests.Fixture(),new ColorPreviewClient()){Owner=window,Left=-20000,Top=-20000,WindowStartupLocation=WindowStartupLocation.Manual};
                review.Show();await Layout(review);Render(review,Path.Combine(output,$"cam-colors-review-{(dark?"dark":"light")}.png"));review.Close();
                var palette=new CamColorPaletteWindow(TopSolid.Automation.Mcp.Contracts.CamColorStandard.Starter()){Owner=window,Left=-20000,Top=-20000,WindowStartupLocation=WindowStartupLocation.Manual};
                palette.Show();await Layout(palette);Render(palette,Path.Combine(output,$"cam-colors-palette-{(dark?"dark":"light")}.png"));palette.Close();
            }
            Check.Equal(0,((StdioMcpClient)Field(window,"mcp")!).Tools.Count,"Toggling modes connected MCP");
            foreach(var language in new[]{"en","ko","fr","ja","zh","de","es","pt"}) {
                StudioStrings.Apply(language);await Layout(window);
                Check.Equal(StudioStrings.Get("Context.Files"),((MenuItem)add.ContextMenu.Items[0]).Header,"Files menu did not follow UI language");
                Check.True(cad.Focusable&&cam.Focusable&&add.Focusable,"Composer controls are not keyboard focusable");
                camMenu.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));await Layout(window);
                Check.True(!cam.IsVisible && !camMenu.IsChecked && cad.IsVisible,"Disabling context did not synchronize Add menu and active indicator");
                camMenu.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));await Layout(window);
                Check.True(cam.IsVisible && camMenu.IsChecked,"Menu did not restore its active indicator");
                var model=Control<ComboBox>(window,"ModelBox");
                Check.True(!cam.TransformToAncestor(window).TransformBounds(new Rect(cam.RenderSize)).IntersectsWith(model.TransformToAncestor(window).TransformBounds(new Rect(model.RenderSize))),"Localized composer overlaps model selector");
                if(language=="ko") Render(window,Path.Combine(output,"chat-context-narrow-korean.png"));
            }
            StudioStrings.Apply("en");
            if(cadMenu.IsChecked) cadMenu.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            if(camMenu.IsChecked) camMenu.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            modelSelector.SelectedIndex=-1; await Layout(window);
            Render(window,Path.Combine(output,"chat-context-off-dark.png"));
        }
        finally {window.Close();if(Directory.Exists(isolated))Directory.Delete(isolated,true);}
        Console.WriteLine("PASS chat/context and CAM color UI: original Add-menu selectors, independent mode combinations, active indicators, draft/attachments, busy state, themes, eight UI languages, minimum width, permission separation and review/editor rendering.");
    }
    private sealed class ColorPreviewClient:IGraphicPreviewClient
    {
        public Task<JObject> GetGraphicPreviewAsync(JObject target,CancellationToken token)=>Task.FromResult(new JObject{["status"]="unavailable"});
    }
}
