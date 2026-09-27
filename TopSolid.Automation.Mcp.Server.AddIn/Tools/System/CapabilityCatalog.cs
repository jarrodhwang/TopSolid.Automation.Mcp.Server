using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using TopSolid.Automation.Mcp.Contracts;
using TopSolid.Automation.Mcp.Server.AddIn.Automation;

namespace TopSolid.Automation.Mcp.Server.AddIn.Tools
{
    internal static class CapabilityCatalog
    {
        public static JObject Parameters() => Schema.Page(new JObject
        {
            ["query"] = Schema.Text("Optional case-insensitive words matched against tool name, description and category; all words must match.", 256),
            ["category"] = Schema.Text("Exact category or parent, for example Cam includes Cam/Operation and Cam/Nc.", 128),
            ["domain"] = Schema.Choice("Preferred workflow domain; metadata does not imply host connection or licensing.", "cad", "cam", "shared"),
            ["includeShared"] = Schema.Boolean("Include common PDM/document/entity/parameter/system tools with a CAD or CAM domain filter; defaults to true."),
            ["readOnly"] = Schema.Boolean("Optional filter: true for inspection/help, false for tools requiring confirmation."),
            ["offline"] = Schema.Boolean("Optional filter: true for tools that work without TopSolid.")
        });

        public static JObject Query(IEnumerable<ToolDefinition> available, JObject arguments)
        {
            var tools = available.ToArray();
            var words = ((string)arguments["query"] ?? "").Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
            var category = ((string)arguments["category"])?.Trim();
            var domain = (string)arguments["domain"];
            var includeShared = (bool?)arguments["includeShared"] ?? true;
            var readOnly = (bool?)arguments["readOnly"]; var offline = (bool?)arguments["offline"];
            var matches = tools.Where(tool =>
            {
                if (readOnly.HasValue && tool.ReadOnly != readOnly.Value || offline.HasValue && tool.Offline != offline.Value) return false;
                if (!string.IsNullOrEmpty(category) && !string.Equals(tool.Category, category, StringComparison.OrdinalIgnoreCase) &&
                    !tool.Category.StartsWith(category + "/", StringComparison.OrdinalIgnoreCase)) return false;
                var toolDomain = AutomationToolDomains.ForCategory(tool.Category);
                if (domain != null && toolDomain != domain && !(includeShared && toolDomain == AutomationToolDomains.Shared)) return false;
                var text = tool.Name + " " + (string)tool.Definition["description"] + " " + tool.Category;
                return words.All(word => text.IndexOf(word, StringComparison.OrdinalIgnoreCase) >= 0);
            }).OrderBy(tool => tool.Name, StringComparer.Ordinal);
            var result = AutomationValues.Page(matches, arguments, tool => new JObject
            {
                ["name"] = tool.Name, ["description"] = tool.Definition["description"].DeepClone(),
                ["category"] = tool.Category, ["domain"] = AutomationToolDomains.ForCategory(tool.Category),
                ["readOnly"] = tool.ReadOnly, ["requiresConfirmation"] = !tool.ReadOnly, ["offline"] = tool.Offline,
                ["minimumVersion"] = tool.Definition["_meta"]["topsolid/minimumVersion"].DeepClone()
            });
            result["toolCount"] = tools.Length;
            result["apiFamily"] = "TopSolid Automation";
            result["discoveryOnly"] = true;
            result["message"] = "Registered capabilities only; no host query or action was executed. Registration does not prove module or license availability. Domain is a discovery preference, not a restriction.";
            return result;
        }
    }
}
