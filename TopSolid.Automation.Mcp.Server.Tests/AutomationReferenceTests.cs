using System;
using System.Linq;
using Newtonsoft.Json.Linq;
using TopSolid.Automation.Mcp.Contracts;
using TopSolid.Automation.Mcp.Server.AddIn.Automation;
using TopSolid.Automation.Mcp.Server.AddIn.Tools;

namespace TopSolid.Automation.Mcp.Server.Tests
{
    internal static partial class Program
    {
        private static void AutomationReferenceWorkflow()
        {
            JObject Entry(string symbol, string module, string page) => new JObject {
                ["uid"] = "TopSolid." + module + ".Automating." + symbol, ["href"] = "api/" + module + "/" + page + ".html" };
            var index = new ApiReferenceSearch(new[] {
                Entry("IDocuments.EnsureIsDirty*", "kernel", "EnsureIsDirty"),
                Entry("IDocuments.IsDirty(DocumentId)", "kernel", "IsDirty"),
                Entry("IDocuments.IsDirty*", "kernel", "IsDirty"),
                Entry("IOperations.Execute(ElementId)", "cam", "Execute") });
            var results = index.Find("IsDirty", null).ToArray();
            Check(results.Length == 2 && ((string)results[0].Entry["href"]).EndsWith("/IsDirty.html"), "Exact member must outrank a substring and overload aliases must share one result");
            Check(results[0].MatchingSymbols == 2, "Grouped result lost overload match count");
            var exact = "TopSolid.kernel.Automating.IDocuments.IsDirty(DocumentId)";
            Check((string)index.Find(exact, null).Single().Entry["uid"] == exact, "Exact overload lookup did not preserve its symbol");
            Check(index.Find(" \tIDocuments\nIsDirty ", "kernel").Count() == 2, "Whitespace-separated words must compose an AND query");
            Check(!index.Find("Execute", "kernel").Any() && index.Find("execute", "cam").Count() == 1, "Module filtering or case-insensitive lookup failed");
            Check(!index.Find("unknown", null).Any(), "Unknown symbols must return an empty result");
            Throws<ArgumentException>(() => index.Find(" \t\n", null).ToArray());
            Check(index.Find("IsDirty", null).Select(m => (string)m.Entry["uid"]).SequenceEqual(results.Select(m => (string)m.Entry["uid"])), "Search order must be deterministic for paging");
            Throws<ArgumentException>(() => new ToolDefinition("unsafe", "", new JObject(), _ => new JObject(), readOnly: false, offline: true));

            using (var gateway = new AutomationGateway())
            {
                var registry = new ToolRegistry(gateway, () => throw new Exception("Offline help attempted a host connection."));
                JObject Read(string name, JObject args)
                {
                    var response = registry.Call(name, args);
                    Check(!(bool)response["isError"], "Offline help failed: " + name);
                    return JObject.Parse((string)response["content"][0]["text"]);
                }
                foreach (var name in new[] { "topsolid_get_capabilities", "topsolid_get_object_model", "topsolid_get_modeling_guide", "topsolid_search_api_reference", "topsolid_get_api_reference" })
                {
                    var tool = registry.List().Single(t => (string)t["name"] == name);
                    Check((bool)tool["_meta"]["topsolid/offline"] && (bool)tool["annotations"]["readOnlyHint"], "Offline metadata missing: " + name);
                }
                Read("topsolid_get_modeling_guide", new JObject { ["topic"] = "features" });
                var identity = Read("topsolid_get_object_model", new JObject());
                Check((string)identity["apiFamily"] == "TopSolid Automation", "Object context lost its Automation API boundary");
                var capabilities = Read("topsolid_get_capabilities", new JObject());
                Check((int)capabilities["toolCount"] == registry.List().Count, "Capabilities diverged from discovery");
                var allTools = registry.List().Cast<JObject>().ToArray();
                foreach (var tool in allTools)
                    Check((string)tool["_meta"]["topsolid/domain"] == AutomationToolDomains.ForCategory((string)tool["_meta"]["topsolid/category"]), "Discovery and context domain diverged");
                Check(AutomationToolDomains.ForCategory("Entities") == "shared" && AutomationToolDomains.ForCategory("Parameters") == "shared" &&
                    AutomationToolDomains.ForCategory("unknown") == "shared" && AutomationToolDomains.ForCategory("Tooling") == "cam", "Shared identities or CAM tooling classified incorrectly");
                var offline = Read("topsolid_get_capabilities", new JObject { ["offline"] = true });
                Check((int)offline["total"] == 5 && offline["items"].All(t => (bool)t["readOnly"] && !(bool)t["requiresConfirmation"]), "Offline capability filter lost its read-only contract");
                Check(offline["categories"] == null && (bool)offline["discoveryOnly"] && (string)offline["apiFamily"] == "TopSolid Automation", "Filtered discovery should be a bounded page");
                var camOnly = Read("topsolid_get_capabilities", new JObject { ["domain"] = "cam", ["includeShared"] = false, ["limit"] = 100 });
                Check((int)camOnly["total"] > 0 && camOnly["items"].All(t => (string)t["domain"] == "cam"), "CAM-only filtering leaked a different domain");
                var cad = Read("topsolid_get_capabilities", new JObject { ["domain"] = "cad", ["readOnly"] = true, ["limit"] = 100 });
                Check(cad["items"].Any(t => (string)t["category"] == "Pdm") && cad["items"].Any(t => (string)t["domain"] == "cad") &&
                    cad["items"].All(t => (string)t["domain"] != "cam" && (bool)t["readOnly"]), "CAD query must include shared reads by default");
                var camParent = Read("topsolid_get_capabilities", new JObject { ["category"] = "cAm", ["readOnly"] = false, ["limit"] = 100 });
                Check((int)camParent["total"] > 0 && camParent["items"].All(t => ((string)t["category"]).StartsWith("Cam/") && (bool)t["requiresConfirmation"]), "Parent/category/confirmation filters did not compose");
                var exactName = Read("topsolid_get_capabilities", new JObject { ["query"] = "\tTOPSOLID_REFRESH_CAM_OPERATION\n", ["category"] = "Cam/Operation" });
                Check((int)exactName["total"] == 1 && (string)exactName["items"][0]["name"] == "topsolid_refresh_cam_operation", "Case/whitespace capability query failed");
                var noMatches = Read("topsolid_get_capabilities", new JObject { ["offline"] = true, ["readOnly"] = false });
                Check((int)noMatches["total"] == 0 && noMatches["nextOffset"].Type == JTokenType.Null, "Empty discovery must terminate pagination");
                var seen = new System.Collections.Generic.List<string>();
                var offset = 0;
                do
                {
                    var page = Read("topsolid_get_capabilities", new JObject { ["offset"] = offset, ["limit"] = 7 });
                    Check(((JArray)page["items"]).Count <= 7 && (int)page["total"] == allTools.Length, "Capability page exceeded its budget or lost total");
                    seen.AddRange(page["items"].Select(t => (string)t["name"]));
                    if (!(bool)page["hasMore"]) break;
                    offset = (int)page["nextOffset"];
                } while (offset <= allTools.Length);
                Check(seen.Count == allTools.Length && seen.Distinct().Count() == seen.Count && seen.SequenceEqual(seen.OrderBy(n => n, StringComparer.Ordinal)), "Capability pages repeated, omitted or reordered tools");
                Throws<TopSolid.Automation.Mcp.Server.AddIn.Protocol.RpcException>(() => registry.Call("topsolid_get_capabilities", new JObject { ["limit"] = 101 }));
                Throws<TopSolid.Automation.Mcp.Server.AddIn.Protocol.RpcException>(() => registry.Call("topsolid_get_capabilities", new JObject { ["domain"] = "ads" }));
                var nc = registry.List().Single(t => (string)t["name"] == "topsolid_generate_nc_for_selection");
                Check((int)nc["_meta"]["topsolid/minimumVersionValue"] == 718400240 && (string)nc["_meta"]["topsolid/minimumVersion"] == "7.18.400.240", "NC generation must declare the method's documented patch floor");
                var workflows = capabilities["workflows"].ToString();
                Check(workflows.Contains(AutomationWorkflowRules.SketchToSolid) && workflows.Contains("generate_nc_for_selection"), "Sketch/NC workflow guidance regressed");
                Check(!capabilities.ToString().Contains("postprocessing remain unexposed") && !workflows.Contains("returned section"), "Capabilities contain obsolete workflow restrictions");
                var first = Read("topsolid_search_api_reference", new JObject { ["query"] = "IOperations", ["module"] = "cam", ["limit"] = 2 });
                var next = Read("topsolid_search_api_reference", new JObject { ["query"] = "IOperations", ["module"] = "cam", ["offset"] = first["nextOffset"].DeepClone(), ["limit"] = 2 });
                Check((string)first["resultUnit"] == "article" && (bool)first["hasMore"], "Reference paging must count articles");
                Check(!first["items"].Select(i => (string)i["localFile"]).Intersect(next["items"].Select(i => (string)i["localFile"])).Any(), "Reference pages repeated across pagination");
                var refresh = Read("topsolid_search_api_reference", new JObject { ["query"] = "IOperations.RefreshOperations", ["module"] = "cam" });
                Check(((JArray)refresh["items"]).Count == 1 && refresh["items"][0]["implementedTools"].Values<string>().Contains("topsolid_refresh_cam_operation"), "Reverse binding lookup lost the executable refresh tool");
                var symbol = (string)refresh["items"][0]["symbol"];
                var article = Read("topsolid_get_api_reference", new JObject { ["symbol"] = symbol, ["length"] = 100 });
                var continuation = Read("topsolid_get_api_reference", new JObject { ["symbol"] = symbol, ["offset"] = article["nextOffset"].DeepClone(), ["length"] = 100 });
                Check((int)continuation["offset"] == 100 && (string)article["sourceSha256"] == (string)continuation["sourceSha256"], "Article continuation lost its offset/provenance");
            }
        }
    }
}
