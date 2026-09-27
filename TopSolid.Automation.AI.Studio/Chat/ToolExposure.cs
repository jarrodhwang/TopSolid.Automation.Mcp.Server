using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using TopSolid.Automation.Mcp.Contracts;

namespace TopSolid.Automation.AI.Studio.Chat;

// Schema budgets are mechanical. The model interprets the request and chooses
// tools from the discovered catalog; request/history text never grants actions.
internal sealed class ToolExposure
{
    internal const string SelectorName = "studio_select_tools";
    internal const int MaximumTools = 96;
    internal const int InitialTools = 24;
    private readonly McpToolDefinition[] discovered;
    private readonly bool compact;
    private readonly McpToolDefinition selector;
    private McpToolDefinition[] active;
    private static readonly string[] Core = [
        "topsolid_get_active_document", "topsolid_get_capabilities", "topsolid_search_api_reference",
        "topsolid_get_api_reference", "topsolid_get_object_model", "topsolid_get_document_info",
        "topsolid_get_user_selection", "topsolid_get_status", "topsolid_get_current_project"
    ];

    public ToolExposure(McpToolDefinition[] discovered, bool compact = false, StudioContextOptions? context = null)
    {
        // These mutations require the dedicated reviewed Studio workflows.
        // The obsolete part-only alias is replaced by create_document.
        this.discovered = discovered = discovered.Where(t => t.Name is not
            (CamColorPreparation.Apply or CamAutomationPreparation.ExecuteMethod or "topsolid_create_part_document" or "topsolid_pick_cam_parameter_value" or "topsolid_set_cam_parameter_selection")).ToArray();
        this.compact = compact;
        if (discovered.Any(t => t.Name == SelectorName)) throw new InvalidOperationException("MCP tool name conflicts with Studio's schema selector.");
        selector = new McpToolDefinition
        {
            Name = SelectorName,
            Description = "Discover tools by category, or load schemas by exact names from the catalog. Choose tools by their described purpose and the current user request. Discovery does not execute or approve an action. After loading, call the selected tools with their schema arguments.",
            InputSchema = JObject.Parse("{type:'object',properties:{category:{type:'string',description:'Category from the system catalog; lists names, descriptions and confirmation requirements.'},names:{type:'array',minItems:1,maxItems:32,items:{type:'string'}}},additionalProperties:false}"),
            Annotations = new JObject { ["readOnlyHint"] = true }
        };
        int Rank(McpToolDefinition tool)
        {
            var core = Array.IndexOf(Core, tool.Name);
            if (core >= 0) return 1000 - core;
            if (tool.RequiresConfirmation || (bool?)tool.Annotations["readOnlyHint"] != true) return 0;
            var domain = (string?)tool.Metadata["topsolid/domain"] ?? AutomationToolDomains.ForCategory((string?)tool.Metadata["topsolid/category"]);
            if (domain == AutomationToolDomains.Cad && context?.Cad == true || domain == AutomationToolDomains.Cam && context?.Cam == true) return 500;
            return 1;
        }
        active = discovered.OrderByDescending(Rank).ToArray();
        if (IsLimited)
        {
            var chars = 0;
            active = active.Where(t =>
            {
                var size = t.InputSchema.ToString(Formatting.None).Length + t.Description.Length;
                if (compact && chars + size > 16000) return false;
                chars += size;
                return true;
            }).Take(compact ? 9 : InitialTools - 1).ToArray();
        }
    }

    private bool IsLimited => discovered.Length > (compact ? 10 : InitialTools);
    public McpToolDefinition[] Active => IsLimited ? active.Append(selector).ToArray() : active;
    public bool IsSelector(string name) => IsLimited && name == SelectorName;
    public string Catalog => !IsLimited ? "" :
        "Registered MCP catalog (schemas are loaded on demand). Interpret the current request, including negation and analysis-only limits. " +
        "Use studio_select_tools(category) for descriptions or studio_select_tools(names) for exact schemas. " +
        "Tools outside the initial subset remain available. Loading a schema is not an action receipt or authorization. " +
        "Registration does not prove module connection or licensing.\n" +
        string.Join("\n", discovered.GroupBy(t => (string?)t.Metadata["topsolid/category"] ?? "Other")
            .OrderBy(g => g.Key, StringComparer.Ordinal).Select(g => g.Key + ": " + string.Join(", ", g.Select(t => t.Name))));

    public McpToolResult Select(JObject arguments)
    {
        if (arguments.Count == 1 && arguments["category"]?.Type == JTokenType.String)
        {
            var entries = discovered.Where(t => string.Equals((string?)t.Metadata["topsolid/category"] ?? "Other", (string?)arguments["category"], StringComparison.OrdinalIgnoreCase)).ToArray();
            if (entries.Length == 0) return McpToolResult.Error("Unknown category. Use a category from the system catalog.");
            return new McpToolResult { StructuredContent = new JObject {
                ["tools"] = new JArray(entries.Select(t => new JObject {
                    ["name"] = t.Name, ["description"] = t.Description.Length > 400 ? t.Description[..400] : t.Description,
                    ["requiresConfirmation"] = t.RequiresConfirmation })),
                ["message"] = "Select exact names to load schemas; no TopSolid call was executed." } };
        }
        if (arguments.Count != 1 || arguments["names"] is not JArray names || names.Count is < 1 or > 32 || names.Any(v => v.Type != JTokenType.String))
            return McpToolResult.Error("Provide only category, or only names: an array of exact discovered tool names.");
        var requested = names.Select(v => (string)v!).Distinct(StringComparer.Ordinal).ToArray();
        if (compact && requested.Length > 15) return McpToolResult.Error("Load at most 15 tool schemas at a time for local models.");
        if (requested.Any(name => !discovered.Any(t => t.Name == name))) return McpToolResult.Error("Unknown tool name. Use exact names from the catalog; no tools were selected.");
        active = requested.Select(name => discovered.Single(t => t.Name == name)).Concat(compact ? [] : discovered.Where(t => Core.Contains(t.Name)))
            .Concat(active).DistinctBy(t => t.Name).Take(compact ? 15 : MaximumTools - 1).ToArray();
        return new McpToolResult { StructuredContent = new JObject {
            ["availableNextRequest"] = new JArray(requested), ["message"] = "Schemas are available on the next model request. No TopSolid operation was executed." } };
    }
}
