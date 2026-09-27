using Newtonsoft.Json.Linq;
using TopSolid.Automation.AI.Studio.Mcp;
using TopSolid.Automation.Mcp.Contracts;

namespace TopSolid.Automation.AI.Studio.Chat;

/// <summary>The AI chooses what to display; Studio renders only actual read receipts.</summary>
internal sealed class StudioListTool
{
    internal const string Name = "studio_show_list";
    internal static readonly McpToolDefinition Definition = new()
    {
        Name = Name,
        Description = "Display a native icon list from successful named-object list receipts in this turn. Call after reading the requested objects. Copy each receipt's studioSourceId into toolCallIds, in page order; never use tool names or invented IDs. Preserves CAM operation order and consecutive tool groups. This is read-only; it does not select, open, reorder or execute objects. After displayed=true, finish the response without showing it again.",
        Annotations = new JObject { ["readOnlyHint"] = true },
        InputSchema = JObject.Parse("{type:'object',required:['toolCallIds'],properties:{toolCallIds:{type:'array',minItems:1,maxItems:24,items:{type:'string'}}},additionalProperties:false}")
    };
    private readonly Dictionary<string, (string Name, JObject Arguments, McpToolResult Result)> receipts = new(StringComparer.Ordinal);
    private readonly HashSet<string> displayed = new(StringComparer.Ordinal);
    private readonly HashSet<string> duplicateIds = new(StringComparer.Ordinal);

    internal void Capture(string id, McpToolDefinition? tool, JObject arguments, McpToolResult result)
    {
        if (tool == null || tool.RequiresConfirmation || result.IsError) return;
        if (receipts.Remove(id)) duplicateIds.Add(id);
        if (duplicateIds.Contains(id)) return;
        receipts[id] = (tool.Name, (JObject)arguments.DeepClone(), result);
    }

    internal async Task<McpToolResult> Show(JObject arguments, IMcpClient mcp,
        Func<UserQuestion, CancellationToken, Task> show, Action<ChatTrace> trace, CancellationToken token)
    {
        if (arguments.Count != 1 || arguments["toolCallIds"] is not JArray ids || ids.Count is < 1 or > 24 ||
            ids.Any(id => id.Type != JTokenType.String) || ids.Select(id => (string)id!).Distinct(StringComparer.Ordinal).Count() != ids.Count)
            return McpToolResult.Error("Supply only toolCallIds: distinct successful list tool-call IDs from this turn, in page order.");
        var key = ids.ToString(Newtonsoft.Json.Formatting.None);
        if (displayed.Contains(key)) return new McpToolResult { StructuredContent = new JObject {
            ["displayed"] = true, ["alreadyDisplayed"] = true, ["message"] = "This list was already displayed. Complete the response; do not reopen it." } };
        var presentation = new ListPresentation();
        foreach (var id in ids)
        {
            if (!receipts.TryGetValue((string)id!, out var receipt) || PdmInventory.Data(receipt.Result)?["items"] is not JArray)
                return McpToolResult.Error("Unknown or unsupported list receipt. Copy studioSourceId from a successful named-object list result in this turn; do not use tool names or invent IDs.");
            presentation.Capture(receipt.Name, receipt.Arguments, receipt.Result);
        }
        if (presentation.IsEmpty) return new McpToolResult { StructuredContent = new JObject { ["displayed"] = false, ["empty"] = true } };
        if (!await presentation.ShowAsync(mcp, show, trace, token)) return McpToolResult.Error("No valid named-object rows were available to display.");
        displayed.Add(key);
        return new McpToolResult { StructuredContent = new JObject { ["displayed"] = true, ["readOnly"] = true, ["orderPreserved"] = true } };
    }
}
