using Newtonsoft.Json.Linq;
using TopSolid.Automation.AI.Studio.AI;
using TopSolid.Automation.AI.Studio.Chat;
using TopSolid.Automation.Mcp.Contracts;

namespace TopSolid.Automation.Tests;

internal static class ToolExposureTests
{
    public static async Task CatalogSelectionAndDispatch()
    {
        foreach (var query in new[] { "In the current opened part create a cylinder", "현재 열린 파트에 원기둥을 만들어줘", "Color the active document" })
            Check.True(ActiveDocumentContext.Requested(query), "Explicit active-document modeling context was missed");
        foreach (var query in new[] { "Create a cylinder in project A", "Create a part named current part", "Hello", "Describe the current document" })
            Check.True(!ActiveDocumentContext.Requested(query), "Unrelated or named-destination request triggered active-document prefetch");
        var activeClient = new FakeMcpClient { Tools = [new McpToolDefinition { Name = ActiveDocumentContext.Tool, Annotations = new JObject { ["readOnlyHint"] = true } }],
            OnCall = _ => Task.FromResult(new McpToolResult { StructuredContent = JObject.Parse("{hasActiveDocument:true,document:{documentId:'prefetched-revision',name:'Part'}}") }) };
        using var activeProvider = new FakeAiProvider { Reply = (_, messages, _) => {
            Check.True(messages.Any(m => m.Role == "tool" && m.Content.Contains("prefetched-revision")), "Actual context did not reach the first model request as tool data");
            Check.True(!messages[0].Content.Contains("prefetched-revision"), "Context data must not enter system instructions");
            return Task.FromResult(new AiReply { Content = "Inputs ready." }); } };
        await new ChatSession(activeProvider, activeClient).SendAsync("In the active part create a cylinder", CancellationToken.None);
        Check.Equal(1, activeClient.Calls.Count, "Context must use exactly one MCP read"); Check.Equal(1, activeProvider.CompletionCount, "Context should not require a model round");
        var catalog = Enumerable.Range(0, 180).Select(i => new McpToolDefinition { Name = "read_" + i,
            Annotations = new JObject { ["readOnlyHint"] = true }, InputSchema = JObject.Parse("{\"type\":\"object\",\"properties\":{},\"additionalProperties\":false}") }).ToArray();
        var referenceNames = new[] { "topsolid_search_api_reference", "topsolid_get_api_reference", "topsolid_get_capabilities", "topsolid_get_object_model" };
        var referenceCatalog = catalog.Concat(referenceNames.Select(name => new McpToolDefinition { Name = name,
            Annotations = new JObject { ["readOnlyHint"] = true }, Metadata = new JObject { ["topsolid/category"] = "System" } })).ToArray();
        foreach (var query in new[] { "Read the Automation API Help", "Read TopSolid Automation Help", "Explain IDocuments.EnsureIsDirty", "Search the API reference for CAM", "Automation API 도움말을 읽어줘", "Compare Automation API and ADS API" })
        foreach (var compact in new[] { false, true }) {
            var referenceExposure = new ToolExposure(referenceCatalog, compact, context: new StudioContextOptions { Cad = true, Cam = true });
            foreach (var name in referenceNames)
                Check.True(referenceExposure.Active.Any(t => t.Name == name), "API question needs an avoidable discovery round: " + query + "/" + name);
            Check.True(referenceExposure.Active.Length <= (compact ? 10 : 24), "Reference lookup exceeded its schema budget");
            var referenceInstructions = ModelInstructions.Build(referenceExposure.Active, "", true);
            Check.True(referenceInstructions.Contains(AutomationWorkflowRules.ApiBoundary) && referenceInstructions.Contains("resultUnit=article"), "Reference context lost its API boundary or article pagination contract");
        }
        var exposure = new ToolExposure(catalog);
        var domainTools = new[] {
            new McpToolDefinition { Name = "read_cad_fixture", Metadata = new JObject { ["topsolid/category"] = "Design3D" }, Annotations = new JObject { ["readOnlyHint"] = true } },
            new McpToolDefinition { Name = "read_cam_fixture", Metadata = new JObject { ["topsolid/category"] = "Cam/Operation", ["topsolid/domain"] = "cam" }, Annotations = new JObject { ["readOnlyHint"] = true } },
            new McpToolDefinition { Name = "write_cam_fixture", Metadata = new JObject { ["topsolid/category"] = "Cam/Operation" }, Annotations = new JObject { ["readOnlyHint"] = false } }
        };
        foreach (var compact in new[] { false, true })
        foreach (var cadMode in new[] { false, true })
        foreach (var camMode in new[] { false, true }) {
            var contextExposure = new ToolExposure(catalog.Concat(domainTools).ToArray(), compact,
                context: new StudioContextOptions { Cad = cadMode, Cam = camMode });
            if (cadMode) Check.True(contextExposure.Active.Any(t => t.Name == "read_cad_fixture"), "Older server category fallback lost CAD context");
            if (camMode) Check.True(contextExposure.Active.Any(t => t.Name == "read_cam_fixture"), "Domain metadata lost CAM context");
            Check.True(contextExposure.Active.Length <= (compact ? 10 : 24), "Context preference exceeded schema budget");
            Check.True(!contextExposure.Select(new JObject { ["names"] = new JArray("read_cad_fixture", "read_cam_fixture", "write_cam_fixture") }).IsError,
                "Context mode must not restrict another domain or its actions");
            Check.True(contextExposure.Active.Single(t => t.Name == "write_cam_fixture").RequiresConfirmation, "Discovery preference removed confirmation");
        }
        Check.Equal(24, exposure.Active.Length, "Initial schema budget must remain small");
        Check.True(!exposure.Active.Any(t => t.Name == "read_179"), "Test needs an initially omitted tool");
        Check.True(exposure.Catalog.Contains("read_179"), "An omitted schema must still be discoverable without a native query");
        var before = exposure.Active.Select(t => t.Name).ToArray();
        Check.True(exposure.Select(JObject.Parse("{\"names\":[\"invented\"]}")).IsError, "Selection accepted an invented tool");
        Check.True(before.SequenceEqual(exposure.Active.Select(t => t.Name)), "Failed selection changed the active set");
        Check.True(exposure.Select(JObject.Parse("{\"names\":[\"read_179\"],\"confirmed\":true}")).IsError, "Selection accepted an approval field");
        Check.True(!exposure.Select(JObject.Parse("{\"names\":[\"read_179\"]}")).IsError && exposure.Active.Any(t => t.Name == "read_179"), "Selection did not expose an existing tool");
        Check.True(exposure.Active.Length <= 96, "Selection exceeded provider schema budget");
        var client = new FakeMcpClient { Tools = catalog };
        using var provider = new FakeAiProvider { Reply = (round, _, _) => Task.FromResult(round switch {
            1 => FakeAiProvider.ToolReply(new AiToolCall { Id = "select", Name = "studio_select_tools", Arguments = JObject.Parse("{\"names\":[\"read_179\"]}") }),
            2 => FakeAiProvider.ToolReply(new AiToolCall { Id = "read", Name = "read_179", Arguments = new JObject() }),
            _ => new AiReply { Content = "Read complete." }
        }) };
        Check.Equal("Read complete.", await new ChatSession(provider, client).SendAsync("Read the last tool.", CancellationToken.None), "Selected tool loop did not finish");
        Check.Equal(1, client.Calls.Count, "Schema selection must never dispatch a native MCP call");
        Check.Equal("read_179", client.Calls[0].Name, "Wrong selected tool executed");
        Check.True(provider.SuppliedTools.All(t => t.Length <= 96), "Chat supplied an unbounded provider payload");
        Check.True(!provider.SuppliedTools[0].Contains("read_179") && provider.SuppliedTools[1].Contains("read_179"), "Selected schema was not supplied on the next request");
        Check.True(provider.Requests[0][0].Content.Contains("read_179"), "Model did not receive the full tool name catalog");

        // A model may name a discovered tool before selecting its schema. Expose
        // the schema, but do not execute its arguments until the next request.
        var unselectedClient = new FakeMcpClient { Tools = catalog };
        using var unselectedProvider = new FakeAiProvider { Reply = (round, _, _) => Task.FromResult(round < 3
            ? FakeAiProvider.ToolReply(new AiToolCall { Id = "read-" + round, Name = "read_179", Arguments = new JObject() })
            : new AiReply { Content = "Read complete." }) };
        await new ChatSession(unselectedProvider, unselectedClient).SendAsync("Read the last tool.", CancellationToken.None);
        Check.Equal(1, unselectedClient.Calls.Count, "Unselected schema call must load, not execute");
        Check.True(unselectedProvider.SuppliedTools[1].Contains("read_179"), "Existing tool access did not recover on next round");

        var neverExecutedClient = new FakeMcpClient { Tools = catalog };
        using var neverExecutedProvider = new FakeAiProvider { Reply = (round, _, _) => Task.FromResult(round == 1
            ? FakeAiProvider.ToolReply(new AiToolCall { Id = "read-once", Name = "read_179", Arguments = new JObject() })
            : new AiReply { Content = "Read complete." }) };
        var neverExecutedAnswer = await new ChatSession(neverExecutedProvider, neverExecutedClient).SendAsync("Read the last tool.", CancellationToken.None);
        Check.Equal(0, neverExecutedClient.Calls.Count, "A schema-selection-only round must never dispatch the native tool");
        Check.True(neverExecutedAnswer.Contains("not executed", StringComparison.OrdinalIgnoreCase), "Schema-only success was falsely reported");

        // Every capability remains discoverable independently of earlier text or language.
        var catalogText = new ToolExposure(referenceCatalog, compact: true).Catalog;
        Check.True(catalogText.Contains("read_179") && catalogText.Contains("topsolid_search_api_reference"), "Compact models lost exact-name discovery");
        Check.True(!catalogText.Contains("This is a CAM execute request"), "Discovery inferred an action");
        var category = exposure.Select(JObject.Parse("{category:'Other'}"));
        Check.Equal(180, ((JArray)category.StructuredContent!["tools"]!).Count, "Category discovery omitted tools");
        Check.Equal(false, (bool)category.StructuredContent!["tools"]![0]!["requiresConfirmation"]!, "Discovery lost read-only metadata");
    }

