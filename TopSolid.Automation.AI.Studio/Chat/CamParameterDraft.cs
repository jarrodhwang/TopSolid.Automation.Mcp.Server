using System.Globalization;
using Newtonsoft.Json.Linq;

namespace TopSolid.Automation.AI.Studio.Chat;

/// <summary>Typed local editors from native parameter metadata. All real writes are SI.</summary>
internal sealed class CamParameterDraft
{
    internal JObject Receipt { get; }
    internal JObject Row => (JObject)Receipt["value"]!;
    internal string Name => (string?)Row["displayName"] ?? (string)Row["name"]!;
    internal string Type => (string)Row["valueType"]!;
    internal string Current => CamParameterPresentation.Value(Row);
    internal static bool Composite(string? type) => type is "Bound" or "FeedRate" or "SpindleRate";
    internal static string Component(string type) => type == "Bound" ? "boundValue" : type == "FeedRate" ? "feedRateValue" : "spindleRateValue";
    internal bool IsComposite => Composite(Type);
    internal bool IsSelection => (bool?)Row["nativeEditSupported"] == true && Row["selectionKind"]?.Type == JTokenType.String;
    internal JObject Numeric => IsComposite ? Row[Component(Type)] as JObject ?? new() : Row;
    internal bool CanValue => IsComposite ? (bool?)Row["editableValue"] == true : Type == "Real";
    internal bool CanMode => IsComposite && (bool?)Row["editableMode"] == true;
    internal string WriteTool => IsSelection ? "topsolid_set_cam_parameter_selection" : CamParameterEditRequest.WriteTool;
    internal JArray? Options => Row["allowedValues"] as JArray;
    internal string Field => IsSelection ? "selectionId" : IsComposite ? "realValueSI" : Type switch { "Boolean" => "booleanValue", "Integer" => "integerValue", "Real" => "realValueSI", "Text" => "textValue", _ => throw new ArgumentException("Unsupported CAM parameter.") };
    internal double Scale => CamParameterPresentation.Unit(Numeric).Scale;
    internal string Unit => CanValue ? CamParameterPresentation.Unit(Numeric).Symbol : "";
    internal JToken Initial => IsSelection ? Row["selectionFingerprint"]!.DeepClone() : IsComposite ? new JObject { ["integerValue"] = Row["integerValue"]?.DeepClone(), ["numeric"] = Numeric.DeepClone() } : Row[Field]?.DeepClone() ?? throw new ArgumentException("Missing native parameter value.");
    internal string InitialText => CanValue ? CamParameterPresentation.ToDisplay(Numeric, (double)Numeric["realValueSI"]!).ToString("G15", CultureInfo.CurrentCulture) : IsComposite || IsSelection ? "" : Initial.ToString();

    internal CamParameterDraft(JObject receipt)
    {
        Receipt = (JObject)receipt.DeepClone();
        if (Receipt["value"] is not JObject row || (bool?)row["editSupported"] != true || (bool?)row["readOnly"] != false ||
            row["name"]?.Type != JTokenType.String || row["valueType"]?.Type != JTokenType.String ||
            Receipt["sourceArguments"]?["element"] is not JObject element || element["id"]?.Type != JTokenType.Integer || element["documentId"]?.Type != JTokenType.String)
            throw new ArgumentException("CAM parameter is not editable.");
        _ = Field; if (!IsComposite && !IsSelection) ValidateValue(Initial);
        if (IsSelection && Row["selectionFingerprint"]?.Type != JTokenType.String) throw new ArgumentException("Missing native selection identity.");
        if (IsComposite && !CanMode && !CanValue) throw new ArgumentException("No editable composite components.");
        if (Type == "Real" && row["unitType"]?.Type != JTokenType.String) throw new ArgumentException("Missing native units.");
    }

