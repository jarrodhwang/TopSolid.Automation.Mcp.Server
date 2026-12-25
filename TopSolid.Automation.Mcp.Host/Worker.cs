using System.Diagnostics;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using TopSolid.Automation.Mcp.Contracts;

namespace TopSolid.Automation.Mcp.Host;

public interface IWorker
{
    Task<JObject> Request(string method, JObject parameters);
}

public sealed class WorkerError(string message) : Exception(message);

public sealed class Worker : IWorker, IAsyncDisposable
{
    readonly Process process;
    int nextId;
    public Worker(string path, TopSolidConnectionOptions target)
    {
        target.Validate();
        if (target.Mode != "local") throw new ArgumentException("The HTTPS host requires a local target.");
        var start = new ProcessStartInfo(Path.GetFullPath(path))
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardInputEncoding = new UTF8Encoding(false),
            StandardOutputEncoding = Encoding.UTF8,
            WorkingDirectory = Path.GetDirectoryName(Path.GetFullPath(path))!
        };
        start.Environment.Remove(TopSolidConnectionOptions.TokenEnvironmentName);
        start.Environment.Remove("TOPSOLID_GATEWAY_TOKEN");
        start.Environment[TopSolidConnectionOptions.EnvironmentName] = JsonConvert.SerializeObject(target);
        start.ArgumentList.Add("--host-worker");
        process = Process.Start(start) ?? throw new IOException("Unable to start the TopSolid worker.");
        process.BeginErrorReadLine();
    }

    public async Task<JArray> Initialize()
    {
        await Request("initialize", JObject.FromObject(new { protocolVersion = "2025-03-26", clientInfo = new { name = "TopSolid.Host", version = "0.6.0" }, capabilities = new { } }));
        await process.StandardInput.WriteLineAsync("""{"jsonrpc":"2.0","method":"notifications/initialized"}""");
        return (JArray)(await Request("tools/list", new()))["tools"]!;
    }

    // Caller serializes requests. Always drain a dispatched response, even after HTTP disconnect.
    public async Task<JObject> Request(string method, JObject parameters)
    {
        var id = ++nextId;
        var line = new JObject { ["jsonrpc"] = "2.0", ["id"] = id, ["method"] = method, ["params"] = parameters }.ToString(Formatting.None);
        if (line.Length > 1024 * 1024) throw new WorkerError("Request too large.");
        await process.StandardInput.WriteLineAsync(line);
        // A busy or half-started CAD instance can stall even the version query.
        // Bound the probe only. Never terminate an in-flight model change.
        var responseLine = process.StandardOutput.ReadLineAsync();
        string? data;
        if (method == "tools/call" && (string?)parameters["name"] == "topsolid_get_status")
        {
            try { data = await responseLine.WaitAsync(TimeSpan.FromSeconds(30)); }
            catch (TimeoutException)
            {
                if (!process.HasExited) process.Kill();
                throw new IOException("TopSolid status timed out. Wait for startup to finish and restart the server.");
            }
        }
        else data = await responseLine;
        if (data == null) throw new IOException("Worker stopped. Restart the server.");
        using var reader = new JsonTextReader(new StringReader(data)) { DateParseHandling = DateParseHandling.None };
        var response = JObject.Load(reader);
        if ((int?)response["id"] != id) throw new IOException("Worker response ID mismatch.");
        if (response["error"] is JObject error) throw new WorkerError((string?)error["message"] ?? "Worker rejected the request.");
        return (JObject)response["result"]!;
    }

    public async ValueTask DisposeAsync()
    {
        try
        {
            process.StandardInput.Close();
            await process.WaitForExitAsync();
        }
        finally { process.Dispose(); }
    }
}
