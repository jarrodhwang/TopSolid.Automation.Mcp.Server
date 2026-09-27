using System.Text.RegularExpressions;
using Newtonsoft.Json.Linq;
using TopSolid.Automation.AI.Studio.AI;
using TopSolid.Automation.AI.Studio.Localization;
using TopSolid.Automation.AI.Studio.Mcp;
using TopSolid.Automation.Mcp.Contracts;

namespace TopSolid.Automation.AI.Studio.Chat;

internal static class CamParameterEditRequest
{
    internal const string ReadTool = "topsolid_get_cam_parameter_value", WriteTool = "topsolid_set_cam_parameter_value";
    internal static bool Matches(string text) => Regex.IsMatch(text, @"선택|\bselected\b", RegexOptions.IgnoreCase) && WantsEdit(text);
    internal static bool WantsEdit(string text) => Regex.IsMatch(text, @"파라미터|매개변수|\bparameters?\b", RegexOptions.IgnoreCase) &&
        Regex.IsMatch(text, @"수정|편집|\b(?:edit|modify|change)\b", RegexOptions.IgnoreCase) &&
        !Regex.IsMatch(text, @"하지\s*마|말고|않|\b(?:don't|do not|without|explain|how)\b", RegexOptions.IgnoreCase);

    internal static async Task<IReadOnlyList<AiMessage>?> Run(string text, IReadOnlyList<AiMessage>? previous, IMcpClient mcp,
        Func<IReadOnlyList<JObject>, CancellationToken, Task<IReadOnlyList<JObject>?>>? edit,
        Func<JObject, CancellationToken, Task<bool>>? confirm, Action<ChatTrace> trace, CancellationToken token)
    {
        if (!Matches(text)) return null;
        var selection = previous?.LastOrDefault(m => m.Role == "tool" && m.ToolName == QuestionSources.ToolName);
        JObject? answer = null;
        try { if (selection != null) answer = JObject.Parse(selection.Content)["structuredContent"] as JObject; } catch (Newtonsoft.Json.JsonException) { }
        var selected = (string?)answer?["status"] == "answered" && answer["selected"] is JArray { Count: > 0 and <= 100 } rows && rows.All(r => r is JObject)
            ? rows.OfType<JObject>().ToArray() : [];
        return await RunSelected(text, selected, mcp, edit, confirm, trace, token);
    }

