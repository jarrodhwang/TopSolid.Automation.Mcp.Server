using System.Runtime.InteropServices;
using System.IO;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using TopSolid.Automation.AI.Studio.AI;
using TopSolid.Automation.AI.Studio.Chat;
using TopSolid.Automation.AI.Studio.Settings;
using TopSolid.Automation.Mcp.Contracts;

namespace TopSolid.Automation.AI.Studio.Diagnostics;

/// <summary>Builds the operator-facing JSON snapshot without ever serializing API keys.</summary>
public static class LogExportBuilder
{
    public static JObject Build(
        AppSettings settings,
        string settingsFilePath,
        string? lastLoadWarning,
        string modelStatus,
        bool mcpConnected,
        bool mutationInFlight,
        IReadOnlyList<McpToolDefinition> tools,
        IReadOnlyList<IReadOnlyList<AiMessage>> conversations,
        SessionLogSnapshot currentSession,
        DiagnosticLog diagnosticLog,
        PermissionMode? permissionMode = null)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(settingsFilePath);
        ArgumentNullException.ThrowIfNull(tools);
        ArgumentNullException.ThrowIfNull(conversations);
        ArgumentNullException.ThrowIfNull(currentSession);
        ArgumentNullException.ThrowIfNull(diagnosticLog);

        var root = new JObject
        {
            ["format"] = "TopSolid Automation AI Studio diagnostic export",
            ["schemaVersion"] = 2,
            ["exportedAtUtc"] = DateTimeOffset.UtcNow,
            ["application"] = new JObject
            {
                ["name"] = "TopSolid Automation AI Studio",
                ["version"] = typeof(LogExportBuilder).Assembly.GetName().Version?.ToString() ?? "unknown",
                ["executablePath"] = Environment.ProcessPath,
                ["processId"] = Environment.ProcessId,
                ["framework"] = RuntimeInformation.FrameworkDescription,
                ["os"] = RuntimeInformation.OSDescription,
                ["processArchitecture"] = RuntimeInformation.ProcessArchitecture.ToString(),
                ["is64BitProcess"] = Environment.Is64BitProcess
            },
            ["configuration"] = Configuration(settings, settingsFilePath, lastLoadWarning, modelStatus, permissionMode),
            ["chat"] = SerializeChat(currentSession.Chat),
            ["conversations"] = new JArray(conversations.Select(turn => new JArray(turn.Select(SerializeMessage)))),
            ["mcp"] = new JObject
            {
                ["connected"] = mcpConnected,
                ["mutationInFlight"] = mutationInFlight,
                ["configuredServerBinary"] = ServerBinary(settings.McpServerPath),
                ["toolCount"] = tools.Count,
                ["tools"] = SerializeTools(tools),
                ["trace"] = SerializeTrace(currentSession.Trace)
            },
            ["automaticDiagnostics"] = new JObject
            {
                ["scope"] = "current application session",
                ["sessionId"] = diagnosticLog.SessionId,
                ["sessionStartedAtUtc"] = diagnosticLog.SessionStartedAtUtc,
                ["currentLogFile"] = diagnosticLog.CurrentLogFilePath,
                ["currentLog"] = diagnosticLog.ReadCurrentLog(),
                ["currentFallbackLogFile"] = diagnosticLog.CurrentFallbackLogFilePath,
                ["currentFallbackLog"] = DiagnosticLog.ReadFile(diagnosticLog.CurrentFallbackLogFilePath),
                ["allHistoryLogFile"] = diagnosticLog.AllLogFilePath,
                ["allHistoryFallbackLogFile"] = diagnosticLog.AllFallbackLogFilePath,
                ["mcpServerAllHistoryLogFile"] = DiagnosticLog.GetAllHistoryLogFilePath("mcp-server")
            },
            ["privacy"] = new JObject
            {
                ["apiKeys"] = "omitted and redacted",
                ["note"] = "Chat, tool arguments, TopSolid names and tool results may contain sensitive project information."
            }
        };

