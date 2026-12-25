using System.Net;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace TopSolid.Automation.Mcp.Host;

public static class Endpoint
{
    static readonly string[] Versions = ["2026-07-28", "2025-11-25", "2025-06-18", "2025-03-26"];
    const string Instructions = "Use workflows directly or search, describe and run a registered operation. Check status for pending writes. Never replay uncertain writes.";
    static readonly JObject Info = new() { ["name"] = "topsolid-automation", ["version"] = "0.6.0" };

    public static WebApplication Create(Settings settings, X509Certificate2 cert, Dispatcher dispatcher)
    {
        var ip = IPAddress.Parse(settings.Address);
        if (!IPAddress.IsLoopback(ip) && !IsPrivate(ip)) throw new ArgumentException("Choose loopback or a private IPv4 address.");
        if (!cert.HasPrivateKey || cert.NotAfter <= DateTime.Now || cert.NotBefore > DateTime.Now) throw new ArgumentException("Choose a valid HTTPS certificate with a private key.");
        var builder = WebApplication.CreateEmptyBuilder(new WebApplicationOptions());
        builder.Logging.ClearProviders();
        builder.WebHost.UseKestrel(options =>
        {
            options.AddServerHeader = false;
            options.Limits.MaxRequestBodySize = 512 * 1024;
            options.Limits.MaxConcurrentConnections = 64;
            options.Limits.RequestHeadersTimeout = TimeSpan.FromSeconds(15);
            options.Limits.KeepAliveTimeout = TimeSpan.FromMinutes(1);
            options.Listen(ip, settings.Port, listen => listen.UseHttps(cert));
        });
        var app = builder.Build();
        var slots = new SemaphoreSlim(16, 16);
        app.Run(async ctx =>
        {
            var req = ctx.Request;
            var res = ctx.Response;
            res.Headers.CacheControl = "no-store";
            if (req.Path != "/mcp") { res.StatusCode = 404; return; }
            if (!cert.MatchesHostname(req.Host.Host, allowWildcards: true, allowCommonName: false))
            { res.StatusCode = 403; return; }
            if (req.Headers.ContainsKey("Origin")) { res.StatusCode = 403; return; }
            if (!HttpMethods.IsPost(req.Method)) { res.StatusCode = 405; res.Headers.Allow = "POST"; return; }
            var client = settings.Authenticate(req.Headers.Authorization.ToString());
            if (client == null) { res.StatusCode = 401; res.Headers.WWWAuthenticate = "Bearer"; return; }
            if (!req.HasJsonContentType()) { res.StatusCode = 415; return; }
            if (!slots.Wait(0)) { res.StatusCode = 429; return; }
            using var cancel = CancellationTokenSource.CreateLinkedTokenSource(ctx.RequestAborted, app.Lifetime.ApplicationStopping);
            try
            {
                using var stream = new StreamReader(req.Body, new UTF8Encoding(false, true), false);
                string json = await stream.ReadToEndAsync(cancel.Token);
                using var reader = new JsonTextReader(new StringReader(json)) { DateParseHandling = DateParseHandling.None, MaxDepth = 64 };
                var body = JObject.Load(reader, new JsonLoadSettings { DuplicatePropertyNameHandling = DuplicatePropertyNameHandling.Error });
                if (reader.Read()) throw new JsonReaderException();
                await Route(ctx, client, body, dispatcher, cancel.Token);
            }
            catch (BadHttpRequestException ex) { res.StatusCode = ex.StatusCode; }
            catch (Exception ex) when (ex is JsonException or DecoderFallbackException)
            { await Error(res, null, -32700, "Invalid JSON", 400); }
            catch (OperationCanceledException) { if (!res.HasStarted) res.StatusCode = 408; }
            catch (Exception) { if (!res.HasStarted) await Error(res, null, -32603, "Internal server error", 500); }
            finally { slots.Release(); }
        });
        return app;
    }

    static bool IsPrivate(IPAddress ip) => ip.GetAddressBytes() is [10, _, _, _] or [192, 168, _, _] or [172, >= 16 and <= 31, _, _];
    static Task Error(HttpResponse res, JToken? id, int code, string message, int status, object? data = null)
    {
        res.StatusCode = status;
        res.ContentType = "application/json";
        var error = new JObject { ["code"] = code, ["message"] = message };
        if (data != null) error["data"] = JToken.FromObject(data);
        return res.WriteAsync(new JObject { ["jsonrpc"] = "2.0", ["id"] = id, ["error"] = error }.ToString(Formatting.None));
    }

