using System;
using System.Collections.Generic;
using System.Linq;
using System.ServiceModel;
using Newtonsoft.Json.Linq;
using TopSolid.Automation.Mcp.Server.AddIn.Automation;
using TopSolid.Kernel.Automating;
using TopSolid.Cam.NC.Kernel.Automating;
using CamParameters = TopSolid.Cam.NC.Kernel.Automating.IParameters;

namespace TopSolid.Automation.Mcp.Server.AddIn.Tools
{
    // CAM parameters belong to an operation, not the document's IParameters folder.
    // All value/choice/unit information comes from the matched native interface.
    internal sealed class CamParameterValues
    {
        private readonly CamParameters parameters;
        private readonly Func<ElementExId, string> operationName;
        private bool nativeDetails;
        private bool compositeWrites = true;
        private CamParameterUnits units;
        internal CamParameterValues(CamParameters parameters, Func<ElementExId, string> operationName = null) { this.parameters = parameters; this.operationName = operationName ?? CamNames.OperationName; }
        internal static CamParameterValues Native => new CamParameterValues(TopSolidCamHost.Parameters) { nativeDetails = true,
            compositeWrites = TopSolidHost.Application.Version == 720400128, units = new CamParameterUnits(TopSolidHost.Units) };
        internal static bool Composite(string type) => type == "Bound" || type == "FeedRate" || type == "SpindleRate";
        internal static string Component(string type) => type == "Bound" ? "boundValue" : type == "FeedRate" ? "feedRateValue" : "spindleRateValue";
        internal static readonly string[] ReadApi = ApiRefs.Cam("IParameters.GetParameters", "IParameters.GetName", "IParameters.GetFullName", "IParameters.GetLocalizedName", "IParameters.GetCategories", "IParameters.GetType", "IParameters.GetValue", "IParameters.IsReadOnly", "IParameters.ToStringValue", "IParameters.ToInvariantStringValue", "IParameters.GetEnumTypeName", "IParameters.GetParameterEnumValueNames", "IParameters.GetValueBoundValue", "IParameters.GetValueBoundElement", "IParameters.GetValueFeedRateValue", "IParameters.GetValueSpindleRateValue", "ParameterType", "IOperations.GetDescription").Concat(ApiRefs.Kernel("IElements.GetFriendlyName", "IElements.GetName", "IUnits.SearchUnit", "IUnits.GetUnitCount", "IUnits.GetUnitSymbol", "IUnits.ConvertFromSI", "IUnits.ConvertToSI")).ToArray();
        internal static JObject Properties() => new JObject {
            ["element"] = Schema.Element(), ["preparationId"] = Schema.Text("Alternative CAM preparation ID; provide one target only.", 36),
            ["category"] = Schema.Text("Optional exact native category, such as CuttingConditions. Omit to inspect every operation parameter.", 128),
            ["nameContains"] = Schema.Text("Optional case-insensitive match of the native full parameter name; no category filter by default.", 256) };
        internal JObject Page(ElementExId operation, JObject p)
        {
            var all = parameters.GetParameters(operation);
            var category = (string)p["category"]; var search = (string)p["nameContains"];
            var selected = all.Where(id => (string.IsNullOrWhiteSpace(category) || Categories(id.Name).Any(c => string.Equals(c, category, StringComparison.OrdinalIgnoreCase))) &&
                (string.IsNullOrWhiteSpace(search) || id.Name.IndexOf(search, StringComparison.OrdinalIgnoreCase) >= 0)).ToList();
            var page = BatchRead.Page(selected, p, Identify, id => Read(id, true));
            if (nativeDetails) CamParameterBridge.Enrich(operation, (JArray)page["items"]);
            page["operation"] = AutomationValues.Json(operation); page["totalOperationParameters"] = all.Count;
            page["scope"] = "Parameters inside this operation, including cutting conditions, strategy, tool and other categories. Follow nextOffset until hasMore=false; inspect failed rows separately.";
            page["editGuidance"] = "Use editSupported and the returned type/component metadata. Scalar and composite edits use set_cam_parameter_value; native geometry uses the explicit Studio selection workflow. Real values use SI and the exact returned unitType. Enums require a listed allowedValues.value. Literal edits replace current formulas/references. Unknown numeric limits are not inferred.";
            Try(page, "operationName", () => operationName(operation));
            return page;
        }
        internal ParameterId Resolve(ElementExId operation, string exactName)
        {
            var matches = parameters.GetParameters(operation).Where(id => id.Name == exactName).ToList();
            if (matches.Count != 1) throw new ArgumentException("Use one exact parameter name, including categories, returned by list_cam_parameters. Partial, ambiguous and unknown names are rejected.");
            return matches[0];
        }
        private static JObject Identify(ParameterId id) => new JObject { ["parameter"] = AutomationValues.Json(id), ["name"] = id.Name };
        internal static string[] Categories(string name)
        {
            var index = (name ?? "").IndexOf('@');
            return index < 0 ? new string[0] : name.Substring(index + 1).Split(new[] { '|' }, StringSplitOptions.RemoveEmptyEntries);
        }
        private static bool Try(JObject row, string field, Func<JToken> read)
        {
            try { row[field] = read(); return true; }
            catch (TimeoutException) { throw; }
            catch (CommunicationException ex) when (!(ex is FaultException)) { throw; }
            catch (Exception ex) { var errors = row["metadataErrors"] as JObject ?? new JObject(); errors[field] = ex.GetType().Name + ": " + ex.Message; row["metadataErrors"] = errors; return false; }
        }
        internal JObject Read(ParameterId id, bool compact = false)
        {
            var row = Identify(id); SmartObject value = null;
            Try(row, "valueType", () => parameters.GetType(id).ToString());
            var type = (string)row["valueType"] ?? "Unclassified";
            row["valueType"] = type; row["categories"] = new JArray(Categories(id.Name));
            var knowsValue = Try(row, "value", () => { value = parameters.GetValue(id); return AutomationValues.Json(value); }) && value != null;
            if (!knowsValue && type is "Real" or "Integer" or "Boolean" or "Text")
                knowsValue = Try(row, "value", () => { value = parameters.GetNamedValue(id.ElementId, id.Name); return AutomationValues.Json(value); }) && value != null;
            Try(row, "fullName", () => parameters.GetFullName(id));
            Try(row, "simpleName", () => parameters.GetName(id));
            Try(row, "localizedName", () => parameters.GetLocalizedName(id));
            row["displayName"] = !string.IsNullOrWhiteSpace((string)row["localizedName"]) ? row["localizedName"].DeepClone() : row["simpleName"]?.DeepClone() ?? new JValue(id.Name.Split('@')[0]);
            row["friendlyName"] = row["displayName"].DeepClone();
            Try(row, "displayValue", () => parameters.ToStringValue(id));
            Try(row, "invariantValue", () => parameters.ToInvariantStringValue(id));
            var knowsReadOnly = Try(row, "readOnly", () => parameters.IsReadOnly(id));
            DescribeValue(row, value);
            var enumKnown = true;
            if (type == "Integer" || type == "Bound" || type == "FeedRate" || type == "SpindleRate") {
                enumKnown = Try(row, "enumTypeName", () => parameters.GetEnumTypeName(id));
                if (enumKnown && !string.IsNullOrWhiteSpace((string)row["enumTypeName"]))
                    enumKnown = Try(row, "allowedValues", () => {
                        var names = parameters.GetParameterEnumValueNames(id, false); IList<string> labels = names;
                        Try(row, "localizedChoicesAvailable", () => { var translated = parameters.GetParameterEnumValueNames(id, true); if (translated != null && translated.Count == names?.Count) labels = translated; return true; });
                        return Choices(names, labels);
                    });
            }
            if (type == "Boolean") row["allowedValues"] = new JArray(new JObject { ["value"] = false }, new JObject { ["value"] = true });
            if (type == "Bound") {
                Try(row, "boundValue", () => Real(parameters.GetValueBoundValue(id)));
                Try(row, "boundElement", () => CamNames.Named(parameters.GetValueBoundElement(id)));
            }
            if (type == "FeedRate") Try(row, "feedRateValue", () => Real(parameters.GetValueFeedRateValue(id)));
            if (type == "SpindleRate") Try(row, "spindleRateValue", () => Real(parameters.GetValueSpindleRateValue(id)));
            if (units != null) {
                var numeric = Composite(type) ? row[Component(type)] as JObject : type == "Real" ? row : null;
                if (numeric?["realValueSI"]?.Type is JTokenType.Integer or JTokenType.Float) Try(numeric, "displayUnit", () => units.Read(numeric));
            }
            var scalar = type == "Real" || type == "Integer" || type == "Boolean" || type == "Text";
            var unitKnown = type != "Real" || value is SmartReal real && real.UnitType != UnitType.None;
            if (Composite(type)) {
                var numeric = row[Component(type)] as JObject;
                row["editableMode"] = enumKnown && row["allowedValues"] is JArray choices && choices.Count > 0 && row["integerValue"]?.Type == JTokenType.Integer;
                row["editableValue"] = numeric?["realValueSI"]?.Type is JTokenType.Float or JTokenType.Integer && numeric["unitType"]?.Type == JTokenType.String && (string)numeric["unitType"] != "None";
            }
            row["editSupported"] = knowsReadOnly && !(bool)row["readOnly"] &&
                (scalar && knowsValue && unitKnown && enumKnown || compositeWrites && Composite(type) && ((bool?)row["editableMode"] == true || (bool?)row["editableValue"] == true));
            row["editGuidance"] = !scalar ? Composite(type) ? "The composite adapter requires a supported host implementation and readable native mode or value metadata." : "This type requires a compatible native parameter adapter; inspect nativeEditorStatus and nativeEditorReason." :
                !knowsValue || !knowsReadOnly || !enumKnown ? "Required native value/edit metadata could not be read. Refresh this parameter before proposing a change." :
                (bool)row["readOnly"] ? "This parameter is computed or read-only in TopSolid." :
                !unitKnown ? "TopSolid did not return a concrete real unit. Do not guess a unit or propose a change." :
                "Use set_cam_parameter_value with this exact name and valueType. Real values use realValueSI and the returned unitType. Integer enums require a listed allowedValues.value. A literal edit replaces any current formula/reference.";
            if (Composite(type) && (bool)row["editSupported"])
                row["editGuidance"] = "Edit the native mode with integerValue and/or the stored numeric component with realValueSI and its exact unitType. A mode change can change the component unit: apply the mode and refresh before changing units. Each requested component is read back inside the undo transaction.";
            row["rangeConstraints"] = "Numeric minimum/maximum constraints are not exposed by this CAM IParameters interface; no range has been inferred.";
            if (compact) {
                foreach (var key in new[] { "fullName", "simpleName", "localizedName", "friendlyName", "rangeConstraints", "valueConvention" }) row.Remove(key);
                if (scalar || Composite(type)) row.Remove("value");
                if ((bool)row["editSupported"]) row.Remove("editGuidance");
                foreach (var key in new[] { "formula", "source", "unitSymbol" }) if (row[key]?.Type == JTokenType.Null) row.Remove(key);
            }
            if (nativeDetails && !compact) CamParameterBridge.Enrich(id.ElementId, new JArray(row));
            return row;
        }
        internal static JObject Real(SmartReal value)
        {
            var row = new JObject(); DescribeValue(row, value); row["value"] = AutomationValues.Json(value); return row;
        }
        private static void DescribeValue(JObject row, SmartObject value)
        {
            if (value is SmartReal real) {
                row["smartType"] = real.Type.ToString(); row["unitType"] = real.UnitType.ToString(); row["unitSymbol"] = real.UnitSymbol;
                row["realValueSI"] = real.Value; row["valueConvention"] = "SI; unitSymbol describes native display units, not the numeric realValueSI. Copy unitType exactly; do not infer it from the parameter name.";
                row["formula"] = real.Formula; row["source"] = AutomationValues.Json(real.ElementId); row["tolerance"] = real.Tolerance;
            }
            else if (value is SmartInteger integer) { row["smartType"] = integer.Type.ToString(); row["integerValue"] = integer.Value; row["formula"] = integer.Formula; row["source"] = AutomationValues.Json(integer.ElementId); }
            else if (value is SmartBoolean boolean) { row["smartType"] = boolean.Type.ToString(); row["booleanValue"] = boolean.Value; row["formula"] = boolean.Formula; row["source"] = AutomationValues.Json(boolean.ElementId); }
            else if (value is SmartText text) { row["smartType"] = text.Type.ToString(); row["textValue"] = text.Value; row["formula"] = text.Formula; row["source"] = AutomationValues.Json(text.ElementId); }
        }
        internal static JArray Choices(IList<string> names, IList<string> labels)
        {
            if (names == null || labels == null || names.Count != labels.Count) throw new InvalidOperationException("Native enumeration names and labels do not align.");
            var choices = new JArray();
            // Native API returns sparse index-addressed arrays. Never renumber after exclusions.
            for (var index = 0; index < names.Count; index++)
                if (!string.IsNullOrWhiteSpace(names[index]) && names[index].Any(c => c != '_'))
                    choices.Add(new JObject { ["value"] = index, ["name"] = names[index], ["label"] = string.IsNullOrWhiteSpace(labels[index]) ? names[index] : labels[index] });
            return choices;
        }
        internal SmartObject Preflight(ParameterId id, JObject requested, out JObject current)
        {
            current = Read(id);
            return Build(current, requested);
        }
        internal static SmartObject Build(JObject current, JObject requested)
        {
            ScalarInput.ValidateValue(requested);
            if ((string)current["valueType"] != (string)requested["valueType"]) throw new ArgumentException("CAM parameter type changed or does not match valueType. Refresh the parameter.");
            if ((bool?)current["editSupported"] != true) throw new ArgumentException((string)current["editGuidance"] ?? "This CAM parameter cannot be edited.");
            switch ((string)requested["valueType"]) {
                case "Real":
                    if (!Enum.TryParse((string)current["unitType"], out UnitType unit) || unit == UnitType.None || (string)current["unitType"] != (string)requested["unitType"])
                        throw new ArgumentException("The live CAM unitType is " + (string)current["unitType"] + "; the proposal supplied " + (string)requested["unitType"] + ". Copy the live unitType and convert the requested value to SI before approval.");
                    var real = (double)requested["realValueSI"];
                    if (double.IsNaN(real) || double.IsInfinity(real)) throw new ArgumentException("CAM real values must be finite.");
                    return new SmartReal(unit, real) { UnitSymbol = (string)current["unitSymbol"], Tolerance = (string)current["tolerance"] };
                case "Integer":
                    var integer = (int)requested["integerValue"];
                    if (!string.IsNullOrWhiteSpace((string)current["enumTypeName"]) && !(current["allowedValues"] as JArray ?? new JArray()).Any(v => (int)v["value"] == integer))
                        throw new ArgumentException("The integer value is not one of this operation parameter's native allowedValues. Refresh the available choices.");
                    return new SmartInteger(integer);
                case "Boolean": return new SmartBoolean((bool)requested["booleanValue"]);
                case "Text": return new SmartText((string)requested["textValue"]);
                default: throw new ArgumentException("Only scalar Real, Integer, Boolean and Text CAM parameters have a documented setter.");
            }
        }
        internal JObject Set(ParameterId id, JObject requested)
        {
            if (Composite((string)requested["valueType"])) return SetComposite(id, requested);
            var value = Preflight(id, requested, out var before);
            var changed = parameters.SetValue(id, value);
            var after = Read(id); Verify(after, requested);
            after["changed"] = changed; after["beforeDisplayValue"] = before["displayValue"]?.DeepClone(); after["readBackVerified"] = true;
            return after;
        }
        internal static void ValidateInput(JObject requested)
        {
            MutationReferences.Validate(requested);
            ValidateValueInput(requested);
        }
        private static void ValidateValueInput(JObject requested)
        {
            if (!Composite((string)requested["valueType"])) { ScalarInput.ValidateValue(requested); return; }
            if (requested["booleanValue"] != null || requested["textValue"] != null || requested["integerValue"] == null && requested["realValueSI"] == null ||
                (requested["realValueSI"] != null) != (requested["unitType"] != null))
                throw new ArgumentException("A composite CAM edit requires a mode integer and/or a real component with its exact unitType.");
        }
        internal JObject Preview(ParameterId id, JObject requested)
        {
            var current = Read(id);
            if (Composite((string)requested["valueType"])) ValidateComposite(current, requested);
            else Build(current, requested);
            return current;
        }
        private static void ValidateComposite(JObject current, JObject requested)
        {
            ValidateValueInput(requested);
            if ((string)current["valueType"] != (string)requested["valueType"] || (bool?)current["editSupported"] != true || (bool?)current["readOnly"] != false)
                throw new ArgumentException("The CAM parameter type or editability changed. Refresh the parameter.");
            if (requested["integerValue"] != null && ((bool?)current["editableMode"] != true ||
                !(current["allowedValues"] as JArray ?? new JArray()).Any(v => JToken.DeepEquals(v["value"], requested["integerValue"]))))
                throw new ArgumentException("Choose an available native composite mode.");
            if (requested["realValueSI"] != null) {
                var component = (JObject)current[Component((string)current["valueType"])];
                if ((bool?)current["editableValue"] != true || (string)component?["unitType"] != (string)requested["unitType"] ||
                    requested["realValueSI"].Type is not (JTokenType.Float or JTokenType.Integer) ||
                    double.IsNaN((double)requested["realValueSI"]) || double.IsInfinity((double)requested["realValueSI"]))
                    throw new ArgumentException("The composite numeric value requires its live unit and a finite value.");
            }
        }
        private JObject SetComposite(ParameterId id, JObject requested)
        {
            var before = Preview(id, requested); var changed = false;
            // Installed 7.20 implements these overloads although the public SetValue remarks
            // still describe only scalar types. Native rejection/readback mismatch rolls back.
            if (requested["integerValue"] != null) changed |= parameters.SetValue(id, new SmartInteger((int)requested["integerValue"]));
            if (requested["realValueSI"] != null) {
                var live = Read(id); ValidateComposite(live, requested);
                var numeric = (JObject)live[Component((string)requested["valueType"])];
                changed |= parameters.SetValue(id, new SmartReal(ParameterValueInput.Unit(requested), (double)requested["realValueSI"]) {
                    UnitSymbol = (string)numeric["unitSymbol"], Tolerance = (string)numeric["tolerance"] });
            }
            var after = Read(id);
            var component = after[Component((string)requested["valueType"])] as JObject;
            if ((string)after["valueType"] != (string)requested["valueType"] ||
                requested["integerValue"] != null && !JToken.DeepEquals(after["integerValue"], requested["integerValue"]) ||
                requested["realValueSI"] != null && (component?["realValueSI"]?.Type is not (JTokenType.Float or JTokenType.Integer) ||
                (string)component["unitType"] != (string)requested["unitType"] || !ParameterValueInput.Close((double)component["realValueSI"], (double)requested["realValueSI"])))
                throw new InvalidOperationException("CAM composite readback differs from the requested value. Rolling back this modification.");
            after["changed"] = changed; after["beforeDisplayValue"] = before["displayValue"]?.DeepClone(); after["readBackVerified"] = true;
            return after;
        }
        internal static void Verify(JObject actual, JObject expected)
        {
            var kind = (string)expected["valueType"]; var key = kind == "Real" ? "realValueSI" : kind == "Integer" ? "integerValue" : kind == "Boolean" ? "booleanValue" : "textValue";
            var matches = kind == "Real" ? actual[key]?.Type != JTokenType.Null && actual[key] != null && (string)actual["unitType"] == (string)expected["unitType"] && ParameterValueInput.Close((double)actual[key], (double)expected[key]) : JToken.DeepEquals(actual[key], expected[key]);
            if ((string)actual["valueType"] != kind || (string)actual["smartType"] != "Basic" || !matches)
                throw new InvalidOperationException("The CAM parameter readback differs from the requested literal value or retained a formula/reference. Rolling back this modification.");
        }
    }
}
