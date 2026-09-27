using Newtonsoft.Json.Linq;
using TopSolid.Automation.AI.Studio.Chat;
using TopSolid.Automation.AI.Studio.Mcp;
using TopSolid.Automation.Mcp.Contracts;

namespace TopSolid.Automation.Tests;

internal static class CamParameterEditingTests
{
    internal static JObject Composite(string type = "FeedRate", string unit = "Velocity")
    {
        var receipt = CamWorkflowImprovementTests.Receipt("Feed@CuttingConditions", type);
        receipt["value"] = new JObject { ["name"] = "Feed@CuttingConditions", ["displayName"] = "Feed", ["valueType"] = type, ["readOnly"] = false, ["editSupported"] = true,
            ["editableMode"] = true, ["editableValue"] = true, ["integerValue"] = 0,
            ["allowedValues"] = new JArray(new JObject { ["value"] = 0, ["label"] = "Manual" }, new JObject { ["value"] = 3, ["label"] = "Automatic" }),
            [CamParameterDraft.Component(type)] = new JObject { ["realValueSI"] = .002, ["unitType"] = unit } };
        return receipt;
    }
    internal static async Task Run()
    {
        foreach (var (type, unit, input, expected) in new[] { ("Bound", "Length", "3", .003), ("FeedRate", "Velocity", "180", .003), ("SpindleRate", "AngularVelocity", "60", 2 * Math.PI) })
        {
            var draft = new CamParameterDraft(Composite(type, unit));
            Check.True(!draft.Changed(draft.Arguments(draft.InitialText, new JValue(0))), "Untouched composite became a write");
            var args = draft.Arguments(input, new JValue(0)); draft.ValidateArguments(args);
            Check.True(Math.Abs((double)args["realValueSI"]! - expected) < 1e-12, "Composite display units were not converted to SI");
            var modeOnly = draft.Arguments(draft.InitialText, new JValue(3));
            Check.True(modeOnly["realValueSI"] == null && modeOnly["unitType"] == null && draft.Changed(modeOnly), "Mode switch overwrote the component with old units");
            Check.Throws<ArgumentException>(() => draft.Arguments(input, new JValue(1)));
            Check.Throws<ArgumentException>(() => draft.Arguments("NaN", new JValue(0)));
            var invalid = (JObject)args.DeepClone(); invalid["unitType"] = "Mass"; Check.Throws<ArgumentException>(() => draft.ValidateArguments(invalid));
            invalid = (JObject)args.DeepClone(); invalid["booleanValue"] = true; Check.Throws<ArgumentException>(() => draft.ValidateArguments(invalid));
            Check.True(!CamOperationDetails.Value(draft.Row).Contains('{'), "Composite display leaked JSON");
        }
        var structured = new JObject { ["valueType"] = "Geometry", ["displayValue"] = "{\"name\":\"Setup frame\",\"documentId\":\"internal-revision\",\"id\":42}" };
        Check.Equal("Setup frame", CamOperationDetails.Value(structured), "A structured native display was shown as JSON");
        structured["displayValue"] = "{\"documentId\":\"internal-revision\",\"id\":42}";
        Check.True(!CamOperationDetails.Value(structured).Contains("internal-revision"), "Identity-only data appeared in User Mode");
        structured["valueType"] = "Text"; structured["textValue"] = "{user authored text}";
        Check.Equal("{user authored text}", CamOperationDetails.Value(structured), "Literal text was mistaken for serialization");
        var referencedBound = (JObject)Composite("Bound", "Length")["value"]!;
        referencedBound.Remove("boundValue"); referencedBound["boundElement"] = new JObject { ["name"] = "Stock 1", ["element"] = new JObject { ["id"] = 42 } };
        Check.True(CamOperationDetails.Value(referencedBound).Contains("Stock 1"), "Bound reference name disappeared behind its mode");
        var native = NativeReceipt(); var selection = Selection(); var selectionDraft = new CamParameterDraft(native);
        var temperature = CamWorkflowImprovementTests.Receipt("Temperature", "Real");
        temperature["value"]!["realValueSI"] = 298.15; temperature["value"]!["unitType"] = "Temperature";
        temperature["value"]!["displayUnit"] = new JObject { ["symbol"] = "°C", ["scale"] = 1, ["offset"] = -273.15 };
        var thermalDraft = new CamParameterDraft(temperature);
        Check.True(Math.Abs(double.Parse(thermalDraft.InitialText) - 25) < 1e-10 && thermalDraft.Unit == "°C", "Native affine display conversion was ignored");
        Check.True(Math.Abs((double)thermalDraft.Arguments("30", null)["realValueSI"]! - 303.15) < 1e-10, "Display-unit offset corrupted SI submission");
        Check.True(!selectionDraft.Changed(selectionDraft.SelectionArguments(null)), "Opening the picker staged a change");
        var selected = selectionDraft.SelectionArguments(selection); selectionDraft.ValidateArguments(selected);
        Check.True(selectionDraft.Changed(selected) && selected["valueType"] == null, "Selection did not use its dedicated write contract");
        var wrong = (JObject)selection.DeepClone(); wrong["element"]!["id"] = 99;
        Check.Throws<ArgumentException>(() => selectionDraft.SelectionArguments(wrong));
        foreach (var approve in new[] { false, true })
        foreach (var verified in new[] { false, true })
        {
            var client = new Client(native, verified);
            var result = await CamParameterEditRequest.RunSelected("Edit geometry", [native], client, (_, _) => Task.FromResult<IReadOnlyList<JObject>?>([selected]),
                (_, _) => Task.FromResult(approve), _ => { }, default);
            Check.Equal(approve ? 1 : 0, client.Writes, "Declined native geometry edit reached the setter");
            if (approve) Check.Equal("topsolid_set_cam_parameter_selection", client.Tool, "Native geometry used the scalar setter");
            Check.True(result.Last().Content.Contains(approve && verified ? "1" : "0"), "Unverified native result was counted as an applied parameter");
        }
        var exposure = new ToolExposure(new Client(native, true).Tools.ToArray());
        Check.True(!exposure.Catalog.Contains("topsolid_pick_cam_parameter_value") && !exposure.Catalog.Contains("topsolid_set_cam_parameter_selection"), "The model gained unsolicited native picker authority");
    }
    private static JObject NativeReceipt()
    {
        var receipt = CamWorkflowImprovementTests.Receipt("BladeFaces@Geometry", "Element");
        var row = (JObject)receipt["value"]!; row["nativeEditSupported"] = true; row["selectionKind"] = "Face"; row["selectionFingerprint"] = "snapshot"; row["selectionMultiple"] = true;
        return receipt;
    }
    private static JObject Selection() => new() { ["status"] = "selected", ["selectionId"] = Guid.NewGuid().ToString("D"), ["kind"] = "Face", ["count"] = 2,
        ["element"] = JObject.Parse("{documentId:'cam-rev',id:12}"), ["name"] = "BladeFaces@Geometry" };
    private sealed class Client(JObject row, bool verified) : IConfirmableMcpClient
    {
        public bool IsConnected => true;
        public int Writes; public string? Tool;
        public IReadOnlyList<McpToolDefinition> Tools { get; } = [
            new() { Name = CamParameterEditRequest.ReadTool, Annotations = new JObject { ["readOnlyHint"] = true } },
            new() { Name = CamParameterEditRequest.WriteTool, Annotations = new JObject { ["readOnlyHint"] = false } },
            new() { Name = "topsolid_pick_cam_parameter_value", Annotations = new JObject { ["readOnlyHint"] = true } },
            new() { Name = "topsolid_set_cam_parameter_selection", Annotations = new JObject { ["readOnlyHint"] = false } } ];
        public Task<McpToolResult> CallToolAsync(string name, JObject args, CancellationToken token) => Task.FromResult(new McpToolResult { StructuredContent = (JObject)row["value"]!.DeepClone() });
        public Task<JObject> PrepareToolAsync(string name, JObject args, CancellationToken token) => Task.FromResult(new JObject { ["toolName"] = name, ["arguments"] = args.DeepClone(), ["target"] = new JObject(), ["confirmationToken"] = "review" });
        public Task<McpToolResult> CallConfirmedToolAsync(string name, JObject args, string confirmationToken, CancellationToken token)
        {
            Writes++; Tool = name;
            return Task.FromResult(new McpToolResult { StructuredContent = new JObject { ["readBackVerified"] = verified, ["name"] = args["name"]!.DeepClone(), ["originalDocumentId"] = "cam-rev", ["documentId"] = "cam-rev-next" } });
        }
    }
}