    static async Task Route(HttpContext ctx, Client client, JObject request, Dispatcher dispatcher, CancellationToken cancel)
    {
        var req = ctx.Request;
        var res = ctx.Response;
        var id = request["id"];
        if (request["jsonrpc"]?.Type != JTokenType.String || (string?)request["jsonrpc"] != "2.0" ||
           request["method"]?.Type != JTokenType.String || (id != null && id.Type is not (JTokenType.Integer or JTokenType.String)) ||
           (request["params"] != null && request["params"] is not JObject))
        { await Error(res, null, -32600, "Invalid request", 400); return; }
        string method = (string)request["method"]!;
        var p = (JObject?)request["params"] ?? new();
        string version = req.Headers["MCP-Protocol-Version"].ToString();
        var meta = p["_meta"] as JObject;
        var declared = meta?["io.modelcontextprotocol/protocolVersion"];
        bool modern = version == Versions[0] || declared != null;
        if (modern)
        {
            string headerName = req.Headers["Mcp-Name"].ToString();
            if (headerName.StartsWith("=?base64?", StringComparison.Ordinal) && headerName.EndsWith("?=", StringComparison.Ordinal) && headerName.Length >= 11)
            {
                try { headerName = Encoding.UTF8.GetString(Convert.FromBase64String(headerName[9..^2])); }
                catch (FormatException) { headerName = ""; }
            }
            if (version.Length == 0 || declared?.Type != JTokenType.String || (string?)declared != version ||
                req.Headers["Mcp-Method"].ToString() != method ||
                (method == "tools/call" && (p["name"]?.Type != JTokenType.String || headerName != (string?)p["name"])))
            { await Error(res, id, -32020, "HeaderMismatch", 400); return; }
        }
        if (version.Length != 0 && !Versions.Contains(version))
        { await Error(res, id, -32022, "Unsupported protocol version", 400, new { supported = Versions, requested = version }); return; }
        if (id == null)
        {
            if (!method.StartsWith("notifications/", StringComparison.Ordinal)) { await Error(res, null, -32600, "Expected an id", 400); return; }
            res.StatusCode = 202;
            return;
        }
        JObject result;
        switch (method)
        {
            case "initialize" when !modern:
                if (p["protocolVersion"]?.Type != JTokenType.String || p["clientInfo"] is not JObject || p["capabilities"] is not JObject)
                { await Error(res, id, -32602, "Invalid initialize parameters", 200); return; }
                var requested = (string)p["protocolVersion"]!;
                result = new JObject
                {
                    ["protocolVersion"] = Versions.Skip(1).Contains(requested) ? requested : Versions[1],
                    ["serverInfo"] = Info,
                    ["capabilities"] = new JObject { ["tools"] = new JObject() },
                    ["instructions"] = Instructions
                };
                break;
            case "server/discover":
                result = new JObject
                {
                    ["supportedVersions"] = new JArray(Versions),
                    ["capabilities"] = new JObject { ["tools"] = new JObject() },
                    ["_meta"] = new JObject { ["io.modelcontextprotocol/serverInfo"] = Info },
                    ["instructions"] = Instructions
                };
                break;
            case "ping": result = new(); break;
            case "tools/list":
                if (p["cursor"] != null) { await Error(res, id, -32602, "No additional page", 200); return; }
                result = new JObject { ["tools"] = dispatcher.ToolsFor(client) };
                break;
            case "tools/call":
                if (p["name"]?.Type != JTokenType.String || (p["arguments"] != null && p["arguments"] is not JObject))
                { await Error(res, id, -32602, "Invalid tool arguments", 200); return; }
                result = await dispatcher.Call(client, (string)p["name"]!, (JObject?)p["arguments"] ?? new(), cancel);
                break;
            default: await Error(res, id, -32601, "Method not found", modern ? 404 : 200); return;
        }
        if (modern) result["resultType"] = "complete";
        var reply = new JObject { ["jsonrpc"] = "2.0", ["id"] = id, ["result"] = result }.ToString(Formatting.None);
        bool stream = req.Headers.Accept.ToString().Contains("text/event-stream", StringComparison.OrdinalIgnoreCase) &&
            !req.Headers.Accept.ToString().Contains("application/json", StringComparison.OrdinalIgnoreCase);
        res.ContentType = stream ? "text/event-stream" : "application/json";
        await res.WriteAsync(stream ? "data: " + reply + "\n\n" : reply, cancel);
    }
}
