using System;
using System.Linq;
using Newtonsoft.Json.Linq;
using TopSolid.Automation.Mcp.Server.AddIn.Automation;
using TopSolid.Kernel.Automating;

namespace TopSolid.Automation.Mcp.Server.AddIn.Tools
{
    internal static class DocumentActionTools
    {
        public static void Register(AutomationGateway a, Action<ToolDefinition> register)
        {
            register(new ToolDefinition("topsolid_open_document", "Open this exact TopSolid PDM document revision through IDocuments.Open. The document may be closed; no file picker or manual UI opening is needed. Opening can update the revision and synchronized documents, so review the preview and confirm.",
                Target(), p => { a.PreviewDocument(p, requireOpen: false); var doc = a.Document(p); var old = doc.PdmDocumentId;
                    var alreadyOpen = TopSolidHost.Documents.GetOpenDocuments().Contains(doc);
                    if (!alreadyOpen) TopSolidHost.Documents.Open(ref doc);
                    var result = a.DocumentSummary(doc); result["originalDocumentId"] = old; result["opened"] = true; result["alreadyOpen"] = alreadyOpen; return result; },
                "Documents", new[] { "documentId" }, false, ApiRefs.Kernel("IDocuments.Open"), MutationReferences.Validate, p => a.PreviewDocument(p, requireOpen: false),
                "Open this document window. TopSolid may update it and change its revision during opening. This action is outside the geometry undo transaction."));
            register(new ToolDefinition("topsolid_save_document", "Save this exact document revision through IDocuments.Save. If closed, the server opens it first and then saves it; no file picker or manual opening is needed. Requires confirmation, including synchronized documents in the preview. Saving does not check in.",
                Target(), p => { a.PreviewDocument(p, requireOpen: false); var doc = a.Document(p); var original = doc.PdmDocumentId;
                    var alreadyOpen = TopSolidHost.Documents.GetOpenDocuments().Contains(doc);
                    if (!alreadyOpen) TopSolidHost.Documents.Open(ref doc);
                    var pdmObject = TopSolidHost.Documents.GetPdmObject(doc);
                    var latest = TopSolidHost.Documents.GetDocument(pdmObject);
                    if (!latest.IsEmpty && TopSolidHost.Documents.Exists(latest)) doc = latest;
                    TopSolidHost.Documents.Save(doc);
                    var affectedDocuments = TopSolidHost.Documents.IsSynchronized(doc)
                        ? TopSolidHost.Documents.GetSynchronizedDocuments(doc).Concat(new[] { doc }).Distinct().ToArray()
                        : new[] { doc };
                    var affectedPdmObjects = affectedDocuments.Select(TopSolidHost.Documents.GetPdmObject).Distinct().ToArray();
                    TopSolidHost.Pdm.SaveSeveral(affectedPdmObjects.ToList(), false);
                    var current = TopSolidHost.Documents.GetDocument(pdmObject);
                    if (!current.IsEmpty && TopSolidHost.Documents.Exists(current)) doc = current;
                    var documentSaved = affectedPdmObjects.All(item => {
                        var revision = TopSolidHost.Documents.GetDocument(item);
                        return !revision.IsEmpty && TopSolidHost.Documents.Exists(revision) && !TopSolidHost.Documents.IsDirty(revision);
                    });
                    var pdmSaved = !affectedPdmObjects.Any(TopSolidHost.Pdm.IsDirty);
                    return new JObject { ["operation"] = "save", ["originalDocumentId"] = original, ["documentId"] = doc.PdmDocumentId,
                        ["openedForSave"] = !alreadyOpen, ["alreadyOpen"] = alreadyOpen, ["documentSaved"] = documentSaved,
                        ["pdmSaved"] = pdmSaved, ["saved"] = documentSaved && pdmSaved, ["checkInPerformed"] = false }; },
                "Documents", new[] { "documentId" }, false, ApiRefs.Kernel("IDocuments.Open", "IDocuments.GetOpenDocuments", "IDocuments.GetPdmObject", "IDocuments.GetDocument", "IDocuments.Exists", "IDocuments.Save", "IDocuments.IsDirty", "IDocuments.IsSynchronized", "IDocuments.GetSynchronizedDocuments", "IPdm.SaveSeveral", "IPdm.IsDirty"), MutationReferences.Validate, p => a.PreviewDocument(p, requireOpen: false),
                "Open the exact document if needed, then persist its current revision through IDocuments.Save and IPdm.SaveSeveral, including its synchronized group. The confirmed preview records that scope. Outside geometry undo; not check-in or NC export."));
            foreach (var action in new[] { "update", "rebuild", "rename" })
            {
                var operation = action;
                var properties = Target();
                if (operation == "rename") properties["name"] = Schema.Text("New document name.", 128);
                if (operation == "update") properties["allStages"] = Schema.Boolean("Update operations after the current stage too; default false.");
                register(new ToolDefinition("topsolid_" + operation + "_document", operation + " the target document in an undoable modification. Requires confirmation. Does not save.", properties,
                    p => a.Modify(p, operation + " document", "kernel", (doc, current) =>
                    {
                        if (operation == "update") TopSolidHost.Documents.Update(doc, (bool?)current["allStages"] ?? false);
                        else if (operation == "rebuild") TopSolidHost.Documents.Rebuild(doc);
                        else TopSolidHost.Documents.SetName(doc, (string)current["name"]);
                        var result = a.DocumentSummary(doc); result["action"] = operation; return result;
                    }), "Documents", operation == "rename" ? new[] { "documentId", "name" } : new[] { "documentId" }, false,
                    ApiRefs.Kernel("IApplication.StartModification", "IApplication.EndModification", "IDocuments.EnsureIsDirty", operation == "update" ? "IDocuments.Update" : operation == "rebuild" ? "IDocuments.Rebuild" : "IDocuments.SetName"),
                    MutationReferences.Validate, p => a.PreviewDocument(p)));
            }
        }
        internal static JObject Target() => new JObject { ["documentId"] = Schema.Text("Exact target document revision ID returned by a live tool.") };
    }
}