    internal JObject Arguments(string text, JToken? option)
    {
        if (IsSelection) return Target();
        if (IsComposite) {
            var args = Target(); args["valueType"] = Type;
            if (CanMode) { if (option == null || Options?.OfType<JObject>().Any(o => JToken.DeepEquals(o["value"], option)) != true) throw new ArgumentException("Choose a native mode."); args["integerValue"] = option.DeepClone(); }
            if (CanValue) {
                var numeric = CamParameterPresentation.ToSI(Numeric, ParseReal(text));
                // A mode switch may change units. Do not rewrite an unchanged component using the previous mode's units.
                if (!CanMode || JToken.DeepEquals(option, Row["integerValue"]) || !Close(numeric, (double)Numeric["realValueSI"]!)) { args["realValueSI"] = numeric; args["unitType"] = Numeric["unitType"]!.DeepClone(); }
            }
            ValidateArguments(args); return args;
        }
        JToken value;
        if (Options is { Count: > 0 } options)
        {
            if (option == null || !options.OfType<JObject>().Any(o => JToken.DeepEquals(o["value"], option))) throw new ArgumentException("Choose a native value.");
            value = option.DeepClone();
        }
        else if (Type == "Boolean") throw new ArgumentException("Missing boolean choices.");
        else if (Type == "Integer")
        {
            if (!int.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var number)) throw new ArgumentException("Enter an integer.");
            value = new JValue(number);
        }
        else if (Type == "Real")
        {
            value = new JValue(CamParameterPresentation.ToSI(Numeric, ParseReal(text)));
        }
        else { if (text.Length > 4000) throw new ArgumentException("Text is too long."); value = new JValue(text); }
        ValidateValue(value);
        var element = (JObject)Receipt["sourceArguments"]!["element"]!;
        var arguments = new JObject { ["documentId"] = element["documentId"]!.DeepClone(), ["element"] = element.DeepClone(),
            ["name"] = Row["name"]!.DeepClone(), ["valueType"] = Type, [Field] = value };
        if (Type == "Real") arguments["unitType"] = Row["unitType"]!.DeepClone();
        return arguments;
    }

    internal void ValidateValue(JToken? value)
    {
        var valid = Type switch
        {
            "Boolean" => value?.Type == JTokenType.Boolean,
            "Integer" => value?.Type == JTokenType.Integer && (long)value >= int.MinValue && (long)value <= int.MaxValue,
            "Real" => value?.Type is JTokenType.Integer or JTokenType.Float && double.IsFinite((double)value),
            "Text" => value?.Type == JTokenType.String && (string?)value is { Length: <= 4000 },
            _ => false
        };
        if (!valid || Options is { Count: > 0 } options && !options.OfType<JObject>().Any(o => JToken.DeepEquals(o["value"], value)))
            throw new ArgumentException("Invalid native parameter value.");
    }

    private JObject Target() => new() { ["documentId"] = Receipt["sourceArguments"]!["element"]!["documentId"]!.DeepClone(), ["element"] = Receipt["sourceArguments"]!["element"]!.DeepClone(), ["name"] = Row["name"]!.DeepClone() };
    internal JObject SelectionArguments(JObject? selection)
    {
        var args = Target();
        if (selection == null) return args;
        if (!IsSelection || (string?)selection["status"] != "selected" || !JToken.DeepEquals(selection["element"], args["element"]) || !JToken.DeepEquals(selection["name"], args["name"]) ||
            !Guid.TryParse((string?)selection["selectionId"], out _) || (string?)selection["kind"] != (string?)Row["selectionKind"])
            throw new ArgumentException("The selection does not belong to this parameter.");
        args["selectionId"] = selection["selectionId"]!.DeepClone(); return args;
    }
    internal void ValidateArguments(JObject change)
    {
        var allowed = new HashSet<string>(["documentId", "element", "name", "valueType", "unitType", Field]);
        if (IsComposite) allowed.Add("integerValue");
        if (change.Properties().Any(p => !allowed.Contains(p.Name)) || !JToken.DeepEquals(change["documentId"], change["element"]?["documentId"]) ||
            !JToken.DeepEquals(change["element"], Receipt["sourceArguments"]!["element"]) || !JToken.DeepEquals(change["name"], Row["name"])) throw new ArgumentException("Invalid local CAM edit.");
        if (IsSelection) { if (!Guid.TryParse((string?)change["selectionId"], out _) || change["valueType"] != null || change["unitType"] != null) throw new ArgumentException("Invalid native selection."); return; }
        if ((string?)change["valueType"] != Type) throw new ArgumentException("CAM type changed.");
        if (IsComposite) {
            if (change["integerValue"] == null && change["realValueSI"] == null) throw new ArgumentException("No composite component.");
            if (change["integerValue"] != null && (!CanMode || Options?.OfType<JObject>().Any(o => JToken.DeepEquals(o["value"], change["integerValue"])) != true)) throw new ArgumentException("Invalid native mode.");
            if (change["realValueSI"] != null && (!CanValue || change["realValueSI"]!.Type is not (JTokenType.Float or JTokenType.Integer) || !double.IsFinite((double)change["realValueSI"]!))) throw new ArgumentException("Invalid numeric component.");
        } else ValidateValue(change[Field]);
        if (!JToken.DeepEquals(change["unitType"], change["realValueSI"] != null ? Numeric["unitType"] : null)) throw new ArgumentException("CAM unit changed.");
    }
    internal bool Changed(JObject arguments) => IsSelection ? arguments["selectionId"] != null : IsComposite
        ? arguments["integerValue"] != null && !JToken.DeepEquals(arguments["integerValue"], Row["integerValue"]) || arguments["realValueSI"] != null && !Close((double)arguments["realValueSI"]!, (double)Numeric["realValueSI"]!)
        : Type == "Real" ? !Close((double)arguments[Field]!, (double)Initial) : !JToken.DeepEquals(arguments[Field], Initial);
    private static bool Close(double left, double right) => Math.Abs(left - right) <= Math.Max(1e-12, Math.Abs(right) * 1e-12);
    private static double ParseReal(string text)
    {
        var styles = NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint | NumberStyles.AllowExponent;
        if ((!double.TryParse(text.Trim(), styles, CultureInfo.CurrentCulture, out var number) && !double.TryParse(text.Trim(), styles, CultureInfo.InvariantCulture, out number)) || !double.IsFinite(number)) throw new ArgumentException("Enter a finite number.");
        return number;
    }
}
