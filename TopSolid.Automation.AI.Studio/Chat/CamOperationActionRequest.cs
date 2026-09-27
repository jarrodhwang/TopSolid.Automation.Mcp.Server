using System.Text.RegularExpressions;
using System.IO;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using TopSolid.Automation.AI.Studio.AI;
using TopSolid.Automation.AI.Studio.Mcp;
using TopSolid.Automation.Mcp.Contracts;

namespace TopSolid.Automation.AI.Studio.Chat;

// Execution helper for an explicitly selected action/number. Natural-language
// chat chooses the native MCP action in the model loop, never by regex here.
internal static class CamOperationActionRequest
{
    private const string OperationList = "topsolid_list_cam_operation_summaries";
    internal static async Task<IReadOnlyList<AiMessage>> Run(int requestedNumber, bool refresh, IMcpClient mcp,
        Func<JObject, CancellationToken, Task<bool>>? confirm, Action<ChatTrace> trace, CancellationToken token)
    {
        if (requestedNumber < 1) throw new ArgumentOutOfRangeException(nameof(requestedNumber));
        var text = $"{(refresh ? "Refresh" : "Execute")} CAM operation {requestedNumber}";
        var turn = new List<AiMessage> { new() { Role = "user", Content = text } };
        if (!mcp.IsConnected || !HasTool(OperationList, false)) return [.. turn, new AiMessage { Role = "assistant", Content = "The CAM operation list is unavailable. No operation was changed." }];
        if (mcp is not IConfirmableMcpClient confirmable || confirm == null ||
            !HasTool("topsolid_refresh_cam_operation", true) && !HasTool("topsolid_execute_cam_operation", true))
            return [.. turn, new AiMessage { Role = "assistant", Content = "CAM operation confirmation is unavailable. No operation was changed." }];

        var rows = new List<JObject>();
        string? document = null;
        int offset = 0;
        int? total = null;
        try
        {
            for (var page = 0; page < 24; page++)
            {
                token.ThrowIfCancellationRequested();
                var args = new JObject { ["offset"] = offset, ["limit"] = 100 };
                var callId = "cam-action-list-" + Guid.NewGuid().ToString("N");
                var listResult = await Read(mcp, OperationList, args, callId, turn, trace, token);
                var data = PdmInventory.Data(listResult);
                if (listResult.IsError || data?["items"] is not JArray items || data["total"]?.Type != JTokenType.Integer ||
                    data["offset"]?.Type != JTokenType.Integer || (int?)data["offset"] != offset || data["hasMore"]?.Type != JTokenType.Boolean)
                    return [.. turn, new AiMessage { Role = "assistant", Content = "The current CAM operation list could not be read. No operation was changed." }];
                var pageTotal = (int)data["total"]!;
                var next = offset + items.Count;
                var more = (bool)data["hasMore"]!;
                if (total.HasValue && total != pageTotal || next > pageTotal || more != (next < pageTotal))
                    return [.. turn, new AiMessage { Role = "assistant", Content = "The CAM operation list was incomplete. No operation was changed." }];
                total = pageTotal;
                foreach (var row in items.OfType<JObject>())
                {
                    if (row["operation"] is not JObject operation || operation["element"] is not JObject rowElement ||
                        string.IsNullOrWhiteSpace((string?)rowElement["documentId"]) || rowElement["id"] == null)
                        return [.. turn, new AiMessage { Role = "assistant", Content = "The CAM operation list returned an invalid operation identity. No operation was changed." }];
                    document ??= (string)rowElement["documentId"]!;
                    if (!string.Equals(document, (string?)rowElement["documentId"], StringComparison.Ordinal))
                        return [.. turn, new AiMessage { Role = "assistant", Content = "The CAM operation list changed document scope. No operation was changed." }];
                    rows.Add((JObject)row.DeepClone());
                }
                if (!more) break;
                if (items.Count == 0 || page == 23) return [.. turn, new AiMessage { Role = "assistant", Content = "The CAM operation list was incomplete. No operation was changed." }];
                offset = next;
                if (rows.Select((row, index) => (row, index)).Any(x => NativeNumber(x.row, x.index) == requestedNumber)) break;
            }
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception error) when (error is InvalidOperationException or ArgumentException or JsonException or IOException)
        {
            trace(new ChatTrace("Tool error", error.Message));
            return [.. turn, new AiMessage { Role = "assistant", Content = "The CAM operation could not be resolved. No operation was changed." }];
        }

        var match = rows.Select((row, index) => (row, index)).FirstOrDefault(x => NativeNumber(x.row, x.index) == requestedNumber);
        if (match.row == null || match.row["operation"]?["element"] is not JObject selectedElement || document == null)
            return [.. turn, new AiMessage { Role = "assistant", Content = $"CAM operation {requestedNumber} was not found. No operation was changed." }];

        var tool = refresh ? "topsolid_refresh_cam_operation" : "topsolid_execute_cam_operation";
        if (!HasTool(tool, true))
            return [.. turn, new AiMessage { Role = "assistant", Content = $"The {tool} action is unavailable. No operation was changed." }];
        var arguments = new JObject { ["documentId"] = document, ["element"] = selectedElement.DeepClone() };
        var actionId = "cam-action-" + Guid.NewGuid().ToString("N");
        turn.Add(new AiMessage { Role = "assistant", ToolCalls = [new AiToolCall { Id = actionId, Name = tool, Arguments = (JObject)arguments.DeepClone(), ClientInitiated = true }] });
        trace(new ChatTrace("Tool call", tool + " " + arguments.ToString(Formatting.None), tool, arguments));
        JObject proposal;
        try { proposal = await confirmable.PrepareToolAsync(tool, arguments, token); }
        catch (Exception error)
        {
            var failed = McpToolResult.Error("The CAM operation was not prepared: " + error.Message);
            turn.Add(new AiMessage { Role = "tool", ToolCallId = actionId, ToolName = tool, Content = ToolResultContext.Serialize(failed) });
            trace(new ChatTrace("Tool error", error.Message, tool, arguments));
            return [.. turn, new AiMessage { Role = "assistant", Content = $"CAM operation {requestedNumber} was not prepared. No operation was changed." }];
        }
        if ((string?)proposal["toolName"] != tool || !JToken.DeepEquals(proposal["arguments"], arguments) || proposal["target"] is not JObject ||
            string.IsNullOrWhiteSpace((string?)proposal["confirmationToken"]))
            throw new InvalidOperationException("TopSolid returned an invalid CAM operation confirmation proposal.");
        var visible = (JObject)proposal.DeepClone(); visible.Remove("confirmationToken");
        if (!await confirm(visible, token))
        {
            var declined = McpToolResult.Error("The user declined this CAM operation. No change was made.");
            turn.Add(new AiMessage { Role = "tool", ToolCallId = actionId, ToolName = tool, Content = ToolResultContext.Serialize(declined) });
            trace(new ChatTrace("Tool error", "User declined CAM operation", tool, arguments));
            return [.. turn, new AiMessage { Role = "assistant", Content = $"CAM operation {requestedNumber} was not changed." }];
        }
        var actionResult = await confirmable.CallConfirmedToolAsync(tool, arguments, (string)proposal["confirmationToken"]!, token);
        var content = ToolResultContext.Serialize(actionResult);
        turn.Add(new AiMessage { Role = "tool", ToolCallId = actionId, ToolName = tool, Content = content });
        trace(new ChatTrace(actionResult.IsError ? "Tool error" : "CAD change", content, tool, arguments));
        var dataResult = PdmInventory.Data(actionResult);
        var name = (string?)match.row["operationName"] ?? $"operation {requestedNumber}";
        var success = !actionResult.IsError && (bool?)dataResult?["upToDate"] == true;
        var action = refresh ? "refreshed" : "executed";
        var failure = actionResult.IsError ? "TopSolid returned an error." : "TopSolid did not confirm that the operation became up to date.";
        return [.. turn, new AiMessage { Role = "assistant", Content = success ? $"{name} was {action} successfully." : $"{name} was not {action}. {failure}" }];

        bool HasTool(string name, bool requiresConfirmation) => mcp.Tools.Any(t => t.Name == name && t.RequiresConfirmation == requiresConfirmation);
    }

    private static int? NativeNumber(JObject row, int index)
    {
        var match = Regex.Match((string?)row["operationName"] ?? "", @"^\s*\[?(\d+)\s*:", RegexOptions.CultureInvariant);
        return match.Success && int.TryParse(match.Groups[1].Value, out var value) ? value : index + 1;
    }

    private static async Task<McpToolResult> Read(IMcpClient client, string tool, JObject args, string id, List<AiMessage> turn, Action<ChatTrace> trace, CancellationToken token)
    {
        trace(new ChatTrace("Tool call", tool + " " + args.ToString(Formatting.None), tool, args));
        var result = await client.CallToolAsync(tool, args, token);
        var content = ToolResultContext.Serialize(result);
        turn.Add(new AiMessage { Role = "assistant", ToolCalls = [new AiToolCall { Id = id, Name = tool, Arguments = (JObject)args.DeepClone(), ClientInitiated = true }] });
        turn.Add(new AiMessage { Role = "tool", ToolCallId = id, ToolName = tool, Content = content });
        trace(new ChatTrace(result.IsError ? "Tool error" : "Tool result", content, tool, args));
        return result;
    }

}
