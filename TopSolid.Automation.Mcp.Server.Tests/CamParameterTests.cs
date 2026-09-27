using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using TopSolid.Automation.Mcp.Server.AddIn.Automation;
using TopSolid.Automation.Mcp.Server.AddIn.Protocol;
using TopSolid.Automation.Mcp.Server.AddIn.Tools;
using TopSolid.Kernel.Automating;
using TopSolid.Cam.NC.Kernel.Automating;
using CamParameters = TopSolid.Cam.NC.Kernel.Automating.IParameters;
using CamParameterType = TopSolid.Cam.NC.Kernel.Automating.ParameterType;

namespace TopSolid.Automation.Mcp.Server.Tests
{
    internal static partial class Program
    {
        private static void CamSimulationLifecycle()
        {
            var reads = 0;
            var elapsed = CamAnimationLifecycle.WaitForCompletion(() => ++reads > 1, TimeSpan.FromSeconds(1));
            Check(reads == 3 && elapsed >= TimeSpan.Zero, "Completed CAM animation was not allowed to settle before commit");

            var timeout = Throws<TimeoutException>(() => CamAnimationLifecycle.WaitForCompletion(() => false, TimeSpan.FromMilliseconds(1)));
            Check(timeout.Message.Contains("CAM animation did not complete"), "CAM animation timeout did not produce an actionable failure");
        }

