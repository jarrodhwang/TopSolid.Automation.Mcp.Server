using System.Globalization;
using Newtonsoft.Json.Linq;
using TopSolid.Automation.AI.Studio.Localization;

namespace TopSolid.Automation.AI.Studio.Chat;

internal static class CamParameterPresentation
{
    internal static (double Scale, string Symbol) Unit(JObject row)
    {
        if (NativeUnit(row) is { } native) return ((double)native["scale"]!, (string)native["symbol"]!);
        var unit = (string?)row["unitType"]; var symbol = (string?)row["unitSymbol"];
        return (unit, symbol) switch
        {
            ("Length", "m") => (1, "m"), ("Length", "cm") => (100, "cm"), ("Length", "in") => (1 / .0254, "in"),
            ("Velocity", "m/min") => (60, "m/min"), ("Velocity", "m/s") => (1, "m/s"), ("Velocity", "mm/s") => (1000, "mm/s"),
            ("Angle", "rad") => (1, "rad"),
            ("AngularVelocity", "rad/s") => (1, "rad/s"), ("Factor", "%") => (100, "%"),
            ("Length", _) => (1000, "mm"), ("Angle", _) => (180 / Math.PI, "°"),
            ("Velocity", _) => (60000, "mm/min"), ("AngularVelocity", _) => (60 / (2 * Math.PI), "rpm"),
            ("Area", _) => (1e6, "mm²"), ("Volume", _) => (1e9, "mm³"),
            ("Time", _) => (1, "s"), ("Mass", _) => (1, "kg"),
            ("None" or "Dimensionless" or "Factor" or null, _) => (1, ""),
            _ => (1, "SI · " + unit)
        };
    }
    private static JObject? NativeUnit(JObject row) => row["displayUnit"] is JObject unit && unit["symbol"]?.Type == JTokenType.String &&
        unit["scale"]?.Type is JTokenType.Float or JTokenType.Integer && double.IsFinite((double)unit["scale"]!) && (double)unit["scale"]! > 0 &&
        unit["offset"]?.Type is JTokenType.Float or JTokenType.Integer && double.IsFinite((double)unit["offset"]!) ? unit : null;
    internal static double ToDisplay(JObject row, double value) => value * Unit(row).Scale + ((double?)NativeUnit(row)?["offset"] ?? 0);
    internal static double ToSI(JObject row, double value) => (value - ((double?)NativeUnit(row)?["offset"] ?? 0)) / Unit(row).Scale;
    internal static string Number(JObject row)
    {
        if (row["realValueSI"]?.Type is not (JTokenType.Float or JTokenType.Integer)) return "";
        var unit = Unit(row).Symbol;
        return (ToDisplay(row, (double)row["realValueSI"]!).ToString("G12", CultureInfo.CurrentCulture) + " " + unit).Trim();
    }
    internal static string Value(JObject row)
    {
        var type = (string?)row["valueType"];
        if (CamParameterDraft.Composite(type))
        {
            var mode = Choice(row, row["integerValue"]);
            var numeric = row[CamParameterDraft.Component(type!)] as JObject;
            var reference = row["boundElement"] is JObject bound ? Structured(bound) : "";
            var detail = numeric == null ? "" : Number(numeric);
            if (detail.Length == 0 && reference.Length == 0) detail = NativeText(row);
            return string.Join(" · ", new[] { mode, detail, reference }.Where(s => s.Length > 0).Distinct()) is { Length: > 0 } composite ? composite : NativeText(row);
        }
        if (type == "Boolean" && row["booleanValue"]?.Type == JTokenType.Boolean) return Boolean((bool)row["booleanValue"]!);
        if (type == "Integer" && Choice(row, row["integerValue"]) is { Length: > 0 } choice) return choice;
        if (type == "Real" && Number(row) is { Length: > 0 } real) return real;
        if (type == "Text" && row["textValue"]?.Type == JTokenType.String) return (string)row["textValue"]!;
        return NativeText(row);
    }
    internal static string Boolean(bool value) => StudioStrings.Get(value ? "Cam.True" : "Cam.False");
    internal static string Choice(JObject row, JToken? value) => (string?)(row["allowedValues"] as JArray)?.OfType<JObject>()
        .FirstOrDefault(v => JToken.DeepEquals(v["value"], value))?["label"] ?? "";
    private static string NativeText(JObject row)
    {
        foreach (var key in new[] { "displayValue", "invariantValue" })
            if (row[key]?.Type == JTokenType.String && ((string)row[key]!).Trim() is { Length: > 0 } text)
            {
                if (text.StartsWith('{') || text.StartsWith('['))
                {
                    try { if (Structured(JToken.Parse(text)) is { Length: > 0 } formatted) return formatted; }
                    catch (Newtonsoft.Json.JsonException) { }
                    continue;
                }
                if (text != "?") return text;
            }
        if (row["selectionCount"]?.Type == JTokenType.Integer) return (int)row["selectionCount"]! == 0
            ? StudioStrings.Get("Cam.NotSet") : StudioStrings.Get("Cam.SelectionCount", StudioStrings.Get("Cam.Selection." + (string?)row["selectionKind"]), (int)row["selectionCount"]!);
        foreach (var key in new[] { "integerValue", "booleanValue", "textValue", "value" })
            if (row[key] != null && Structured(row[key]!) is { Length: > 0 } text) return text;
        return row["metadataErrors"] != null || (bool?)row["isError"] == true || (string?)row["valueType"] is "Real" or "Integer" or "Boolean" or "Text" or "Unclassified" or "Untyped" or "AxisPosition" ? StudioStrings.Get("Cam.ValueUnavailable") : StudioStrings.Get("Cam.NotSet");
    }
    private static string Structured(JToken token, int depth = 0)
    {
        if (depth > 4) return "";
        if (token is JValue scalar) return scalar.Type is JTokenType.String or JTokenType.Integer or JTokenType.Float ? scalar.ToString() : scalar.Type == JTokenType.Boolean ? Boolean((bool)scalar) : "";
        if (token is JArray array) return string.Join(" · ", array.Take(16).Select(v => Structured(v, depth + 1)).Where(s => s.Length > 0));
        if (token is not JObject obj) return "";
        foreach (var key in new[] { "displayName", "friendlyName", "label", "name", "displayValue", "Value", "value" })
            if (obj[key] is { } value && Structured(value, depth + 1) is { Length: > 0 } text) return text;
        // Coordinates are useful; raw element/document handles and CLR metadata are not.
        var coordinates = new[] { "X", "Y", "Z" }.Select(axis => obj[axis] ?? obj[axis.ToLowerInvariant()]).ToArray();
        return coordinates.All(v => v?.Type is JTokenType.Float or JTokenType.Integer) ? string.Join(", ", coordinates.Select(v => v!.ToString())) : "";
    }
}