    internal static void VerifyCreationWorkflow(McpToolDefinition[] catalog) => VerifySelection(catalog,
        ["topsolid_create_document", "topsolid_get_document_creation_context", "topsolid_open_document", "topsolid_save_document",
         "topsolid_create_sketches2d", "topsolid_get_template_projects", "topsolid_save_documents", "topsolid_check_in_pdm_objects"]);

    internal static void VerifyParameterWorkflows(McpToolDefinition[] catalog)
    {
        var instructions = VerifySelection(catalog, ["topsolid_create_parameters", "topsolid_set_parameter_values",
            "topsolid_create_parameter_expressions", "topsolid_set_parameter_expressions", "topsolid_get_parameter_choices",
            "topsolid_create_entity_folders", "topsolid_move_entities", "topsolid_read_element_properties", "topsolid_update_elements", "topsolid_delete_elements"]);
        Check.True(instructions.Contains("child parameter handle") && instructions.Contains("native keys") && instructions.Contains("not every parameter"),
            "Parameter instructions lost native identity/scope concepts");
        Check.True(instructions.Contains("Studio application settings are UI-only"), "Document tools gained settings authority");
    }

    internal static void VerifyCamWorkflows(McpToolDefinition[] catalog)
    {
        var instructions = VerifySelection(catalog, ["topsolid_simulate_cam_operation", "topsolid_verify_cam_operation",
            "topsolid_verify_all_cam_operations", "topsolid_list_cam_operation_summaries", "topsolid_list_cam_parameters",
            "topsolid_get_cam_parameter_value", "topsolid_set_cam_parameter_value", "topsolid_refresh_cam_operation", "topsolid_execute_cam_operation"]);
        Check.True(instructions.Contains("ISimulation.Open") && instructions.Contains("IVerify.OpenAll") && instructions.Contains("collision safety"), "CAM simulation scope lost");
        Check.True(instructions.Contains("INSIDE each machining operation") && instructions.Contains("4/60 m/s") &&
            instructions.Contains("hasMore=false") && instructions.Contains("successful native tool receipt"), "CAM read/write evidence boundaries lost");
        Check.True(instructions.Contains("negation") && instructions.Contains("Preserve the native operation order"), "CAM intent/order guidance missing");
    }

