using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using TopSolid.Automation.Mcp.Server.AddIn.Automation;
using TopSolid.Kernel.Automating;

namespace TopSolid.Automation.Mcp.Server.AddIn.Tools
{
    internal static class NamedDocumentActionTools
    {
        private const int MaximumPdmObjectsToScan = 10000;

        public static void Register(AutomationGateway automation, Action<ToolDefinition> register)
        {
            var properties = new JObject
            {
                ["name"] = Schema.Text("Exact document name. Search is limited to one working project."),
                ["projectName"] = Schema.Text("Optional exact working project name; defaults to TopSolid's current project.", 256)
            };
            register(new ToolDefinition("topsolid_open_document_by_name",
                "Open one exact named document in the current working project, or in projectName when supplied. Resolves the PDM object and latest document revision in one action, then calls IDocuments.Open. No file picker or project browsing. Stops if the name is missing or ambiguous. Review and confirm the exact resolved document and synchronized-document scope.",
                properties, p => Open(automation, p), "Documents", new[] { "name" }, false,
                ApiRefs.Kernel("IPdm.GetCurrentProject", "IPdm.GetProjects", "IPdm.GetName", "IPdm.GetType", "IPdm.GetOwner", "IPdm.SearchDocumentByName", "IPdm.GetConstituents",
                    "IDocuments.GetDocument", "IDocuments.Exists", "IDocuments.GetOpenDocuments", "IDocuments.Open", "IDocuments.GetPdmObject", "IDocuments.GetTypeFullName"),
                validate: Validate, preview: p => Preview(automation, p),
                effect: "Resolve the exact named PDM document, open its current revision, and return that revision for later actions. Opening may update the document and synchronized documents; it is outside geometry undo."));
        }

        private static void Validate(JObject arguments)
        {
            if (string.IsNullOrWhiteSpace((string)arguments["name"])) throw new ArgumentException("An exact document name is required.");
            if (arguments["projectName"] != null && string.IsNullOrWhiteSpace((string)arguments["projectName"]))
                throw new ArgumentException("projectName must be omitted or contain a working project name.");
        }

        private static JObject Preview(AutomationGateway automation, JObject arguments)
        {
            var target = Resolve(arguments);
            var document = new JObject { ["documentId"] = target.Document.PdmDocumentId };
            var preview = automation.PreviewDocument(document, requireOpen: false);
            preview["operation"] = "openNamedDocument";
            preview["requestedName"] = (string)arguments["name"];
            preview["projectName"] = target.ProjectName;
            preview["pdmObjectId"] = target.PdmObject.Id;
            preview["alreadyOpen"] = TopSolidHost.Documents.GetOpenDocuments().Contains(target.Document);
            return preview;
        }

        private static JObject Open(AutomationGateway automation, JObject arguments)
        {
            var target = Resolve(arguments);
            var original = target.Document.PdmDocumentId;
            var alreadyOpen = TopSolidHost.Documents.GetOpenDocuments().Contains(target.Document);
            var document = target.Document;
            if (!alreadyOpen) TopSolidHost.Documents.Open(ref document);

            // Open can advance a minor revision. Return only the current handle
            // read back from PDM, so the next modeling/save action uses a live ID.
            var latest = TopSolidHost.Documents.GetDocument(target.PdmObject);
            if (latest.IsEmpty || !TopSolidHost.Documents.Exists(latest))
                throw new InvalidOperationException("The document opened, but its current PDM revision could not be resolved. Do not retry; inspect the document in TopSolid.");
            var result = automation.DocumentSummary(latest);
            result["originalDocumentId"] = original;
            result["pdmObjectId"] = target.PdmObject.Id;
            result["projectName"] = target.ProjectName;
            TopSolidHost.Pdm.GetType(target.PdmObject, out var extension);
            result["extension"] = extension;
            result["opened"] = true;
            result["alreadyOpen"] = alreadyOpen;
            return result;
        }

