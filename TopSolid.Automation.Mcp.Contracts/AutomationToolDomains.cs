using System;

namespace TopSolid.Automation.Mcp.Contracts
{
    /// <summary>Discovery preferences, never an execution or permission boundary.</summary>
    public static class AutomationToolDomains
    {
        public const string Cad = "cad", Cam = "cam", Shared = "shared";

        public static string ForCategory(string? category)
        {
            if (string.Equals(category, "Cam", StringComparison.OrdinalIgnoreCase) ||
                (category?.StartsWith("Cam/", StringComparison.OrdinalIgnoreCase) ?? false) ||
                string.Equals(category, "Tooling", StringComparison.OrdinalIgnoreCase)) return Cam;
            switch (category?.ToLowerInvariant())
            {
                case "assembly": case "cae": case "design2d": case "design3d":
                case "drafting": case "electrode": case "sketch2d": case "sketch3d": return Cad;
                // PDM, documents, entities and parameters can serve either workflow.
                // Unknown/older categories also remain available as shared context.
                default: return Shared;
            }
        }
    }
}
