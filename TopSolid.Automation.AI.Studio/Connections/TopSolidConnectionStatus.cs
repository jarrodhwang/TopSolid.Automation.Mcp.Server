using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using TopSolid.Automation.Mcp.Contracts;
using TopSolid.Automation.AI.Studio.Localization;

namespace TopSolid.Automation.AI.Studio.Connections;

internal static class TopSolidConnectionStatus
{
    public static bool IsConnected(McpToolResult result)
    {
        if (result.IsError) return false;
        // Structured status is authoritative when provided. Older servers send JSON text.
        return Connected(Status(result));
    }

    public static string FailureText(McpToolResult result)
    {
        var status = Status(result);
        var localized = (string?)status["reason"] switch
        {
            "defaultPipeAmbiguous" => StudioStrings.Get("TsConnection.DefaultPipeAmbiguous"),
            "pipeUnknown" => StudioStrings.Get("TsConnection.PipeUnknown"),
            "differentInstance" => StudioStrings.Get("TsConnection.WrongInstance"),
            "wrongVersion" => StudioStrings.Get("TsConnection.WrongVersion"),
            "accessDenied" => StudioStrings.Get("TsConnection.AccessDenied"),
            _ => ""
        };
        if (localized.Length > 0) return localized;
        var detail = (string?)status["detail"] ?? "";
        var reason = detail.Contains(": ", StringComparison.Ordinal) ? detail[(detail.IndexOf(": ", StringComparison.Ordinal) + 2)..] : detail;
        return reason.Contains("Access is denied", StringComparison.OrdinalIgnoreCase)
            ? StudioStrings.Get("TsConnection.AccessDenied")
            : StudioStrings.KeyForText(reason) != null ? StudioStrings.Text(reason) : "";
    }

    private static JObject Status(McpToolResult result)
    {
        if (result.StructuredContent != null) return result.StructuredContent;
        foreach (var block in result.Content.OfType<JObject>())
        {
            if ((string?)block["type"] != "text" || block["text"]?.Type != JTokenType.String) continue;
            try
            {
                var status = JObject.Parse((string)block["text"]!);
                if (status.ContainsKey("connected") || status.ContainsKey("reason")) return status;
            }
            catch (JsonException) { /* Non-JSON diagnostic text is not connection evidence. */ }
        }
        return new JObject();
    }

    private static bool Connected(JObject status) =>
        status["connected"]?.Type == JTokenType.Boolean && status["connected"]!.Value<bool>();
}
