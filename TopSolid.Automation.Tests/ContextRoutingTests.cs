using System.Net;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using TopSolid.Automation.AI.Studio.AI;
using TopSolid.Automation.AI.Studio.Chat;
using TopSolid.Automation.AI.Studio.Mcp;
using TopSolid.Automation.AI.Studio.Settings;
using TopSolid.Automation.Mcp.Contracts;

namespace TopSolid.Automation.Tests;

internal static class ContextRoutingTests
{
    private const string Gemini = "https://generativelanguage.googleapis.com/v1beta/openai";
    private const string Analysis = "“현재 열린 CAM 문서에서 홀과 포켓 후보를 분석해줘. 메서드나 오퍼레이션은 실행하지 말고, 근거가 불확실한 면은 따로 표시해줘.”";
    private const string Display = "“CAM 오퍼레이션을 현재 순서대로 보여줘. 같은 공구끼리 묶어 보더라도 원래 가공 순서는 유지해줘.”";
    private const string Operations = "topsolid_list_cam_operation_summaries";

    internal static async Task Run()
    {
        await LoggedRequestsStayReadOnly();
        await FeedbackKeepsAValidConversation();
        await EmptyRecoveryDoesNotRepeatAChange();
        await InterruptedReadsAndProviderSwitch();
        await ListReceiptsAreValidated();
    }

