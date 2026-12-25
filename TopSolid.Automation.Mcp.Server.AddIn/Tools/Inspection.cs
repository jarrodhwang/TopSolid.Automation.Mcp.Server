using System;
using System.Linq;
using TopSolid.Kernel.Automating;
using Newtonsoft.Json.Linq;
using TopSolid.Automation.Mcp.Server.AddIn.Automation;

namespace TopSolid.Automation.Mcp.Server.AddIn.Tools
{
    internal enum Input { None, Document, Element, Pdm }

    // Only the private host worker enables this catalog. Studio keeps its compact legacy registry.
    internal static class Inspection
    {
        internal static ToolDefinition CompareParameter(AutomationGateway gateway) =>
            new ToolDefinition("topsolid_compare_parameter_values",
                "Compare one named parameter across two to sixteen document revisions. Returns typed values and units or per-document errors.",
                BatchRead.Paging(new JObject
                {
                    ["documentIds"] = Schema.Array(Schema.Text("Exact document revision"), 2, 16),
                    ["name"] = Schema.Text("Exact parameter name", 256)
                }), p => gateway.Read("kernel", () =>
                {
                    var revisions = (JArray)p["documentIds"];
                    BatchInput.Unique(revisions, "document revision");
                    var name = (string)p["name"];
                    var page = BatchRead.Page(revisions.Values<string>(), p,
                        id => new JObject { ["documentId"] = id },
                        id =>
                        {
                            var document = gateway.Document(new JObject { ["documentId"] = id });
                            var element = TopSolidHost.Elements.SearchByName(document, name);
                            if (element.IsEmpty) throw new ArgumentException("Parameter unavailable on this document.");
                            return new JObject { ["value"] = ParameterValues.Native.Read(element) };
                        });
                    page["name"] = name;
                    return page;
                }), "Parameters", new[] { "documentIds", "name" });

        internal static ToolDefinition ReviewDocuments(AutomationGateway gateway) =>
            new ToolDefinition("topsolid_review_modified_documents",
                "Review open documents with unsaved edits, the PDM objects and their owning folders. Does not save or check in.",
                BatchRead.Paging(new JObject()), p => gateway.Read("kernel", () =>
                    BatchRead.Page(TopSolidHost.Documents.GetOpenDocuments().Where(id => TopSolidHost.Documents.IsDirty(id)), p,
                        id => new JObject { ["documentId"] = id.PdmDocumentId },
                        id =>
                        {
                            var pdm = TopSolidHost.Documents.GetPdmObject(id);
                            return new JObject
                            {
                                ["name"] = TopSolidHost.Documents.GetName(id),
                                ["pdmObjectId"] = AutomationValues.Json(pdm),
                                ["ownerId"] = AutomationValues.Json(TopSolidHost.Pdm.GetOwner(pdm))
                            };
                        })), "Documents");

        internal static ToolDefinition WorkManagerStatus(AutomationGateway gateway) =>
            new ToolDefinition("topsolid_get_work_manager_status",
                "Check whether WorkManager is running and count its tasks when available.",
                new JObject(), _ => gateway.Read("work", () =>
                {
                    var manager = TopSolid.WorkManager.Automating.TopSolidWorkManagerHost.WorkManagers;
                    bool started = manager.IsStarted();
                    var result = new JObject { ["started"] = started };
                    if (started) result["taskCount"] = manager.GetTaskCount();
                    return result;
                }), "WorkManager", minimumTopSolidVersion: 719000000);

        internal static void Register(Action<ToolDefinition> register, AutomationGateway gateway, string id,
            string module, string category, string member, Input input, bool paged, int floor, Func<JObject,JObject> read)
        {
            var properties = new JObject();
            string required = null;
            switch(input)
            {
                case Input.Element: properties[required="element"] = Schema.Element(); break;
                case Input.Document: properties[required="documentId"] = Schema.Text("Exact document revision."); break;
                case Input.Pdm: properties[required="pdmObjectId"] = Schema.Text("Exact PDM object ID."); break;
            }
            if (paged) Schema.Page(properties);
            var tool = new ToolDefinition(id, "Read " + member + " through the installed " + module + " module. Check target compatibility before use.",
                properties, p => gateway.Read(module, () => read(p)), category,
                required == null ? new string[0] : new[] { required }, minimumTopSolidVersion:floor);
            tool.Definition["_meta"]["topsolid/sdkMember"] = member;
            register(tool);
        }
    }
}
