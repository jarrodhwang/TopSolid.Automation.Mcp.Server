using System;
using System.Linq;
using Newtonsoft.Json.Linq;
using TopSolid.Automation.Mcp.Server.AddIn.Automation;
using TopSolid.Kernel.Automating;
using TopSolid.Cam.NC.Kernel.Automating;

namespace TopSolid.Automation.Mcp.Server.AddIn.Tools
{
    internal static class CamActionTools
    {
        public static void Register(AutomationGateway a, Action<ToolDefinition> register)
        {
            var refreshTarget = DocumentActionTools.Target(); refreshTarget["element"] = Schema.Element();
            register(new ToolDefinition("topsolid_refresh_cam_operation", "Refresh/recalculate one existing CAM operation inside TopSolid after explicit confirmation. This calls IOperations.RefreshOperations with the same operation as start and end. It does not generate or export NC code, start a machine, or assert collision safety.", refreshTarget,
                p => a.Modify(p, "refresh CAM operation", "cam", (doc, current) =>
                {
                    var id = a.Element(current); var extended = new ElementExId(id);
                    if (!TopSolidCamHost.Operations.IsOperation(extended)) throw new ArgumentException("Select an existing CAM operation.");
                    TopSolidCamHost.Operations.RefreshOperations(extended, extended);
                    AutomationGateway.RequireValid(id, "CAM operation");
                    var updated = TopSolidCamHost.Operations.IsUpToDate(extended);
                    if (!updated) throw new InvalidOperationException("The CAM operation did not become up to date after RefreshOperations.");
                    return new JObject { ["operation"] = AutomationValues.Json(id), ["refreshMethod"] = "RefreshOperations", ["upToDate"] = updated, ["ncGenerated"] = false, ["collisionSafetyVerified"] = false };
                }, EditStage.Machining), "Cam/Operation", new[] { "documentId", "element" }, false,
                ApiRefs.Cam("IOperations.RefreshOperations", "IOperations.IsOperation", "IOperations.IsUpToDate"), MutationReferences.Validate, p => a.PreviewDocument(p, "cam"),
                "Refresh/recalculate the selected existing CAM operation with the same start and end operation. This may take time. No NC output or machine execution. Does not save."));
            var target = DocumentActionTools.Target(); target["element"] = Schema.Element();
            register(new ToolDefinition("topsolid_execute_cam_operation", "Execute only one existing CAM operation inside TopSolid after explicit confirmation. Does not generate or export NC code, start a machine, or assert collision safety.", target,
                p => a.Modify(p, "calculate CAM operation", "cam", (doc, current) =>
                {
                    var id = a.Element(current); var extended = new ElementExId(id);
                    if (!TopSolidCamHost.Operations.IsOperation(extended)) throw new ArgumentException("Select an existing CAM operation.");
                    TopSolidCamHost.Operations.Execute(id);
                    AutomationGateway.RequireValid(id, "CAM operation");
                    var updated = TopSolidCamHost.Operations.IsUpToDate(extended);
                    if (!updated) throw new InvalidOperationException("The CAM operation did not become up to date.");
                    return new JObject { ["operation"] = AutomationValues.Json(id), ["upToDate"] = updated, ["ncGenerated"] = false, ["collisionSafetyVerified"] = false };
                }, EditStage.Machining), "Cam/Operation", new[] { "documentId", "element" }, false,
                ApiRefs.Cam("IOperations.Execute", "IOperations.IsOperation", "IOperations.IsUpToDate"), MutationReferences.Validate, p => a.PreviewDocument(p, "cam"),
                "Execute only the selected existing CAM operation and update the document. This may take time. No NC output or machine execution. Does not save."));
            var parameters = DocumentActionTools.Target(); parameters["element"] = Schema.Element(); parameters["name"] = Schema.Text("Exact parameter ID Name returned by list_cam_parameters, including its categories.", 512); parameters.Merge(ScalarInput.Properties());
            parameters["textValue"] = Schema.TextValue("New CAM text value; an empty string clears the value.", 4096);
            parameters["valueType"] = Schema.Choice("Exact native CAM type.", "Real", "Integer", "Boolean", "Text", "Bound", "FeedRate", "SpindleRate");
            register(new ToolDefinition("topsolid_set_cam_parameter_value", "Change one parameter inside an existing CAM operation. Inspect its exact name, type, units, editability and enum choices first. Bound/FeedRate/SpindleRate accept an integer mode and/or a real numeric component with its returned unit. Real values use SI. All requested components are verified by native readback in one undoable transaction. Requires confirmation.", parameters,
                p => a.Modify(p, "set CAM parameter", "cam", (doc, current) =>
                {
                    var operation = a.CamElement(current); var access = CamParameterValues.Native;
                    var parameter = access.Resolve(operation, (string)current["name"]);
                    var result = access.Set(parameter, current);
                    AutomationGateway.RequireValid(a.Element(current), "CAM parameter owner");
                    result["operationName"] = CamNames.OperationName(operation); result["ncGenerated"] = false; result["recalculationMayBeRequired"] = true;
                    return result;
                }, EditStage.Machining), "Cam/Operation", new[] { "documentId", "element", "name", "valueType" }, false,
                CamParameterValues.ReadApi.Concat(ApiRefs.Cam("IParameters.SetValue", "IOperations.GetNCOperation")).Concat(ApiRefs.Kernel("IElements.GetFriendlyName", "IElements.GetName", "IElements.GetTypeFullName", "IElements.IsInvalid")).ToArray(), CamParameterValues.ValidateInput,
                p => {
                    var preview = a.PreviewDocument(p, "cam"); var operation = a.CamElement(p); var access = CamParameterValues.Native;
                    var parameter = access.Resolve(operation, (string)p["name"]); var before = access.Preview(parameter, p);
                    preview["operationName"] = CamNames.OperationName(operation); preview["parameterName"] = before["displayName"].DeepClone();
                    CamNames.DescribeOperation(preview, operation);
                    preview["parameter"] = before; preview["currentValue"] = before["displayValue"]?.DeepClone();
                    preview["proposedValue"] = new JObject(p.Properties().Where(v => new[] { "integerValue", "realValueSI", "booleanValue", "textValue", "unitType" }.Contains(v.Name)).Select(v => new JProperty(v.Name, v.Value.DeepClone())));
                    preview["valueType"] = before["valueType"].DeepClone(); preview["unitType"] = before["unitType"]?.DeepClone();
                    preview["replacesDefinition"] = (string)before["smartType"] != "Basic";
                    return preview;
                },
                "Change the selected CAM parameter and verify its values. Recalculation may be required. Does not generate NC code or save."));
        }
    }
}