        private static void CamParameters()
        {
            var toolFields = new Dictionary<string, string> { ["ToolDefinitionName"] = " Ball Nose Mill D10 L25 SD10 ",
                ["PocketDescription"] = "T 1", ["ToolFunction"] = "BallNoseMill" };
            var toolDisplay = CamToolPresentation.FromValues(toolFields);
            Check(CamToolPresentation.ReferenceDocument("source_0_2:86").PdmDocumentId == "source_0_2", "Native tool reference lost its exact minor revision");
            foreach (var reference in new[] { "", "source", "source:unknown", "source:-1" })
                Check(CamToolPresentation.ReferenceDocument(reference).IsEmpty, "Unverified tool reference became a preview target");
            Check((string)toolDisplay["toolDisplayName"] == "T 1 : Ball Nose Mill D10 L25 SD10", "Native tool pocket/specification formatting failed");
            toolFields.Remove("PocketDescription");
            Check((string)CamToolPresentation.FromValues(toolFields)["toolDisplayName"] == "Ball Nose Mill D10 L25 SD10", "Missing pocket invented a tool number");
            toolFields.Clear();
            Check(CamToolPresentation.FromValues(toolFields)["toolDisplayName"].Type == JTokenType.Null, "Missing tool metadata invented a cutter definition");
            var operation = new ElementExId(new ElementId(new DocumentId("cam-revision"), 12788));
            var id = new ParameterId(operation, "CuttingSpeed@CuttingConditions");
            var type = CamParameterType.Real; SmartObject stored = new SmartReal(UnitType.Velocity, 2);
            var readOnly = false; var enumName = ""; var refuseChange = false; var failMetadata = false; var failValue = false;
            var choices = new List<string> { "Off", "__", "Flood", "", "Mist" };
            var feed = new SmartReal(UnitType.Velocity, .001); var spindle = new SmartReal(UnitType.AngularVelocity, 100); var bound = new SmartReal(UnitType.Length, .025);
            var all = new List<ParameterId> { id };
            var proxy = new ContractProxy<CamParameters>((c, args) => {
                switch (c.MethodName) {
                    case "GetParameters": return all;
                    case "GetType": return type;
                    case "GetValue": if (failValue) throw new InvalidOperationException("Generic value unavailable"); return stored;
                    case "GetName": return "Cutting speed";
                    case "GetFullName": return ((ParameterId)args[0]).Name;
                    case "GetLocalizedName": return "절삭 속도";
                    case "GetCategories": return new[] { "CuttingConditions" };
                    case "ToStringValue": return "120 m/min";
                    case "ToInvariantStringValue": return "120m/min";
                    case "IsReadOnly": if (failMetadata) throw new InvalidOperationException("Metadata unavailable"); return readOnly;
                    case "GetEnumTypeName": return enumName;
                    case "GetParameterEnumValueNames": return choices;
                    case "GetValueFeedRateValue": return feed;
                    case "GetValueSpindleRateValue": return spindle;
                    case "GetValueBoundValue": return bound;
                    case "GetValueBoundElement": return ElementId.Empty;
                    case "SetValue":
                        if (refuseChange) return false;
                        if (args[1] is SmartReal numeric && CamParameterValues.Composite(type.ToString())) {
                            if (type == CamParameterType.FeedRate) feed = numeric; else if (type == CamParameterType.SpindleRate) spindle = numeric; else bound = numeric;
                        } else stored = (SmartObject)args[1]; return true;
                    default: throw new NotSupportedException(c.MethodName);
                }
            });
            var access = new CamParameterValues(proxy.Interface, _ => "Face milling");
            var row = access.Read(id);
            Check((string)row["unitType"] == "Velocity" && (double)row["realValueSI"] == 2 && (string)row["displayName"] == "절삭 속도", "CAM values lost real units or friendly names");
            Check((bool)row["editSupported"] && (string)row["parameter"]["name"] == "CuttingSpeed@CuttingConditions", "CAM identity must preserve exact category name");
            var request = new JObject { ["valueType"] = "Real", ["unitType"] = "Length", ["realValueSI"] = .0666666666667 };
            var failure = Throws<ArgumentException>(() => access.Preflight(id, request, out _));
            Check(failure.Message.Contains("Velocity") && !proxy.Calls.Contains("SetValue"), "Wrong cutting-speed Length unit must fail before any native setter or approval");
            request["unitType"] = "Velocity";
            var changed = access.Set(id, request);
            Check((bool)changed["readBackVerified"] && (bool)changed["changed"] && ((SmartReal)stored).UnitType == UnitType.Velocity, "Typed CAM change lacks verified readback");
            // Equal computed values do not prove the approved literal replacement occurred.
            refuseChange = true;
            stored = new SmartReal(UnitType.Velocity, (double)request["realValueSI"]) { Type = SmartRealType.Formula, Formula = "NominalCuttingSpeed" };
            var retainedFormula = Throws<InvalidOperationException>(() => access.Set(id, request));
            Check(retainedFormula.Message.Contains("formula/reference"), "Matching computed value must not hide a refused literal replacement");
            stored = new SmartReal(UnitType.Velocity, (double)request["realValueSI"]);
            refuseChange = true; request["realValueSI"] = 3;
            Throws<InvalidOperationException>(() => access.Set(id, request));
            var end = new List<bool>();
            Throws<InvalidOperationException>(() => ModificationScope.Run("CAM mismatch", _ => true, (commit, update) => end.Add(commit), () => access.Set(id, request)));
            Check(end.SequenceEqual(new[] { false }), "Native refusal must roll back the CAM transaction");
            refuseChange = false; readOnly = true;
            var beforeSets = proxy.Calls.Count(c => c == "SetValue"); Throws<ArgumentException>(() => access.Set(id, request));
            Check(proxy.Calls.Count(c => c == "SetValue") == beforeSets, "Read-only CAM parameter was sent to setter");
            readOnly = false; failMetadata = true; row = access.Read(id);
            Check((bool?)row["editSupported"] == false && row["metadataErrors"]["readOnly"] != null && row["realValueSI"] != null, "Partial metadata failure must retain value but disable editing");
            Throws<ArgumentException>(() => access.Preflight(id, request, out _)); failMetadata = false;
            stored = new SmartReal(UnitType.None, 2);
            Check(!(bool)access.Read(id)["editSupported"], "Unknown units must never be inferred from CuttingSpeed name");
            Throws<ArgumentException>(() => access.Preflight(id, request, out _));
            type = CamParameterType.Integer; stored = new SmartInteger(2); enumName = "CoolantMode";
            row = access.Read(id); var allowed = (JArray)row["allowedValues"];
            Check(allowed.Select(c => (int)c["value"]).SequenceEqual(new[] { 0, 2, 4 }), "Excluded enumeration holes were renumbered or exposed");
            request = new JObject { ["valueType"] = "Integer", ["integerValue"] = 1 };
            Throws<ArgumentException>(() => access.Preflight(id, request, out _));
            request["integerValue"] = 4; access.Set(id, request);
            Check(((SmartInteger)stored).Value == 4, "Native enum value index was not preserved");
            Throws<InvalidOperationException>(() => CamParameterValues.Choices(choices, new List<string> { "Off" }));
            enumName = "";
            failValue = true; type = CamParameterType.FeedRate; row = access.Read(id);
            Check(row["metadataErrors"]["value"] != null && (string)row["feedRateValue"]["unitType"] == "Velocity" && (string)row["displayName"] == "절삭 속도", "A failed generic value must not hide composite/name metadata");
            failValue = false;
            foreach (var composite in new[] { CamParameterType.FeedRate, CamParameterType.SpindleRate, CamParameterType.Bound, CamParameterType.Tool, CamParameterType.Geometry, CamParameterType.Element, CamParameterType.AxisPosition, CamParameterType.Untyped, CamParameterType.Unclassified }) {
                type = composite; stored = new SmartInteger(1); row = access.Read(id);
                Check((bool)row["editSupported"] == CamParameterValues.Composite(composite.ToString()), "Composite capability does not match its native adapter: " + composite);
                if (composite == CamParameterType.FeedRate) Check((string)row["feedRateValue"]["unitType"] == "Velocity", "FeedRate must read its dedicated typed value");
                if (composite == CamParameterType.SpindleRate) Check((string)row["spindleRateValue"]["unitType"] == "AngularVelocity", "SpindleRate must read its dedicated typed value");
                if (composite == CamParameterType.Bound) Check((double)row["boundValue"]["realValueSI"] == .025 && row["boundElement"].Type == JTokenType.Null, "Bound must read value and element separately");
            }
            foreach (var composite in new[] { CamParameterType.Bound, CamParameterType.FeedRate, CamParameterType.SpindleRate }) {
                type = composite; stored = new SmartInteger(0); enumName = "NativeModes";
                var component = (JObject)access.Read(id)[CamParameterValues.Component(type.ToString())];
                request = new JObject { ["valueType"] = type.ToString(), ["integerValue"] = 2, ["realValueSI"] = .0123, ["unitType"] = component["unitType"].DeepClone() };
                var result = access.Set(id, request);
                Check((bool)result["readBackVerified"] && (int)result["integerValue"] == 2 && (double)result[CamParameterValues.Component(type.ToString())]["realValueSI"] == .0123, "Composite mode/value were not both read back: " + type);
                request["integerValue"] = 1; Throws<ArgumentException>(() => access.Set(id, request)); request["integerValue"] = 2;
                request["unitType"] = "Mass"; Throws<ArgumentException>(() => access.Set(id, request)); request["unitType"] = component["unitType"].DeepClone();
                request["realValueSI"] = .9; refuseChange = true; Throws<InvalidOperationException>(() => access.Set(id, request)); refuseChange = false;
                readOnly = true; Throws<ArgumentException>(() => access.Set(id, request)); readOnly = false;
            }
            enumName = "";
            CamNativePickers();
            CamNativeUnits();
            foreach (var scalar in new[] { CamParameterType.Boolean, CamParameterType.Text }) {
                type = scalar; stored = scalar == CamParameterType.Boolean ? (SmartObject)new SmartBoolean(true) : new SmartText("M8");
                request = scalar == CamParameterType.Boolean ? new JObject { ["valueType"] = "Boolean", ["booleanValue"] = false } : new JObject { ["valueType"] = "Text", ["textValue"] = "M9" };
                Check((bool)access.Set(id, request)["readBackVerified"], "Scalar CAM readback failed: " + scalar);
            }
            all = new List<ParameterId> { new ParameterId(operation, "LeadRadius@Lead|LeadIn"), new ParameterId(operation, "LeadRadius@Lead|LeadOut") };
            Throws<ArgumentException>(() => access.Resolve(operation, "LeadRadius"));
            Check(access.Resolve(operation, "LeadRadius@Lead|LeadOut").Name == "LeadRadius@Lead|LeadOut", "Exact CAM category resolution changed");
            all.Add(all[1]); Throws<ArgumentException>(() => access.Resolve(operation, all[1].Name));
            type = CamParameterType.Real; stored = new SmartReal(UnitType.Length, .025);
            all = Enumerable.Range(0, 637).Select(i => new ParameterId(operation, "Parameter" + i + (i % 2 == 0 ? "@CuttingConditions" : "@Strategy"))).ToList();
            var offset = 0; var seen = new HashSet<string>(); var pages = 0;
            do {
                var page = access.Page(operation, new JObject { ["offset"] = offset, ["limit"] = 100 }); pages++;
                Check(page.ToString(Formatting.None).Length < 50000 && (int)page["failed"] == 0, "CAM catalog exceeded model result budget");
                foreach (var item in (JArray)page["items"]) Check(seen.Add((string)item["name"]), "CAM paging duplicated a parameter");
                if (!(bool)page["hasMore"]) break;
                Check((int)page["nextOffset"] > offset, "CAM paging did not advance"); offset = (int)page["nextOffset"];
            } while (pages < 24);
            Check(seen.Count == 637 && pages < 24, "Complete CAM inventory cannot fit the assistant tool loop");
            var filtered = access.Page(operation, new JObject { ["category"] = "CuttingConditions", ["nameContains"] = "Parameter6", ["limit"] = 100 });
            Check((int)filtered["totalOperationParameters"] == 637 && ((JArray)filtered["items"]).All(r => ((JArray)r["categories"]).Any(c => (string)c == "CuttingConditions")), "Native category filtering lost operation total or mixed categories");
            using (var gateway = new AutomationGateway()) {
                var registry = new ToolRegistry(gateway); var tools = registry.List();
                var catalog = tools.Single(t => (string)t["name"] == "topsolid_list_cam_parameters");
                Check((int)catalog["inputSchema"]["properties"]["limit"]["default"] == 100, "CAM inventory default page must be 100");
                var write = new JObject { ["documentId"] = "cam-revision", ["element"] = new JObject { ["documentId"] = "cam-revision", ["id"] = 12788 }, ["name"] = id.Name, ["valueType"] = "Real", ["unitType"] = "Velocity", ["realValueSI"] = 2 };
                Check(Throws<RpcException>(() => registry.Call("topsolid_set_cam_parameter_value", write)).Code == -32010, "CAM setter bypassed confirmation");
            }
        }
        private static void CamNativeUnits()
        {
            var native = new ContractProxy<IUnits>((call, args) => {
                switch (call.MethodName) {
                    case "SearchUnit": return 0;
                    case "GetUnitSymbol": return "°C";
                    case "ConvertFromSI": return (double)args[2] - 273.15;
                    case "ConvertToSI": return (double)args[2] + 273.15;
                    default: throw new NotSupportedException(call.MethodName);
                }
            });
            var units = new CamParameterUnits(native.Interface);
            var row = new JObject { ["unitType"] = "Temperature", ["unitSymbol"] = "°C" };
            var result = units.Read(row); var calls = native.Calls.Count;
            Check((double)result["scale"] == 1 && (double)result["offset"] == -273.15, "Native offset unit conversion was lost");
            result["scale"] = 999;
            Check((double)units.Read(row)["scale"] == 1 && native.Calls.Count == calls, "Native unit cache was mutated or repeated remote reads");
            var invalid = new ContractProxy<IUnits>((call, args) => call.MethodName == "SearchUnit" ? (object)0 : double.NaN);
            Throws<InvalidOperationException>(() => new CamParameterUnits(invalid.Interface).Read(row));
        }
        private static void CamNativePickers()
        {
            var document = new DocumentId("cam-pick-rev"); var face = new ElementItemId(new ElementId(document, 42), new ItemLabel(1, 17, "face-moniker", null));
            var encoded = TopSolid.Automation.CamInterop.CamNativeValueCodec.Encode(face);
            Check(TopSolid.Automation.CamInterop.CamNativeValueCodec.Decode<ElementItemId>(encoded).Equals(face), "Topology codec lost the exact element/item identity");
            foreach (var sample in new (string Kind, SmartObject Value)[] {
                ("Point", new SmartPoint3D(new Point3D(.01, -.02, .03))),
                ("Point", new SmartPoint3D(face.ElementId, face.ItemLabel)),
                ("Direction", new SmartDirection3D(face.ElementId, face.ItemLabel, true)),
                ("Axis", new SmartAxis3D(face.ElementId, face.ItemLabel, true)),
                ("Plane", new SmartPlane3D(face.ElementId, face.ItemLabel, true)),
                ("Frame", new SmartFrame3D(face.ElementId, face.ItemLabel, true)),
                ("Frame", new SmartFrame3D(new SmartPoint3D(new Point3D(.01, .02, .03)), SmartDirection3D.DX, true, SmartDirection3D.DY)) }) {
                var payload = TopSolid.Automation.CamInterop.CamNativeValueCodec.Encode(sample.Value);
                var restored = TopSolid.Automation.CamInterop.CamNativeValueCodec.Smart(sample.Kind, payload);
                Check(JToken.DeepEquals(payload, TopSolid.Automation.CamInterop.CamNativeValueCodec.Encode(restored)), "Native smart codec lost geometry/reference data: " + sample.Kind);
            }
            var user = new ContractProxy<IUser>((call, args) => {
                if (call.MethodName == "AskFace") { args[2] = face; return UserAnswerType.Ok; }
                if (call.MethodName == "AskFaceList") { args[2] = new List<ElementItemId> { face }; return UserAnswerType.Ok; }
                if (call.MethodName == "AskEdge") { args[2] = ElementItemId.Empty; return UserAnswerType.Cancel; }
                if (call.MethodName == "AskPlane3D") { args[3] = null; return UserAnswerType.Previous; }
                throw new NotSupportedException(call.MethodName);
            });
            Check(JToken.DeepEquals(CamParameterSelectionTools.Pick(user.Interface, "Face", false, "Faces")[0], encoded), "Face selection did not use the native picker result");
            Check(CamParameterSelectionTools.Pick(user.Interface, "Face", true, "Faces").Count == 1, "Face list picker lost its native items");
            Check(CamParameterSelectionTools.Pick(user.Interface, "Edge", false, "Edge") == null && CamParameterSelectionTools.Pick(user.Interface, "Plane", false, "Plane") == null, "Cancellation became a geometry change");
            var calls = user.Calls.Count; Throws<ArgumentException>(() => CamParameterSelectionTools.Pick(user.Interface, "Direction", true, "Directions"));
            Check(user.Calls.Count == calls, "Unsupported selection cardinality opened a native command");
        }
    }
}