    internal static async Task Live()
    {
        var store = new SettingsStore(); var before = File.ReadAllBytes(store.FilePath);
        var settings = store.Load();
        using var provider = ProviderFactory.Create(settings);
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(3));
        var client = new Client(); var shown = 0;
        var session = new ChatSession(provider, client) {
            ContextOptions = new() { Cam = true },
            ConfirmChangeAsync = (_, _) => throw new InvalidOperationException("Read-only fixture received a change proposal."),
            ReviewCamColorsAsync = (_, _) => throw new InvalidOperationException("Read-only fixture entered color review."),
            ReviewCamAutomationAsync = (_, _) => throw new InvalidOperationException("Read-only fixture entered process review."),
            ConfirmCamMethodsAsync = (_, _) => throw new InvalidOperationException("Read-only fixture entered method confirmation."),
            ShowListAsync = (question, _) => {
                Check.True(question.Choices.Select(c => c.Label).SequenceEqual(new[] { "Operation 7", "Operation 2", "Operation 9" }), "Live model reordered the native list");
                shown++; return Task.CompletedTask;
            }
        };
        session.Trace += trace => { if (trace.Kind is "Model" or "Timing" or "Model recovery" or "Tool call" or "Tool error") Console.WriteLine(trace.Text); };
        var analysis = await session.SendAsync(Analysis, timeout.Token);
        Check.True(client.Reads.Contains(CamColorPreparation.Inspect), "Live model did not inspect candidate geometry");
        var display = await session.SendAsync(Display, timeout.Token);
        Check.True(client.Reads.Contains(Operations) && shown == 1, $"Live model did not display the receipt-backed operation list: shown={shown}, answer={display}");
        Check.True(client.Prepares == 0 && client.Writes == 0, "Live read-only request proposed a change");
        var feedbackReply = await provider.CompleteAsync([
            new() { Role = "system", Content = "Reply exactly OK when asked to finish." },
            new() { Role = "user", Content = "Wait for validation." },
            new() { Role = "assistant", Content = "Waiting." },
            new() { Role = "system", Content = "Validation completed; finish with OK." }
        ], [], timeout.Token);
        Check.True(feedbackReply.Content.Contains("OK"), "Live endpoint did not complete the repaired conversation");
        Check.True(before.SequenceEqual(File.ReadAllBytes(store.FilePath)), "Live test changed settings");
        var evidence = new JObject { ["provider"] = settings.Provider, ["model"] = settings.Provider == AppSettings.OllamaProvider ? settings.OllamaModel : settings.CloudModel,
            ["syntheticDataOnly"] = true, ["nativeTopSolidConnected"] = false, ["reads"] = new JArray(client.Reads),
            ["prepares"] = client.Prepares, ["writes"] = client.Writes, ["listsShown"] = shown, ["analysis"] = analysis, ["display"] = display,
            ["feedbackReply"] = feedbackReply.Content };
        Directory.CreateDirectory("artifacts/context-routing-fix");
        File.WriteAllText("artifacts/context-routing-fix/live-provider.json", evidence.ToString());
        Console.WriteLine("PASS saved AI endpoint with synthetic CAM evidence, original log requests and feedback continuation; no live TopSolid calls.");
    }

    private static string Reply(string content = "", string? tool = null, string id = "call", JObject? arguments = null)
    {
        var message = new JObject { ["role"] = "assistant", ["content"] = content };
        if (tool != null) message["tool_calls"] = new JArray(new JObject {
            ["id"] = id, ["type"] = "function", ["extra_content"] = JObject.Parse("{google:{thought_signature:'opaque-fixture-signature'}}"),
            ["function"] = new JObject { ["name"] = tool, ["arguments"] = (arguments ?? new JObject()).ToString(Formatting.None) } });
        return new JObject { ["choices"] = new JArray(new JObject { ["finish_reason"] = "stop", ["message"] = message }) }.ToString(Formatting.None);
    }

    private static async Task LoggedRequestsStayReadOnly()
    {
        var handler = new ScriptedHandler()
            .Json(Reply(tool: ActiveDocumentContext.Tool, id: "active"))
            .Json(Reply(tool: CamColorPreparation.Inspect, id: "geometry", arguments: JObject.Parse("{documentId:'cam-rev'}")))
            .Json(Reply("One possible hole; the pocket evidence is uncertain. No changes."))
            .Json(Reply(tool: Operations, id: "operations", arguments: JObject.Parse("{documentId:'cam-rev',offset:0,limit:100}")))
            .Json(Reply(tool: StudioListTool.Name, id: "display", arguments: JObject.Parse("{toolCallIds:['operations']}")))
            .Json(Reply("The operation list is displayed in its original order."));
        using var provider = new OpenAiCompatibleProvider(Gemini, "fixture-key", "fixture-model", handler);
        var client = new Client(); var shown = 0;
        var session = new ChatSession(provider, client) {
            ContextOptions = new() { Cam = true },
            ConfirmChangeAsync = (_, _) => throw new Exception("Read-only request reached confirmation"),
            ReviewCamColorsAsync = (_, _) => throw new Exception("Analysis was routed to color preparation"),
            ReviewCamAutomationAsync = (_, _) => throw new Exception("Analysis was routed to method planning"),
            ConfirmCamMethodsAsync = (_, _) => throw new Exception("Analysis was routed to method execution"),
            ShowListAsync = (question, _) => {
                shown++;
                Check.True(question.Choices.Select(c => c.Label).SequenceEqual(new[] { "Operation 7", "Operation 2", "Operation 9" }),
                    "Native list reordered operations by number/tool");
                return Task.CompletedTask;
            }
        };
        var analysis = await session.SendAsync(Analysis, default);
        Check.True(analysis.Contains("uncertain"), "Analysis did not reach its final answer");
        var display = await session.SendAsync(Display, default);
        Check.True(display.Contains("original order"), "Display request acquired an execution-failure answer");
        Check.Equal(1, shown, "Model-selected list was omitted or displayed twice");
        Check.Equal(6, handler.Requests.Count, "Read-only requests acquired forced execution retries");
        Check.Equal(0, client.Prepares, "Read-only requests prepared a mutation");
        foreach (var request in handler.Requests)
        {
            var messages = (JArray)request.Body!["messages"]!;
            Check.True((string?)messages.Last!["role"] is "user" or "tool", "Gemini request ended in an assistant/system turn");
            Check.True(!messages.ToString().Contains("This is a CAM execute request"), "Stale/negated intent forced execution");
        }
        Check.Equal("operations", (string?)JObject.Parse((string)handler.Requests[4].Body!["messages"]!.Last!["content"]!)["studioSourceId"], "Display-only callbacks did not expose receipt identity to the model");
        // A numbered prohibition must also reach the model rather than the old action shortcut.
        using var negativeModel = new FakeAiProvider();
        await new ChatSession(negativeModel, client).SendAsync("Do not execute CAM operation 7; only explain its state.", default);
        Check.Equal(1, negativeModel.CompletionCount, "Numbered negation bypassed AI intent interpretation");
        Check.Equal(0, client.Prepares, "Numbered negation became a native action");
    }

    private static async Task FeedbackKeepsAValidConversation()
    {
        var signature = JObject.Parse("{google:{thought_signature:'preserve-me'}}");
        var call = new AiToolCall { Id = "read", Name = Operations, ExtraContent = signature };
        AiMessage[] history = [new() { Role = "system", Content = "System policy" }, new() { Role = "user", Content = Display },
            new() { Role = "assistant", ToolCalls = [call], ExtraContent = signature },
            new() { Role = "tool", ToolCallId = "read", Content = "verified receipt" },
            new() { Role = "assistant", Content = "An incomplete answer" }, new() { Role = "system", Content = "Repair the failed dialog." }];
        foreach (var endpoint in new[] { Gemini, "https://example.test/v1" })
        {
            var handler = new ScriptedHandler().Json(Reply("Finished"));
            using var provider = new OpenAiCompatibleProvider(endpoint, "fixture", "fixture", handler);
            await provider.CompleteAsync(history, [], default);
            var messages = (JArray)handler.Requests.Single().Body!["messages"]!;
            Check.Equal(endpoint == Gemini ? "user" : "system", (string?)messages.Last!["role"], "Feedback compatibility changed the wrong provider");
            Check.True(JToken.DeepEquals(signature, messages[2]["tool_calls"]![0]!["extra_content"]), "Compatibility repair lost thought signature");
            Check.Equal("read", (string?)messages[3]["tool_call_id"], "Compatibility repair lost tool correlation");
            Check.Equal("system", history[^1].Role, "Wire conversion mutated persisted history");
        }
        var feedback = ModelFeedback.Create("Correct arguments.");
        Check.True(feedback.IsApplicationFeedback && feedback.UserIntent == "" && feedback.Role == "user", "Feedback became user authority");
        Check.Equal(1, ModelHistory.Portable([history[1], feedback, history[^1]]).Count, "Portable history replayed attempt-specific instructions");
    }

    private static async Task EmptyRecoveryDoesNotRepeatAChange()
    {
        var client = new Client();
        var handler = new ScriptedHandler()
            .Json(Reply(tool: "topsolid_refresh_cam_operation", arguments: JObject.Parse("{documentId:'cam-rev',element:{documentId:'cam-rev',id:7}}")))
            .Json(Reply())
            .Json(Reply("Refreshed with a native receipt."));
        using var provider = new OpenAiCompatibleProvider(Gemini, "fixture", "fixture", handler);
        var session = new ChatSession(provider, client) { ConfirmChangeAsync = (_, _) => Task.FromResult(true) };
        await session.SendAsync("Recalculate CAM operation 7.", default);
        Check.Equal(1, client.Writes, "Empty reply recovery repeated a native change");
        Check.Equal(1, client.Prepares, "Empty reply recovery repeated confirmation");
        var messages = (JArray)handler.Requests[^1].Body!["messages"]!;
        Check.Equal("user", (string?)messages.Last!["role"], "Empty recovery lacked a valid continuation");
        Check.True(messages.Any(m => (string?)m["role"] == "tool" && m["content"]!.ToString().Contains("upToDate")), "Recovery lost the completed receipt");
        var feedback = session.GetConversationSnapshot().Single().Single(m => m.IsApplicationFeedback);
        Check.True(!ModelHistory.ForTurn(session.GetConversationSnapshot().Single()).Contains(feedback), "Feedback carried into later turns");

        var empty = new ScriptedHandler().Json(Reply()).Json(Reply());
        using var failing = new OpenAiCompatibleProvider(Gemini, "fixture", "fixture", empty);
        await Check.ThrowsAsync<AiProviderException>(() => new ChatSession(failing, new FakeMcpClient()).SendAsync("Hello", default));
        Check.Equal(2, empty.Requests.Count, "Empty replies were retried without a bound");
        var unavailable = new ScriptedHandler().Json("{error:{message:'Model unavailable'}}", HttpStatusCode.NotFound);
        using var missing = new OpenAiCompatibleProvider(Gemini, "fixture", "unavailable", unavailable);
        await Check.ThrowsAsync<AiProviderException>(() => new ChatSession(missing, new FakeMcpClient()).SendAsync("Hello", default));
        Check.Equal(1, unavailable.Requests.Count, "Unavailable model was silently retried/replaced");
    }

    private static async Task InterruptedReadsAndProviderSwitch()
    {
        using var model = new FakeAiProvider { Reply = (round, _, _) => round == 1
            ? Task.FromResult(FakeAiProvider.ToolReply(FakeAiProvider.StatusCall()))
            : Task.FromException<AiReply>(new AiProviderException("Endpoint failed")) };
        var session = new ChatSession(model, new FakeMcpClient());
        await Check.ThrowsAsync<AiProviderException>(() => session.SendAsync(Analysis, default));
        Check.True(session.GetConversationSnapshot().Single().Any(m => m.Role == "tool" && m.ToolName == FakeMcpClient.StatusName), "Provider error discarded read receipts");
        using var replacement = new FakeAiProvider();
        var restored = new ChatSession(replacement, new FakeMcpClient());
        restored.RestoreConversation(session.GetConversationSnapshot());
        await restored.SendAsync(Display, default);
        Check.True(replacement.Requests.Single().Any(m => m.Content.Contains("Historical tool receipt")), "Provider switch lost known evidence");
        Check.Equal(1, replacement.CompletionCount, "Prior prohibition forced an execution retry after provider switch");
    }

    private static async Task ListReceiptsAreValidated()
    {
        var client = new Client(); var list = new StudioListTool(); var shown = 0;
        Task Show(UserQuestion _, CancellationToken __) { shown++; return Task.CompletedTask; }
        var missing = await list.Show(JObject.Parse("{toolCallIds:['invented']}"), client, Show, _ => { }, default);
        Check.True(missing.IsError && shown == 0, "Invented list source opened a dialog");
        list.Capture("empty", client.Tools.Single(t => t.Name == Operations), new JObject(),
            new McpToolResult { StructuredContent = JObject.Parse("{items:[],total:0,offset:0,hasMore:false}") });
        var empty = await list.Show(JObject.Parse("{toolCallIds:['empty']}"), client, Show, _ => { }, default);
        Check.True(!empty.IsError && (bool?)empty.StructuredContent?["empty"] == true && shown == 0, "Empty list opened a blank dialog");
        list.Capture("rows", client.Tools.Single(t => t.Name == Operations), new JObject(), await client.CallToolAsync(Operations, new JObject(), default));
        var arguments = JObject.Parse("{toolCallIds:['rows']}");
        await list.Show(arguments, client, Show, _ => { }, default);
        var repeated = await list.Show(arguments, client, Show, _ => { }, default);
        Check.True(shown == 1 && (bool?)repeated.StructuredContent?["alreadyDisplayed"] == true, "Repeated AI presentation reopened the same list");
    }

    private sealed class Client : IConfirmableMcpClient
    {
        public bool IsConnected => true;
        public int Prepares, Writes;
        public List<string> Reads { get; } = [];
        public IReadOnlyList<McpToolDefinition> Tools { get; } = new[] {
            ActiveDocumentContext.Tool, CamColorPreparation.Inspect, Operations, "topsolid_execute_cam_operation", "topsolid_refresh_cam_operation"
        }.Select(name => new McpToolDefinition { Name = name, Description = name switch {
                ActiveDocumentContext.Tool => "Read the currently active TopSolid document identity.",
                CamColorPreparation.Inspect => "Read candidate workpiece faces and geometric evidence for hole/pocket analysis. Read-only; uncertain geometry must remain unassigned.",
                Operations => "List named CAM operations and their tools in the original native machining sequence. Read-only; preserve returned order.",
                _ => "Modify the exact existing CAM operation after confirmation; not for analysis or display."
            },
            InputSchema = JObject.Parse(name == ActiveDocumentContext.Tool ? "{type:'object',properties:{},additionalProperties:false}" :
                "{type:'object',required:['documentId'],properties:{documentId:{type:'string'},offset:{type:'integer',minimum:0},limit:{type:'integer',minimum:1,maximum:100},element:{type:'object',properties:{documentId:{type:'string'},id:{type:'integer'}}}},additionalProperties:false}"),
            Annotations = new JObject { ["readOnlyHint"] = name is ActiveDocumentContext.Tool or CamColorPreparation.Inspect or Operations },
            Metadata = new JObject { ["topsolid/category"] = "Cam/Operation" } }).ToArray();
        public Task<McpToolResult> CallToolAsync(string name, JObject arguments, CancellationToken token)
        {
            Check.True(Tools.Single(t => t.Name == name).RequiresConfirmation == false, "Mutation bypassed confirmation");
            Reads.Add(name);
            var data = name switch {
                ActiveDocumentContext.Tool => JObject.Parse("{hasActiveDocument:true,document:{documentId:'cam-rev',name:'CAM fixture'}}"),
                CamColorPreparation.Inspect => JObject.Parse("{documentId:'cam-rev',items:[{key:'face-1',geometry:{surface:'cylinder'},confidence:'candidate',missingEvidence:['orientation','adjacency','boundary']}],total:1,offset:0,hasMore:false,classificationComplete:false}"),
                _ => new JObject { ["items"] = new JArray(new[] { 7, 2, 9 }.Select(id => new JObject {
                    ["operationName"] = "Operation " + id, ["operation"] = new JObject { ["element"] = new JObject { ["documentId"] = "cam-rev", ["id"] = id } },
                    ["tool"] = new JObject { ["documentId"] = "cam-rev", ["id"] = id == 2 ? 102 : 101 }, ["toolName"] = id == 2 ? "Tool B" : "Tool A" })),
                    ["total"] = 3, ["offset"] = 0, ["hasMore"] = false }
            };
            return Task.FromResult(new McpToolResult { StructuredContent = data });
        }
        public Task<JObject> PrepareToolAsync(string name, JObject arguments, CancellationToken token)
        {
            Prepares++;
            return Task.FromResult(new JObject { ["toolName"] = name, ["arguments"] = arguments.DeepClone(),
                ["target"] = new JObject { ["documentId"] = "cam-rev" }, ["confirmationToken"] = "fixture" });
        }
        public Task<McpToolResult> CallConfirmedToolAsync(string name, JObject arguments, string confirmationToken, CancellationToken token)
        {
            Writes++;
            return Task.FromResult(new McpToolResult { StructuredContent = JObject.Parse("{upToDate:true,saved:false,documentId:'cam-rev'}") });
        }
    }
}
