using Newtonsoft.Json.Linq;
using TopSolid.Automation.Mcp.Contracts;

namespace TopSolid.Automation.AI.Studio.Chat;

internal sealed record PdmBrowseOptions(string View, string DocumentKind, string Source, string Presentation);

internal static class PdmBrowseTool
{
    internal const string Name = "studio_browse_documents";
    internal static readonly McpToolDefinition Definition = new()
    {
        Name = Name,
        Description = "Open Studio's native project/folder/document browser with receipt-backed selection and previews. Choose view=operations to select a CAM document then list its operations. source=selected reuses remembered document/container context; source=projects starts at project roots. presentation=browser shows the integrated PDM browser; presentation=select uses staged selection. No implicit document opening or machining. This workflow finishes the turn. For the active document, tool previews or compound tasks, use direct MCP reads and the dedicated presentation tools instead.",
        Annotations = new JObject { ["readOnlyHint"] = true },
        InputSchema = JObject.Parse("{type:'object',required:['view','documentKind','source','presentation'],properties:{view:{type:'string',enum:['documents','operations']},documentKind:{type:'string',enum:['any','part','cam']},source:{type:'string',enum:['selected','projects']},presentation:{type:'string',enum:['select','browser']}},additionalProperties:false}")
    };
    internal static PdmBrowseOptions Parse(JObject arguments)
    {
        string Read(string key, params string[] allowed) => arguments[key]?.Type == JTokenType.String && allowed.Contains((string)arguments[key]!, StringComparer.Ordinal)
            ? (string)arguments[key]! : throw new ArgumentException("Invalid document browser option: " + key);
        if (arguments.Count != 4) throw new ArgumentException("Supply view, documentKind, source and presentation only.");
        return new(Read("view", "documents", "operations"), Read("documentKind", "any", "part", "cam"),
            Read("source", "selected", "projects"), Read("presentation", "select", "browser"));
    }
}
