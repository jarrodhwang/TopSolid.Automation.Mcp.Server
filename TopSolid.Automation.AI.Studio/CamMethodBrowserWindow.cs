using System.Windows.Controls;
using Newtonsoft.Json.Linq;
using TopSolid.Automation.AI.Studio.Chat;
using TopSolid.Automation.AI.Studio.Mcp;

namespace TopSolid.Automation.AI.Studio;

/// <summary>
/// CAM method registration keeps its public window type, while using the same
/// project/folder/document tree and right-side preview as every other PDM browse.
/// </summary>
internal sealed class CamMethodBrowserWindow : PdmBrowserWindow
{
    // Kept as fields for the existing UI fixture's accessibility probe.
    private readonly ListBox cards;
    private readonly Button choose;

    internal CamMethodBrowserWindow(IMcpClient client, Func<JObject, CancellationToken, Task<bool>>? confirm = null)
        : base(client,
            isSelectable: CamMethodBrowser.IsMethod,
            resolveSelection: async (row, token) => await CamMethodBrowser.Select(client, row, confirm, token),
            chooseKey: "Cam.SelectMethod")
    {
        cards = ListControl;
        choose = ChooseButton;
    }
}
