using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using TopSolid.Automation.CamInterop;
using TopSolid.Cam.NC.Kernel.Automating;
using TopSolid.Cam.NC.Kernel.DB.Operations;
using TopSolid.Cam.NC.Kernel.DB.SmartObjects;
using TopSolid.Kernel.Automating;
using TopSolid.Kernel.Automating.Host;
using TopSolid.Kernel.DB.D3.Shapes.Topologies;
using NativeSmart = TopSolid.Kernel.DB.SmartObjects.SmartObject;
using NativeSmartList = TopSolid.Kernel.DB.SmartObjects.SmartObjectList;
using ParameterType = TopSolid.Cam.NC.Kernel.Automating.ParameterType;

namespace TopSolid.Automation.CamPreview
{
    // Runs only on the host UI thread. Selection is handled by IUser in the server;
    // application of a staged selection requires the server's existing undo scope.
    internal static class CamParameterAccess
    {
        internal static JObject Handle(JObject request)
        {
            if ((int?)request["version"] != 1 || request.Properties().Any(p => !new[] { "version", "parameterAction", "operation", "names", "name", "kind", "values", "fingerprint" }.Contains(p.Name)))
                throw new ArgumentException("Invalid CAM parameter bridge request.");
            var operation = CamNativeValueCodec.Decode<ElementId>(request["operation"]);
            var doc = DocumentsHost.FindDocument(operation.DocumentId);
            if (operation.IsEmpty || doc == null) throw new ArgumentException("The CAM operation no longer exists.");
            var action = (string)request["parameterAction"];
            if (action == "inspect") {
                if (request["names"] is not JArray names || names.Count > 100) throw new ArgumentException("Request at most 100 parameters.");
                var modified = doc.ModificationId; var dirty = doc.IsDirty;
                var rows = new JArray();
                foreach (var name in names.Values<string>()) {
                    try { rows.Add(Read(Resolve(operation, name), name)); }
                    catch (Exception ex) { rows.Add(new JObject { ["name"] = name, ["nativeEditorReason"] = ex.Message }); }
                }
                if (doc.ModificationId != modified || doc.IsDirty != dirty) throw new InvalidOperationException("CAM document changed during inspection.");
                return new JObject { ["status"] = "ready", ["items"] = rows };
            }
            if (action != "apply") throw new ArgumentException("Unknown CAM parameter action.");
            ApplicationHost.CheckModifying();
            var target = Resolve(operation, (string)request["name"]);
            var before = Read(target, (string)request["name"]);
            if ((bool?)before["nativeEditSupported"] != true || (string)before["selectionKind"] != (string)request["kind"] ||
                (string)before["selectionFingerprint"] != (string)request["fingerprint"])
                throw new InvalidOperationException("The selected parameter changed. Select its geometry again.");
            if (request["values"] is not JArray values || values.Count < 1 || values.Count > 1000 || target is not NCSmartObjectListHandle && values.Count != 1)
                throw new ArgumentException("Invalid selection cardinality.");
            var kind = (string)request["kind"];
            var replacements = new NativeSmartList();
            foreach (var value in values) {
                // Only references within the explicitly selected CAM document are accepted.
                if (value is not JObject payload) throw new ArgumentException("Invalid typed selection payload.");
                foreach (var identity in payload.DescendantsAndSelf().OfType<JObject>().Where(o => o["documentId"] != null && o["id"] != null))
                    if ((string)identity["documentId"] != operation.DocumentId.PdmDocumentId) throw new ArgumentException("Foreign geometry selection.");
                NativeSmart smart;
                if (kind == "Face" || kind == "Edge") {
                    var item = CamNativeValueCodec.Decode<ElementItemId>(value);
                    if (item.IsEmpty) throw new ArgumentException("Empty topology selection.");
                    var element = ElementsHost.FindElement(item.ElementId);
                    smart = kind == "Face" ? (NativeSmart)new ProvidedSmartFace(target.Owner, element, item.ItemLabel) : new ProvidedSmartEdge(target.Owner, element, item.ItemLabel);
                } else smart = SmartObjectConverter.FromAutomating(CamNativeValueCodec.Smart(kind, value), doc);
                if (smart == null || smart.IsInvalid) throw new ArgumentException("The selected geometry is invalid for this parameter.");
                replacements.Add(smart);
            }
            if (target is NCSmartObjectListHandle list) list.SmartObjects = replacements;
            else target.SmartObject = replacements[0];
            var actual = target is NCSmartObjectListHandle ? target.SmartObjects.Cast<NativeSmart>().ToArray() : new[] { target.SmartObject };
            if (target.IsInvalid || actual.Length != replacements.Count || actual.Where((v, i) => v == null || !v.IsEquivalentTo(replacements[i])).Any())
                throw new InvalidOperationException("Native CAM geometry readback failed; roll back this modification.");
            var result = Read(target, (string)request["name"]); result["readBackVerified"] = true; result["status"] = "ready"; return result;
        }
        private static NCSmartObjectBaseHandle Resolve(ElementId operation, string name)
        {
            if (string.IsNullOrWhiteSpace(name) || name.Length > 512) throw new ArgumentException("Invalid parameter name.");
            var handle = TaskOperation.SearchParameter(new ParameterId(new ElementExId(operation), name));
            if (handle == null || handle.Owner == null) throw new ArgumentException("The exact native parameter was not found.");
            return handle;
        }
        private static JObject Read(NCSmartObjectBaseHandle handle, string name)
        {
            var kind = Kind(handle.Data?.SmartType?.Name);
            var list = handle is NCSmartObjectListHandle;
            var row = new JObject { ["name"] = name, ["nativeEditSupported"] = false };
            if (handle.AutomationParameterType is ParameterType.Real or ParameterType.Integer or ParameterType.Boolean or ParameterType.Text) {
                var definition = CamNativeValueCodec.Encode(SmartObjectConverter.ToAutomating(handle.SmartObject));
                if (definition is JObject smart) {
                    row["smartType"] = smart["Type"]?.DeepClone(); row["formula"] = smart["Formula"]?.DeepClone(); row["source"] = smart["ElementId"]?.DeepClone();
                    if (smart["Tolerance"] != null) row["tolerance"] = smart["Tolerance"].DeepClone();
                }
                return row;
            }
            if (kind == null || handle is not NCSmartObjectHandle && !list || list && kind is "Direction" or "Axis" or "Plane") {
                row["nativeEditorReason"] = "This native parameter does not expose a supported geometric value adapter."; return row;
            }
            var values = new JArray();
            foreach (var smart in list ? handle.SmartObjects.Cast<NativeSmart>() : new[] { handle.SmartObject }) {
                if (smart == null) { values.Add(JValue.CreateNull()); continue; }
                if (kind == "Face" || kind == "Edge")
                    values.Add(smart.Target == null ? JValue.CreateNull() : CamNativeValueCodec.Encode(new ElementItemId(ElementsHost.MakeElementId(smart.Target), smart.TargetItemLabel)));
                else if (kind == "Shape") values.Add(smart.Target == null ? JValue.CreateNull() : CamNativeValueCodec.Encode(ElementsHost.MakeElementId(smart.Target)));
                else values.Add(CamNativeValueCodec.Encode(SmartObjectConverter.ToAutomating(smart)));
            }
            row["selectionKind"] = kind; row["selectionMultiple"] = list; row["selectionCount"] = values.Count(v => v.Type != JTokenType.Null);
            // IsReadOnly is still checked by the Automation server immediately before picking/applying.
            var provider = handle.Owner as IAutomationParametersProvider;
            row["nativeEditSupported"] = provider != null && !provider.IsReadOnly(new ParameterId(new ElementExId(ElementsHost.MakeElementId(handle.Owner)), name));
            row["selectionFingerprint"] = Fingerprint(kind, values); return row;
        }
        private static string Kind(string handleType)
        {
            switch (handleType) {
                case "SmartFaceHandle": case "SmartSurfaceHandle": return "Face";
                case "SmartEdgeHandle": case "SmartCurveHandle": return "Edge";
                case "SmartShapeHandle": return "Shape";
                case "SmartPointHandle": return "Point";
                case "SmartDirectionHandle": return "Direction";
                case "SmartAxisHandle": return "Axis";
                case "SmartPlaneHandle": return "Plane";
                case "SmartFrameHandle": return "Frame";
                default: return null;
            }
        }
        private static string Fingerprint(string kind, JArray values)
        {
            var normalized = (JArray)values.DeepClone();
            foreach (var obj in normalized.Descendants().OfType<JObject>()) obj.Remove("documentId"); // EnsureIsDirty rebases the same document before apply.
            using (var hash = SHA256.Create()) return Convert.ToBase64String(hash.ComputeHash(Encoding.UTF8.GetBytes(kind + normalized.ToString(Formatting.None))));
        }
    }
}
