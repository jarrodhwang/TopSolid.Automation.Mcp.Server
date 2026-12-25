using System;
using System.Linq;
using Newtonsoft.Json.Linq;
using TopSolid.Automation.Mcp.Contracts;
using TopSolid.Automation.Mcp.Server.AddIn.Automation;

namespace TopSolid.Automation.Mcp.Server.AddIn.Tools
{
    internal sealed class ToolDefinition
    {
        public ToolDefinition(string name, string description, JObject properties, Func<JObject, JObject> execute,
            string category = "System", string[] required = null, bool readOnly = true, string[] api = null, Action<JObject> validate = null,
            Func<JObject, JObject> preview = null, string effect = null, string defaults = null, string defaultLengthUnits = null,
            Func<JObject, JObject, JObject> executePrepared = null, int? minimumTopSolidVersion = null, bool offline = false)
        {
            Name = name;
            Execute = execute;
            ExecutePrepared = executePrepared;
            ReadOnly = readOnly;
            if (offline && !readOnly) throw new ArgumentException("Offline reference tools must be read-only.", nameof(offline));
            Offline = offline;
            Category = category;
            ValidateArguments = validate;
            Preview = preview;
            Effect = effect ?? "Modify the specified document in one undoable modification. Changes are not saved automatically.";
            Defaults = defaults;
            DefaultLengthUnits = defaultLengthUnits;
            MinimumTopSolidVersion = minimumTopSolidVersion ?? MinimumVersionForTool(name, category);
            Definition = new JObject
            {
                ["name"] = name, ["description"] = description,
                ["inputSchema"] = new JObject
                {
                    ["type"] = "object", ["properties"] = properties,
                    ["required"] = new JArray(required ?? new string[0]), ["additionalProperties"] = false
                },
                ["annotations"] = new JObject
                {
                    ["readOnlyHint"] = readOnly, ["destructiveHint"] = !readOnly,
                    ["idempotentHint"] = readOnly, ["openWorldHint"] = false
                },
                ["_meta"] = new JObject { ["topsolid/category"] = category, ["topsolid/offline"] = offline,
                    ["topsolid/domain"] = AutomationToolDomains.ForCategory(category),
                    ["topsolid/minimumVersion"] = MinimumTopSolidVersion % 1000000 == 0 ? TopSolidVersionSupport.Display(MinimumTopSolidVersion) : TopSolidVersionSupport.DisplayFull(MinimumTopSolidVersion),
                    ["topsolid/minimumVersionValue"] = MinimumTopSolidVersion,
                    ["topsolid/api"] = new JArray((api ?? new string[0])
                        .Concat(CreationNames.Supports(name) ? CreationNames.Api : new string[0])
                        .Concat(!readOnly && category != "Pdm" ? ApiRefs.Kernel("IDocuments.IsSynchronized", "IDocuments.GetSynchronizedDocuments", "IDocuments.GetPdmObject", "IDocuments.GetPdmMinorRevision") : new string[0])
                        .Select(ApiRefs.LocalPathForReference)
                        .Distinct()),
                    ["topsolid/requiresConfirmation"] = !readOnly }
            };
        }
        public string Name { get; }
        public string Category { get; }
        public bool ReadOnly { get; }
        public bool Offline { get; }
        public JObject Definition { get; }
        public Func<JObject, JObject> Execute { get; }
        public Func<JObject, JObject, JObject> ExecutePrepared { get; }
        public Action<JObject> ValidateArguments { get; }
        public Func<JObject, JObject> Preview { get; }
        public string Effect { get; }
        public string Defaults { get; }
        public string DefaultLengthUnits { get; }
        public int MinimumTopSolidVersion { get; }

        private static int MinimumVersionForTool(string name, string category)
        {
            switch (name)
            {
                case "topsolid_get_status":
                case "topsolid_get_active_document":
                case "topsolid_get_document_info":
                case "topsolid_list_document_summaries":
                case "topsolid_list_documents":
                case "topsolid_list_loaded_documents":
                    return TopSolidVersionSupport.MinimumConnectionVersion;
            }
            return string.Equals(category, "Cae", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(category, "Electrode", StringComparison.OrdinalIgnoreCase)
                ? TopSolidVersionSupport.CaeAndElectrodeMinimumVersion
                : TopSolidVersionSupport.MinimumSupportedVersion;
        }
    }
}