    internal static void VerifyModelingWorkflows(McpToolDefinition[] catalog)
    {
        var instructions = VerifySelection(catalog, ["topsolid_create_cylinder", "topsolid_set_entity_colors", "topsolid_color_shape_faces",
            "topsolid_create_sketch3d_curves", "topsolid_create_sketches2d", "topsolid_get_modeling_guide", "topsolid_extrude_sketch"]);
        Check.True(instructions.Contains("Use absolute-value modeling by default") && instructions.Contains("A Color parameter does not color geometry") &&
            instructions.Contains("NEVER extruded_rectangle"), "Modeling semantics missing");
        Check.True(instructions.Contains("Never ask the user to supply that ID"), "Active-document identity guidance lost");
    }

    private static string VerifySelection(McpToolDefinition[] catalog, string[] names)
    {
        string instructions = "";
        foreach (var compact in new[] { false, true })
        {
            var exposure = new ToolExposure(catalog, compact);
            Check.True(exposure.Active.Length <= (compact ? 10 : 24), "Initial schema budget exceeded");
            var initial = exposure.Active.Select(t => t.Name).ToArray();
            var unavailable = exposure.Select(new JObject { ["names"] = new JArray(names.Append("not_registered")) });
            Check.True(unavailable.IsError && initial.SequenceEqual(exposure.Active.Select(t => t.Name)), "Failed selection changed the catalog");
            Check.True(!exposure.Select(new JObject { ["names"] = new JArray(names) }).IsError, "A registered workflow tool could not be loaded");
            foreach (var name in names)
                Check.True(exposure.Active.Any(t => t.Name == name), "Selected schema missing: " + name);
            Check.True(exposure.Active.Length <= (compact ? 16 : 96), "Selected schema budget exceeded");
            instructions = ModelInstructions.Build(exposure.Active, exposure.Catalog, true);
        }
        return instructions;
    }
}
