using Newtonsoft.Json.Linq;
using TopSolid.Automation.Mcp.Contracts;

namespace TopSolid.Automation.AI.Studio.Chat;

internal static class PreviewWorkflowTools
{
    internal const string Document = "studio_preview_active_document", Tool = "studio_preview_cam_tool", Toolpath = "studio_preview_cam_toolpath";
    internal static bool Contains(string name) => name is Document or Tool or Toolpath;
    internal static McpToolDefinition Definition(string name) => new()
    {
        Name = name,
        Description = name switch
        {
            Document => "Open the native 3D preview of the current active TopSolid document after reading its exact identity. Read-only. Use for an ordinary current-document preview, not a request to classify/color individual faces.",
            Tool => "Read CAM tools, let the user select a verified tool in the native picker, and open its tool definition preview. Read-only.",
            Toolpath => "Resolve the CAM operation requested in the current user message from live operation rows (or let the user pick it) and open the native toolpath preview. Read-only; does not calculate or execute the operation.",
            _ => throw new ArgumentOutOfRangeException(nameof(name))
        },
        InputSchema = JObject.Parse("{type:'object',properties:{},additionalProperties:false}"),
        Annotations = new JObject { ["readOnlyHint"] = true }
    };
}