        // The structured configuration intentionally contains no key values. The
        // final pass also catches a key pasted into chat or returned by an endpoint.
        using var reader = new JsonTextReader(new StringReader(diagnosticLog.Redact(root.ToString(Formatting.None)))) { DateParseHandling = DateParseHandling.None };
        return JObject.Load(reader);
    }

    private static JObject ServerBinary(string path)
    {
        var result = new JObject { ["path"] = path, ["scope"] = "Configured file at export time; not proof of the running server version." };
        try
        {
            var file = new FileInfo(path); result["exists"] = file.Exists;
            if (file.Exists) {
                result["fileVersion"] = System.Diagnostics.FileVersionInfo.GetVersionInfo(file.FullName).FileVersion;
                result["lastWriteTimeUtc"] = file.LastWriteTimeUtc; result["length"] = file.Length;
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or System.ComponentModel.Win32Exception or System.Security.SecurityException)
        { result["inspectionError"] = error.GetType().Name; }
        return result;
    }

    private static JObject Configuration(AppSettings settings, string settingsFilePath, string? lastLoadWarning, string modelStatus, PermissionMode? permissionMode)
    {
        var profiles = new JObject();
        foreach (var profile in settings.CloudProfiles.OrderBy(entry => entry.Key, StringComparer.Ordinal))
        {
            profiles[profile.Key] = new JObject
            {
                ["baseUrl"] = profile.Value.BaseUrl,
                ["model"] = profile.Value.Model,
                ["apiKeyConfigured"] = !string.IsNullOrWhiteSpace(profile.Value.ApiKey)
            };
        }

        return new JObject
        {
            ["provider"] = settings.Provider,
            ["cloudService"] = settings.CloudService,
            ["cloudBaseUrl"] = settings.CloudBaseUrl,
            ["cloudModel"] = settings.CloudModel,
            ["cloudApiKeyConfigured"] = !string.IsNullOrWhiteSpace(settings.ApiKey),
            ["ollamaServerUrl"] = settings.OllamaServerUrl,
            ["ollamaModel"] = settings.OllamaModel,
            ["requestTimeoutMinutes"] = settings.RequestTimeoutMinutes,
            ["ollamaFastGptOss"] = settings.OllamaFastGptOss,
            ["devMode"] = settings.DevMode,
            ["permissionMode"] = permissionMode?.ToString(),
            ["appearanceMode"] = settings.AppearanceMode,
            ["interfaceLanguage"] = settings.InterfaceLanguage,
            ["responseLanguage"] = settings.ResponseLanguage,
            ["mcpServerPath"] = settings.McpServerPath,
            ["topSolidConnection"] = JObject.FromObject(settings.TopSolidConnection),
            ["topSolidGatewayTokenConfigured"] = !string.IsNullOrEmpty(settings.TopSolidGatewayToken),
            ["settingsFilePath"] = settingsFilePath,
            ["modelStatus"] = modelStatus,
            ["lastLoadWarning"] = lastLoadWarning,
            ["cloudProfiles"] = profiles
        };
    }

    private static JArray SerializeChat(IEnumerable<SessionChatEntry> entries)
        => new(entries.Select(entry => new JObject
        {
            ["sequence"] = entry.Sequence,
            ["timestampUtc"] = entry.TimestampUtc,
            ["role"] = entry.Role,
            ["text"] = entry.Text,
            ["elapsedMilliseconds"] = entry.ElapsedMilliseconds
        }));

    private static JArray SerializeTrace(IEnumerable<SessionTraceEntry> entries)
        => new(entries.Select(entry => new JObject
        {
            ["sequence"] = entry.Sequence,
            ["timestampUtc"] = entry.TimestampUtc,
            ["kind"] = entry.Kind,
            ["text"] = entry.Text
        }));

    private static JArray SerializeTools(IEnumerable<McpToolDefinition> tools)
        => new(tools.Select(tool => new JObject
        {
            ["name"] = tool.Name,
            ["description"] = tool.Description,
            ["requiresConfirmation"] = tool.RequiresConfirmation,
            ["inputSchema"] = tool.InputSchema.DeepClone(),
            ["annotations"] = tool.Annotations.DeepClone(),
            ["metadata"] = tool.Metadata.DeepClone()
        }));

    private static JObject SerializeMessage(AiMessage message)
    {
        var output = new JObject
        {
            ["role"] = message.Role,
            ["content"] = message.Content
        };
        if (message.ToolCallId != null) output["toolCallId"] = message.ToolCallId;
        if (message.IsApplicationFeedback) output["isApplicationFeedback"] = true;
        if (message.UserIntent != null) output["userIntent"] = message.UserIntent;
        if (message.ToolName != null) output["toolName"] = message.ToolName;
        if (message.Thinking != null) output["thinking"] = message.Thinking;
        if (message.ProviderContent != null) output["providerContent"] = message.ProviderContent.DeepClone();
        if (message.ExtraContent != null) output["extraContent"] = message.ExtraContent.DeepClone();
        if (message.ToolCalls.Count > 0)
        {
            output["toolCalls"] = new JArray(message.ToolCalls.Select(call => new JObject
            {
                ["id"] = call.Id,
                ["name"] = call.Name,
                ["arguments"] = call.Arguments.DeepClone(),
                ["argumentsError"] = call.ArgumentsError,
                ["rawArguments"] = call.RawArguments,
                ["extraContent"] = call.ExtraContent?.DeepClone()
            }));
        }
        return output;
    }
}
