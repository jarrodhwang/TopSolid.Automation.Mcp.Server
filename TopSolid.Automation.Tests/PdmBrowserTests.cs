using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Newtonsoft.Json.Linq;
using TopSolid.Automation.AI.Studio;
using TopSolid.Automation.AI.Studio.AI;
using TopSolid.Automation.AI.Studio.Appearance;
using TopSolid.Automation.AI.Studio.Chat;

namespace TopSolid.Automation.Tests;

internal static class PdmBrowserTests
{
    private static T Control<T>(PdmBrowserWindow window, string name) => (T)typeof(PdmBrowserWindow).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(window)!;
    private static async Task Layout(Window window) => await window.Dispatcher.InvokeAsync(window.UpdateLayout, DispatcherPriority.ApplicationIdle);
    internal static async Task Ui(Window owner, Action<Window, string> render)
    {
        using (var stream = typeof(TopSolidIcons).Assembly.GetManifestResourceStream("TopSolid.Automation.AI.Studio.Assets.TopSolid.provenance.json")!)
        using (var reader = new StreamReader(stream))
            foreach (var icon in JArray.Parse(reader.ReadToEnd()).OfType<JObject>().Where(e => e["DocumentExtension"] != null))
                Check.True(TopSolidIcons.Get((string)icon["Key"]!) is BitmapSource, "Packaged document image failed to decode: " + icon["Key"]);
        var client = new CamMethodBrowserTests.Client();
        var browser = new PdmBrowserWindow(client, resolveSelection: (row, _) => Task.FromResult<JObject?>(row))
            { Owner = owner, Left = -20000, Top = -20000, ShowActivated = false, WindowStartupLocation = WindowStartupLocation.Manual };
        try
        {
            browser.Show(); await Layout(browser);
            var cards = Control<ListBox>(browser, "cards"); var choose = Control<Button>(browser, "choose"); var back = Control<Button>(browser, "back");
            cards.SelectedIndex = 0; await Layout(browser);
            render(browser, "pdm-cards-projects.png");
            cards.SelectedIndex = 0; await Layout(browser);
            Check.True(choose.IsEnabled, "The current project must remain confirmable after entering it");
            render(browser, "pdm-cards-folders.png");
            cards.SelectedIndex = 0; await Layout(browser);
            cards.SelectedIndex = 0; await Layout(browser);
            Check.True(choose.IsEnabled, "Document selection must be confirmable");
            render(browser, "pdm-cards-documents.png");
            var search = Control<TextBox>(browser, "search"); search.Text = "no match"; await Layout(browser);
            Check.Equal(0, cards.Items.Count, "Search must filter visible cards");
            back.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); await Layout(browser);
            Check.Equal("", search.Text, "Back must restore the parent search");
            browser.Width = browser.MinWidth; await Layout(browser); render(browser, "pdm-cards-narrow.png");
            Check.Equal(0, client.Writes, "Browse/navigation must never open or modify native documents");
        }
        finally { browser.Close(); }
        var methods = new CamMethodBrowserWindow(client) { Owner = owner, Left = -20000, Top = -20000, ShowActivated = false, WindowStartupLocation = WindowStartupLocation.Manual };
        try { methods.Show(); await Layout(methods); await NavigateMethodCards(methods); }
        finally { methods.Close(); }
    }
    internal static async Task NavigateMethodCards(PdmBrowserWindow window)
    {
        var cards = Control<ListBox>(window, "cards"); var choose = Control<Button>(window, "choose");
        var back = Control<Button>(window, "back"); var more = Control<Button>(window, "more");
        Check.Equal(2, cards.Items.Count, "PDM roots must include projects and libraries");
        for (var root = 0; root < 2; root++)
        {
            cards.SelectedIndex = root; await Layout(window);
            Check.Equal(1, cards.Items.Count, "Selecting a root must replace the list");
            cards.SelectedIndex = 0; await Layout(window);
            Check.True(!choose.IsEnabled, "A project cannot be registered as a CAM method");
            more.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); await Layout(window);
            Check.Equal(2, cards.Items.Count, "Load more must retain the first page");
            cards.SelectedIndex = 0; await Layout(window);
            Check.Equal(1, cards.Items.Count, "Folder contents must replace project contents");
            cards.SelectedIndex = 0; await Layout(window);
            Check.True(choose.IsEnabled, "Method card must be selectable");
            var content = (DockPanel)((ListBoxItem)cards.Items[0]).Content;
            Check.True(content.Children[0] is Image { Source: not null, Width: 22 }, "Native card icon missing");
            Check.Equal(16d, ((TextBlock)content.Children[1]).FontSize, "Card font must be 12 points");
            Check.Equal(FontWeights.SemiBold, ((TextBlock)content.Children[1]).FontWeight, "Card font must be semi-bold");
            Check.True(content.Children[2] is Button { Visibility: Visibility.Visible }, "Selected card check button is not visible");
            Check.Equal(Dock.Right, DockPanel.GetDock((Button)content.Children[2]), "Card check button is not at the right edge");
            back.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); await Layout(window);
            Check.Equal(2, cards.Items.Count, "Back must restore loaded pages");
            back.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); await Layout(window);
            back.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); await Layout(window);
            Check.Equal(2, cards.Items.Count, "Back must restore roots");
        }
        Check.True(!back.IsEnabled, "Back must be disabled at roots");
    }

    internal static async Task Run()
    {
        foreach (var kind in new[] { "project", "library" })
        {
            var sources = new QuestionSources();
            sources.Capture("roots", kind == "project" ? "topsolid_list_projects" : "topsolid_list_libraries", new JObject(),
                new TopSolid.Automation.Mcp.Contracts.McpToolResult { StructuredContent = new JObject { ["items"] = new JArray(new JObject { ["name"] = "Native root", ["pdmObjectId"] = "root-id" }) } });
            var question = sources.Create(new JObject { ["question"] = "Select", ["kind"] = "select", ["itemKind"] = kind,
                ["sources"] = new JArray(new JObject { ["toolCallId"] = "roots", ["path"] = "/items" }) });
            var result = new TopSolid.Automation.Mcp.Contracts.McpToolResult { StructuredContent = question.Answer(selectedKeys: [question.Choices[0].Key]).Data };
            var remembered = SelectedPdmDocument.FromTurn([new AiMessage { Role = "tool", ToolName = QuestionSources.ToolName, Content = ToolResultContext.Serialize(result) }]);
            Check.Equal(kind, remembered?.Kind, "Root receipt without a kind field lost its native source type");
        }
        var extensions = ".Top3D;.TopRpd;.Top3DFct;.TopWireTec;.TopPipRls;.TopPrj;.TopMacComp;.TopFamDrv;.TopNCOpConfig;.TopPrtPcs;.TopPla;.TopCadmouldRes;.TopStd;.TopPreset;.TopClh;.TopFeatToolNb;.TopCylRls;.TopUserParams;.TopDic;.TopMac;.TopNest;.TopWizRls;.TopMulMat;.TopWkSBkg;.Top2D;.TopDftBdl;.TopCadmouldDat;.TopBom;.TopCTopo;.TopPrtFct;.TopWMWork;.TopNCDummy;.TopAsmFct;.TopMAssoc;.TopDrw;.TopDft3D;.TopStrip;.TopMillTurnMethod;.TopFam;.TopMachLink;.TopMet;.TopWork;.TopMillTurn;.TopProgress;.TopEnu;.TopSplit;.TopNcf;.TopPrtSet;.TopPrt;.TopFct;.TopMatEqu;.TopTex;.TopWkSMan;.TopPeck;.TopUbdPars;.TopExpld;.TopWireMethod;.TopWMTask;.TopBoxRls;.TopSet;.TopCla;.TopCustomLead;.TopWPP;.TopNewPrtSet;.TopMold;.TopUnfld;.TopEld;.TopDft;.TopCamConfig;.TopPdf;.TopCoa;.TopPcsRls;.TopStcCstRls;.TopMat;.TopWMConfig;.TopPrd;.TopThr;.Top3DWiz;.TopTol;.TopFdCfg;.TopEnv;.TopToolCat;.TopFlt;.TopMacProcess;.TopWMSupport;.TopFeatPostPro;.TopWire;.TopCAERes;.TopPartPositRules;.TopFin;.TopLnk;.TopCAEDat;.TopNcLog;.TopSpf;.TopCut;.Top2DFct;.TopAsm;.TopCCool;.bin;.igs;.pdf;.png;.stp;.topfud;.txt;.xml".Split(';');
        foreach (var extension in extensions)
        {
            var key = TopSolidIcons.DocumentKey(new JObject { ["extension"] = extension.ToUpperInvariant() });
            Check.True(key != null && key != "document", "Missing extension mapping: " + extension);
            using var resourceStream = typeof(TopSolidIcons).Assembly.GetManifestResourceStream("TopSolid.Automation.AI.Studio.g.resources")!;
            using var resources = new System.Resources.ResourceReader(resourceStream);
            Check.True(resources.Cast<System.Collections.DictionaryEntry>().Any(e => (string)e.Key == "assets/topsolid/" + key + ".png"), "Missing packaged native icon: " + extension);
        }
        foreach (var kind in new[] { "document", "project", "library", "folder" })
        {
            using var provider = new FakeAiProvider(); var client = new FakeMcpClient();
            var session = new ChatSession(provider, client);
            var row = new JObject { ["kind"] = kind, ["name"] = "선택한 대상", ["pdmObjectId"] = "pdm-" + kind, ["path"] = "라이브러리 / 선택한 대상" };
            if (kind == "document") row["documentId"] = "exact-revision";
            session.AcceptPdmSelection(row); row["name"] = "tampered after confirmation";
            await session.SendAsync("Explain the selected item's context", CancellationToken.None);
            Check.True(provider.Requests.Last()[0].Content.Contains("pdm-" + kind), "Selection missing from model context: " + kind);
            var snapshot = session.GetConversationSnapshot();
            var selected = SelectedPdmDocument.FromTurn(snapshot.Last());
            Check.Equal(kind, selected?.Kind, "Selection was not retained in saved receipts");
            Check.Equal("선택한 대상", selected?.Name, "Selection must own an immutable copy");
            using var restoredProvider = new FakeAiProvider(); var restored = new ChatSession(restoredProvider, client);
            restored.RestoreConversation(snapshot);
            await restored.SendAsync("Explain the selected item's context", CancellationToken.None);
            Check.True(restoredProvider.Requests.Last()[0].Content.Contains("pdm-" + kind), "Restored session lost the selected scope");
            restored.Clear();
            await restored.SendAsync("Explain the context", CancellationToken.None);
            Check.True(!restoredProvider.Requests.Last()[0].Content.Contains("Remembered PDM selection"), "New conversation leaked the old selection");
        }
    }
}
