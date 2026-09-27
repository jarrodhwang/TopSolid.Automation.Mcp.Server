using System;
using System.Collections.Generic;
using System.Linq;
using System.ServiceModel;
using Newtonsoft.Json.Linq;
using TopSolid.Automation.CamInterop;
using TopSolid.Automation.Mcp.Server.AddIn.Automation;
using TopSolid.Kernel.Automating;
using TopSolid.Cam.NC.Kernel.Automating;

namespace TopSolid.Automation.Mcp.Server.AddIn.Tools
{
    internal static class CamParameterSelectionTools
    {
        internal const string PickTool = "topsolid_pick_cam_parameter_value", WriteTool = "topsolid_set_cam_parameter_selection";
        internal static void Register(AutomationGateway a, Action<ToolDefinition> register)
        {
            // Server-owned selection receipts. A picker never modifies the operation.
            var selections = new Dictionary<string, (DateTime Expires, JObject Value)>();
            a.DocumentRevisionChanged += (before, after) => {
                foreach (var key in selections.Keys.ToArray()) {
                    var entry = selections[key];
                    if ((string)entry.Value["operation"]?["documentId"] != before) continue;
                    try {
                        var rebased = MutationReferences.Rebase(new JObject { ["documentId"] = before, ["selection"] = entry.Value.DeepClone() }, after);
                        selections[key] = (entry.Expires, (JObject)rebased["selection"]);
                    } catch (ArgumentException) { selections.Remove(key); } // Invalidate a stale receipt without obscuring the committed edit.
                }
            };
            var api = CamParameterValues.ReadApi.Concat(ApiRefs.Kernel("IUser.AskFace", "IUser.AskFaceList", "IUser.AskEdge", "IUser.AskEdgeList", "IUser.AskShape", "IUser.AskShapes", "IUser.AskPoint3D", "IUser.AskPoint3DList", "IUser.AskDirection3D", "IUser.AskAxis3D", "IUser.AskPlane3D", "IUser.AskFrame3D", "IUser.AskFrame3DList", "IApplication.BringToFrontWindow")).ToArray();
            var pick = new ToolDefinition(PickTool, "Interactive native TopSolid geometry picker for one exact CAM parameter. Use only when the user requests selection. Returns a staged selectionId; does not modify the parameter. Requires the registered Studio CAM add-in and the target document already active. Cancel with Escape in TopSolid.",
                new JObject { ["element"] = Schema.Element(), ["name"] = Schema.Text("Exact native parameter name.", 512) }, p => a.Read("cam", () => {
                    var op = a.CamElement(p); var access = CamParameterValues.Native; var id = access.Resolve(op, (string)p["name"]); var row = access.Read(id);
                    if (!op.IsCreated || TopSolidHost.Documents.EditedDocument != op.ElementId.DocumentId) throw new InvalidOperationException("Activate the selected CAM document in TopSolid before selecting geometry.");
                    if (TopSolidHost.Application.ActiveCommandFullName is string command && command.Length > 0) throw new InvalidOperationException("Finish the active TopSolid command before selecting geometry.");
                    var meta = CamParameterBridge.Inspect(op, id.Name);
                    RequireEditable(row, meta);
                    TopSolidHost.Application.BringToFrontWindow();
                    var user = TopSolidHost.User; var channel = user as IContextChannel; var oldTimeout = channel?.OperationTimeout;
                    JArray values;
                    try { if (channel != null) channel.OperationTimeout = TimeSpan.FromMinutes(20); values = Pick(user, (string)meta["selectionKind"], (bool?)meta["selectionMultiple"] == true, (string)row["displayName"]); }
                    finally { if (channel != null && oldTimeout.HasValue) channel.OperationTimeout = oldTimeout.Value; }
                    if (values == null) return new JObject { ["status"] = "cancelled", ["changed"] = false };
                    if (values.Count == 0 || values.Count > 1000 || values.Any(v => v.Type == JTokenType.Null)) throw new ArgumentException("Select valid geometry.");
                    if (values.Select(v => v.ToString(Newtonsoft.Json.Formatting.None)).Distinct(StringComparer.Ordinal).Count() != values.Count) throw new ArgumentException("Select each geometry item once.");
                    foreach (var identity in values.Descendants().OfType<JObject>().Where(v => v["documentId"] != null && v["id"] != null))
                        if ((string)identity["documentId"] != op.ElementId.DocumentId.PdmDocumentId) throw new ArgumentException("Select geometry in the selected CAM document.");
                    var current = CamParameterBridge.Inspect(op, id.Name);
                    if (TopSolidHost.Documents.EditedDocument != op.ElementId.DocumentId || (string)current["selectionFingerprint"] != (string)meta["selectionFingerprint"])
                        throw new InvalidOperationException("The CAM document or parameter changed during selection. Select again.");
                    foreach (var expired in selections.Where(s => s.Value.Expires < DateTime.UtcNow).Select(s => s.Key).ToArray()) selections.Remove(expired);
                    if (selections.Count >= 100) throw new InvalidOperationException("Apply or discard the existing staged selections first.");
                    var key = Guid.NewGuid().ToString("D");
                    selections[key] = (DateTime.UtcNow.AddMinutes(20), new JObject { ["operation"] = CamNativeValueCodec.Encode(op.ElementId), ["name"] = id.Name,
                        ["kind"] = meta["selectionKind"].DeepClone(), ["values"] = values, ["fingerprint"] = meta["selectionFingerprint"].DeepClone(), ["processId"] = TopSolidHost.Application.ProcessId });
                    return new JObject { ["status"] = "selected", ["selectionId"] = key, ["kind"] = meta["selectionKind"].DeepClone(), ["count"] = values.Count, ["changed"] = false,
                        ["element"] = CamNativeValueCodec.Encode(op.ElementId), ["name"] = id.Name };
                }), "Cam/Operation", new[] { "element", "name" }, true, api);
            pick.Definition["annotations"]["idempotentHint"] = false; pick.Definition["_meta"]["topsolid/interactive"] = true; register(pick);
            var props = DocumentActionTools.Target(); props["element"] = Schema.Element(); props["name"] = Schema.Text("Exact parameter name.", 512); props["selectionId"] = Schema.Text("Staged selection receipt from the native picker.", 36);
            JObject Selection(JObject p) {
                if (!selections.TryGetValue((string)p["selectionId"], out var entry) || entry.Expires < DateTime.UtcNow || (int)entry.Value["processId"] != TopSolidHost.Application.ProcessId ||
                    !JToken.DeepEquals(entry.Value["operation"], p["element"]) || (string)entry.Value["name"] != (string)p["name"])
                    throw new ArgumentException("This native selection expired or belongs to another operation. Select again.");
                return (JObject)entry.Value.DeepClone();
            }
            register(new ToolDefinition(WriteTool, "Apply a staged native CAM geometry selection after confirmation, with exact owner/type checks and readback. No arbitrary geometry or CLR payloads are accepted. Does not save or calculate toolpaths.", props,
                p => { var selection = Selection(p); return a.Modify(p, "set CAM geometry parameter", "cam", (doc, current) => {
                    var op = a.CamElement(current); var row = CamParameterValues.Native.Read(CamParameterValues.Native.Resolve(op, (string)current["name"]));
                    var native = CamParameterBridge.Inspect(op, (string)current["name"]); RequireEditable(row, native);
                    selection.Remove("processId"); selection["parameterAction"] = "apply";
                    selection = MutationReferences.Rebase(new JObject { ["documentId"] = p["documentId"].DeepClone(), ["selection"] = selection }, doc.PdmDocumentId)["selection"] as JObject;
                    var result = CamParameterBridge.Call(selection);
                    if ((bool?)result["readBackVerified"] != true) throw new InvalidOperationException("Native parameter change was not verified.");
                    AutomationGateway.RequireValid(op.ElementId, "CAM parameter owner"); selections.Remove((string)p["selectionId"]);
                    result["recalculationMayBeRequired"] = true; result["ncGenerated"] = false; return result;
                }, EditStage.Machining); }, "Cam/Operation", new[] { "documentId", "element", "name", "selectionId" }, false, api, MutationReferences.Validate,
                p => { var preview = a.PreviewDocument(p, "cam"); var selection = Selection(p); var op = a.CamElement(p);
                    var row = CamParameterValues.Native.Read(CamParameterValues.Native.Resolve(op, (string)p["name"])); var meta = CamParameterBridge.Inspect(op, (string)p["name"]); RequireEditable(row, meta);
                    if ((string)meta["selectionFingerprint"] != (string)selection["fingerprint"]) throw new InvalidOperationException("The parameter changed after selection. Select again.");
                    preview["parameterName"] = row["displayName"]; preview["operationName"] = CamNames.OperationName(op); preview["currentValue"] = row["displayValue"];
                    preview["selectionKind"] = selection["kind"]; preview["selectedCount"] = ((JArray)selection["values"]).Count; preview["selectionFingerprint"] = meta["selectionFingerprint"]; return preview;
                }));
        }
        private static void RequireEditable(JObject row, JObject meta)
        { if ((bool?)row["readOnly"] != false || (bool?)meta["nativeEditSupported"] != true) throw new ArgumentException("The native parameter is read-only or has no compatible selection adapter."); }
        internal static JArray Pick(IUser user, string kind, bool multiple, string label)
        {
            if (multiple && kind is "Direction" or "Axis" or "Plane") throw new ArgumentException("This native picker does not support lists.");
            var question = new UserQuestion("Studio CAM", label, "", UserQuestionFlags.None); UserAnswerType answer; JArray values;
            switch (kind) {
                case "Face": if (multiple) { answer = user.AskFaceList(question, null, out var list); values = list == null ? null : new JArray(list.Select(v => CamNativeValueCodec.Encode(v))); } else { answer = user.AskFace(question, ElementItemId.Empty, out var item); values = new JArray(CamNativeValueCodec.Encode(item)); } break;
                case "Edge": if (multiple) { answer = user.AskEdgeList(question, null, out var list); values = list == null ? null : new JArray(list.Select(v => CamNativeValueCodec.Encode(v))); } else { answer = user.AskEdge(question, ElementItemId.Empty, out var item); values = new JArray(CamNativeValueCodec.Encode(item)); } break;
                case "Shape": if (multiple) { answer = user.AskShapes(question, out var list); values = list == null ? null : new JArray(list.Select(v => CamNativeValueCodec.Encode(v))); } else { answer = user.AskShape(question, ElementId.Empty, out var item); values = new JArray(CamNativeValueCodec.Encode(item)); } break;
                case "Point": if (multiple) { answer = user.AskPoint3DList(question, null, out var list); values = list == null ? null : new JArray(list.Select(v => CamNativeValueCodec.Encode(v))); } else { answer = user.AskPoint3D(question, null, out var item); values = new JArray(CamNativeValueCodec.Encode(item)); } break;
                case "Frame": if (multiple) { answer = user.AskFrame3DList(question, null, out var list); values = list == null ? null : new JArray(list.Select(v => CamNativeValueCodec.Encode(v))); } else { answer = user.AskFrame3D(question, true, null, out var item); values = new JArray(CamNativeValueCodec.Encode(item)); } break;
                case "Direction": answer = user.AskDirection3D(question, true, null, out var direction); values = new JArray(CamNativeValueCodec.Encode(direction)); break;
                case "Axis": answer = user.AskAxis3D(question, true, null, out var axis); values = new JArray(CamNativeValueCodec.Encode(axis)); break;
                case "Plane": answer = user.AskPlane3D(question, true, null, out var plane); values = new JArray(CamNativeValueCodec.Encode(plane)); break;
                default: throw new ArgumentException("Unsupported native picker.");
            }
            return answer == UserAnswerType.Ok ? values : null;
        }
    }
}