    // Shared by the chat editor and operation Detail dialog; all edits retain the same
    // receipt validation, prepare/confirm contract, revision handling and audit trail.
    internal static async Task<IReadOnlyList<AiMessage>> RunSelected(string text, IReadOnlyList<JObject> selected, IMcpClient mcp,
        Func<IReadOnlyList<JObject>, CancellationToken, Task<IReadOnlyList<JObject>?>>? edit,
        Func<JObject, CancellationToken, Task<bool>>? confirm, Action<ChatTrace> trace, CancellationToken token,
        Action<string, string>? documentChanged = null, Action<string>? parameterApplied = null)
    {
        var turn = new List<AiMessage> { new() { Role = "user", Content = text } }; var completed = 0;
        IReadOnlyList<AiMessage> Finish(string key, params object[] args) { turn.Add(new AiMessage { Role = "assistant", Content = StudioStrings.Get(key, args) }); return turn; }
        if (edit == null || confirm == null || mcp is not IConfirmableMcpClient client || !mcp.IsConnected ||
            !mcp.Tools.Any(t => t.Name == ReadTool && !t.RequiresConfirmation) || !mcp.Tools.Any(t => t.Name == WriteTool && t.RequiresConfirmation)) return Finish("Cam.EditUnavailable");
        if (selected.Count == 0 || selected.Any(s => (string?)s["sourceTool"] != "topsolid_list_cam_parameters")) return Finish("Cam.EditUnavailable");
        try
        {
            var refreshed = new List<JObject>();
            foreach (var choice in selected.OfType<JObject>())
            {
                token.ThrowIfCancellationRequested();
                var name = (string?)choice["value"]?["name"]; var element = choice["sourceArguments"]?["element"] as JObject;
                if (name == null || element == null) return Finish("Cam.EditUnavailable");
                var args = new JObject { ["element"] = element.DeepClone(), ["name"] = name };
                var result = await Read(args);
                var row = PdmInventory.Data(result);
                if (result.IsError || row == null || (string?)row["name"] != name) return Finish("Cam.EditUnavailable");
                var receipt = (JObject)choice.DeepClone(); receipt["value"] = row.DeepClone();
                try { _ = new CamParameterDraft(receipt); } catch (ArgumentException) { return Finish("Cam.EditUnavailable"); }
                refreshed.Add(receipt);
            }
            var changes = await edit(refreshed.Select(r => (JObject)r.DeepClone()).ToArray(), token);
            if (changes == null) return Finish("Cam.Cancelled");
            // Only exact selected operations/parameters and typed fields may leave this local editor.
            var unique = new HashSet<string>(StringComparer.Ordinal);
            foreach (var change in changes)
            {
                var draft = refreshed.Select(r => new CamParameterDraft(r)).SingleOrDefault(d =>
                    JToken.DeepEquals(d.Receipt["sourceArguments"]!["element"], change["element"]) && JToken.DeepEquals(d.Row["name"], change["name"]));
                if (draft == null ||
                    !unique.Add(change["element"]!.ToString() + change["name"]!.ToString())) throw new ArgumentException("Invalid local CAM edit.");
                draft.ValidateArguments(change);
                if (!mcp.Tools.Any(t => t.Name == draft.WriteTool && t.RequiresConfirmation)) throw new InvalidOperationException("The CAM editor requires an updated server.");
            }
            var revisions = new Dictionary<string,string>(StringComparer.Ordinal);
            foreach (var original in changes)
            {
                token.ThrowIfCancellationRequested(); var args = (JObject)original.DeepClone();
                var document = (string)args["documentId"]!;
                var writeTool = args["selectionId"] != null ? "topsolid_set_cam_parameter_selection" : WriteTool;
                if (revisions.TryGetValue(document, out var current)) { args["documentId"] = current; args["element"]!["documentId"] = current; }
                var proposal = await client.PrepareToolAsync(writeTool, args, token);
                if ((string?)proposal["toolName"] != writeTool || !JToken.DeepEquals(args, proposal["arguments"]) || proposal["target"] is not JObject ||
                    string.IsNullOrWhiteSpace((string?)proposal["confirmationToken"])) throw new InvalidOperationException("Invalid CAM change preview.");
                var visible = (JObject)proposal.DeepClone(); visible.Remove("confirmationToken");
                if (!await confirm(visible, token)) return Finish("Cam.EditStopped", completed);
                token.ThrowIfCancellationRequested();
                var result = await Execute(writeTool,args,() => client.CallConfirmedToolAsync(writeTool,args,(string)proposal["confirmationToken"]!,token));
                if (result.IsError) return Finish("Cam.EditStopped",completed);
                var data = PdmInventory.Data(result);
                if ((bool?)data?["readBackVerified"] != true || (string?)data?["name"] != (string?)args["name"]) return Finish("Cam.EditStopped",completed);
                completed++;
                parameterApplied?.Invoke((string)args["name"]!);
                if (data?["documentId"]?.Type == JTokenType.String && (string?)data["originalDocumentId"] == (string?)args["documentId"])
                {
                    revisions[document] = (string)data["documentId"]!;
                    documentChanged?.Invoke((string)args["documentId"]!, revisions[document]);
                }
                else if (completed < changes.Count) return Finish("Cam.EditStopped",completed);
            }
            return Finish("Cam.EditComplete",completed);
        }
        catch (OperationCanceledException) { return Finish("Cam.EditStopped",completed); }
        catch (Exception error) when (error is ArgumentException or InvalidOperationException or System.IO.IOException or TimeoutException)
        { trace(new ChatTrace("Tool error", error.Message)); return Finish("Cam.EditStopped",completed); }

        string Start(string name,JObject args)
        {
            var id="cam-edit-"+Guid.NewGuid().ToString("N");
            turn.Add(new AiMessage {Role="assistant",ToolCalls=[new AiToolCall {Id=id,Name=name,Arguments=(JObject)args.DeepClone(),ClientInitiated=true}]});
            trace(new ChatTrace("Tool call",name,name,args)); return id;
        }
        void End(string id,string name,JObject args,McpToolResult result)
        {
            var content=ToolResultContext.Serialize(result);
            turn.Add(new AiMessage {Role="tool",ToolCallId=id,ToolName=name,Content=content});
            trace(new ChatTrace(result.IsError?"Tool error":name==WriteTool || name == "topsolid_set_cam_parameter_selection"?"CAD change":"Tool result",content,name,args));
        }
        async Task<McpToolResult> Read(JObject args)
            => await Execute(ReadTool,args,() => client.CallToolAsync(ReadTool,args,token));
        async Task<McpToolResult> Execute(string name,JObject args,Func<Task<McpToolResult>> call)
        {
            var id=Start(name,args);
            try { var result=await call(); End(id,name,args,result); return result; }
            catch (Exception error)
            { End(id,name,args,McpToolResult.Error(error is OperationCanceledException ? "Request cancelled; no automatic retry." : error.Message)); throw; }
        }
    }
}
