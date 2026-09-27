using Newtonsoft.Json.Linq;
using TopSolid.Automation.AI.Studio.Chat;
using TopSolid.Automation.AI.Studio.Mcp;
using TopSolid.Automation.Mcp.Contracts;

namespace TopSolid.Automation.Tests;

internal static class CamOperationActionTests
{
    internal static async Task Run()
    {
        var client = new Client(); var confirmed = false;
        var turn = await CamOperationActionRequest.Run(7, refresh: true, client,
            (_, _) => { confirmed = true; return Task.FromResult(true); }, _ => { }, CancellationToken.None);
        Check.True(turn != null && confirmed, "Numbered refresh did not reach confirmation");
        Check.Equal("topsolid_refresh_cam_operation", client.Writes.Single().Name, "Refresh request selected the wrong native action");
        Check.Equal(1007, (int)client.Writes.Single().Arguments["element"]!["id"]!, "Refresh changed the operation identity");
        Check.Equal("cam-rev", (string)client.Writes.Single().Arguments["documentId"]!, "Refresh lost the current document revision");
        Check.True(turn![^1].Content.Contains("refreshed successfully", StringComparison.Ordinal), "Successful refresh was not reported from the native receipt");

        client = new Client();
        turn = await CamOperationActionRequest.Run(7, refresh: false, client,
            (_, _) => Task.FromResult(true), _ => { }, CancellationToken.None);
        Check.Equal("topsolid_execute_cam_operation", client.Writes.Single().Name, "Execute request selected RefreshOperations");
        Check.True(turn != null && turn[^1].Content.Contains("executed successfully", StringComparison.Ordinal), "Successful execute was not reported from the native receipt");
    }

    private sealed class Client : IConfirmableMcpClient
    {
        public bool IsConnected => true;
        public IReadOnlyList<McpToolDefinition> Tools { get; } =
        [
            new() { Name = "topsolid_list_cam_operation_summaries", Annotations = new JObject { ["readOnlyHint"] = true } },
            new() { Name = "topsolid_refresh_cam_operation", Annotations = new JObject { ["readOnlyHint"] = false } },
            new() { Name = "topsolid_execute_cam_operation", Annotations = new JObject { ["readOnlyHint"] = false } }
        ];
        public List<(string Name, JObject Arguments)> Writes { get; } = [];

        public Task<McpToolResult> CallToolAsync(string name, JObject arguments, CancellationToken cancellationToken)
        {
            Check.Equal("topsolid_list_cam_operation_summaries", name, "Deterministic action queried a non-list tool");
            var items = new JArray(Enumerable.Range(1, 10).Select(i => new JObject
            {
                ["operationName"] = $"[{i}: Operation {i}]",
                ["operation"] = new JObject { ["element"] = new JObject { ["documentId"] = "cam-rev", ["id"] = 1000 + i } }
            }));
            return Task.FromResult(new McpToolResult { StructuredContent = new JObject
            {
                ["items"] = items, ["total"] = 10, ["offset"] = 0, ["hasMore"] = false
            }});
        }

        public Task<JObject> PrepareToolAsync(string name, JObject arguments, CancellationToken cancellationToken) =>
            Task.FromResult(new JObject { ["toolName"] = name, ["arguments"] = arguments.DeepClone(),
                ["target"] = new JObject { ["documentId"] = "cam-rev" }, ["confirmationToken"] = "fixture" });

        public Task<McpToolResult> CallConfirmedToolAsync(string name, JObject arguments, string confirmationToken, CancellationToken cancellationToken)
        {
            Writes.Add((name, (JObject)arguments.DeepClone()));
            return Task.FromResult(new McpToolResult { StructuredContent = new JObject
            {
                ["operation"] = arguments["element"]!.DeepClone(), ["upToDate"] = true, ["saved"] = false
            }});
        }
    }
}
