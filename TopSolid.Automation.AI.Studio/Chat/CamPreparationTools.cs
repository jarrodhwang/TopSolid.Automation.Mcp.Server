using Newtonsoft.Json.Linq;
using TopSolid.Automation.Mcp.Contracts;

namespace TopSolid.Automation.AI.Studio.Chat;

// The model chooses a reviewed workflow from meaning, not keyword matching.
// Geometry identity, review and confirmation stay in the existing native flow.
internal static class CamPreparationTools
{
    internal const string Colors = "studio_prepare_cam_colors";
    internal const string Plan = "studio_plan_cam_processes";
    internal const string Resume = "studio_resume_cam_processes";
    internal static bool Contains(string name) => name is Colors or Plan or Resume;

    internal static McpToolDefinition Definition(string name) => new()
    {
        Name = name,
        Description = name switch
        {
            Colors => "Open the reviewed CAM face-color preparation workflow for the current user request, using verified geometry and the configured palette. Choose only when the user requests color preparation or a colored-face preview. Ordinary hole/pocket analysis uses topsolid_inspect_cam_color_geometry instead. Coloring requires review and the normal change confirmation; this never executes a method.",
            Plan => "Open the registered CAM method/process planning workflow for the current user request. It reviews verified geometry and methods, prepares colors with confirmation, and asks separately before method execution. Use only for a requested machining process plan/automation, never for analysis-only or display requests.",
            Resume => "Resume the retained reviewed CAM process plan only when the user asks to continue it. Unknown outcomes remain blocked; pending method execution still requires its explicit confirmation.",
            _ => throw new ArgumentOutOfRangeException(nameof(name))
        },
        InputSchema = JObject.Parse("{type:'object',properties:{},additionalProperties:false}"),
        Annotations = new JObject { ["readOnlyHint"] = false }
    };
}