        private static ResolvedTarget Resolve(JObject arguments)
        {
            var projectName = (string)arguments["projectName"];
            var project = string.IsNullOrWhiteSpace(projectName) ? TopSolidHost.Pdm.GetCurrentProject() : ResolveProject(projectName);
            if (project.IsEmpty) throw new InvalidOperationException("TopSolid has no current working project. Select the intended project, then retry the named open.");
            if (TopSolidHost.Pdm.GetType(project, out _) != PdmObjectType.WorkingProject)
                throw new ArgumentException("Named document open is scoped to a working project.");
            var resolvedProjectName = TopSolidHost.Pdm.GetName(project);
            var requestedName = (string)arguments["name"];

            var ids = TopSolidHost.Pdm.SearchDocumentByName(project, requestedName).Distinct().ToList();
            var matches = ExactNativeMatches(ids, requestedName);
            if (matches.Count == 0)
                matches = ScanProject(project, requestedName);

            if (matches.Count == 0)
                throw new InvalidOperationException("No native TopSolid document named \"" + requestedName + "\" was found in working project \"" + resolvedProjectName + "\". No document was opened.");
            if (matches.Count > 1)
                throw new InvalidOperationException("More than one native TopSolid document named \"" + requestedName + "\" exists in working project \"" + resolvedProjectName + "\". No document was opened; specify a unique project/document location.");

            var pdmObject = matches[0];
            var document = TopSolidHost.Documents.GetDocument(pdmObject);
            if (document.IsEmpty || !TopSolidHost.Documents.Exists(document))
                throw new InvalidOperationException("The matching PDM item has no accessible current document revision. No document was opened.");
            if (!TopSolidHost.Documents.GetPdmObject(document).Equals(pdmObject))
                throw new InvalidOperationException("The resolved document revision does not match the named PDM object. No document was opened.");
            return new ResolvedTarget(project, resolvedProjectName, pdmObject, document);
        }

        private static PdmObjectId ResolveProject(string projectName)
        {
            var result = PdmCreationContextTools.FindProjects(projectName);
            if (!(bool)result["complete"])
                throw new InvalidOperationException("Working project lookup was incomplete. No document was opened.");
            var projects = (JArray)result["projectMatches"];
            if (projects.Count == 0) throw new InvalidOperationException("No working project named \"" + projectName + "\" was found. No document was opened.");
            if (projects.Count > 1) throw new InvalidOperationException("More than one working project is named \"" + projectName + "\". No document was opened.");
            return new PdmObjectId((string)projects[0]["pdmObjectId"]);
        }

        private static List<PdmObjectId> ExactNativeMatches(IEnumerable<PdmObjectId> ids, string requestedName) => ids
            .Where(id => string.Equals(TopSolidHost.Pdm.GetName(id), requestedName, StringComparison.OrdinalIgnoreCase))
            .Where(id => TopSolidHost.Pdm.GetType(id, out _) == PdmObjectType.TopSolidDocument)
            .Distinct()
            .ToList();

        // SearchDocumentByName is the fast path. A bounded ownership walk is a
        // fallback for newly created or nested items the PDM search index has
        // not returned yet; it never follows cross-project references.
        private static List<PdmObjectId> ScanProject(PdmObjectId project, string requestedName)
        {
            var pending = new Queue<PdmObjectId>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            var matches = new List<PdmObjectId>();
            pending.Enqueue(project);
            var scanned = 0;
            while (pending.Count > 0)
            {
                var parent = pending.Dequeue();
                if (!seen.Add(parent.Id)) continue;
                TopSolidHost.Pdm.GetConstituents(parent, out var folders, out var documents);
                scanned += folders.Count + documents.Count;
                if (scanned > MaximumPdmObjectsToScan)
                    throw new InvalidOperationException("The working project exceeds the bounded named-document lookup limit. No document was opened.");

                foreach (var folder in folders)
                    if (TopSolidHost.Pdm.GetType(folder, out _) == PdmObjectType.Folder) pending.Enqueue(folder);
                foreach (var document in documents)
                {
                    if (string.Equals(TopSolidHost.Pdm.GetName(document), requestedName, StringComparison.OrdinalIgnoreCase) &&
                        TopSolidHost.Pdm.GetType(document, out _) == PdmObjectType.TopSolidDocument)
                        matches.Add(document);
                }
            }
            return matches.Distinct().ToList();
        }

        private sealed class ResolvedTarget
        {
            public ResolvedTarget(PdmObjectId project, string projectName, PdmObjectId pdmObject, DocumentId document)
            { Project = project; ProjectName = projectName; PdmObject = pdmObject; Document = document; }
            public PdmObjectId Project { get; }
            public string ProjectName { get; }
            public PdmObjectId PdmObject { get; }
            public DocumentId Document { get; }
        }
    }
}
