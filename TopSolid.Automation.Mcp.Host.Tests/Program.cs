using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using TopSolid.Automation.Mcp.Host;

static void Check(bool condition, string message)
{
    if (!condition) throw new Exception(message);
}

var path = args.Length == 0 ? Path.Combine("TopSolid.Automation.Mcp.Server.AddIn", "bin", "Release", "net48", "TopSolid.Automation.Mcp.Server.AddIn.exe") : args[0];
await using var worker = new Worker(path, new() { ExpectedVersion = args.Length > 1 ? args[1] : "" });
var tools = await worker.Initialize();
var operations = tools.Cast<JObject>().Select(Operation.From).ToArray();
var index = new SearchIndex(operations);
var client = new Client { Name = "Inspection" };
var token = client.Issue();
var config = new Settings { Port = 0, Clients = [client] };
Check(config.Authenticate("Bearer " + token) == client && config.Authenticate("Bearer " + new string('A', 64)) == null, "authentication");
Check(operations.Count(o => o.Name.StartsWith("topsolid_sdk_")) >= 500, "compiled inspections missing");
Check(operations.All(o => o.ReadOnly || o.Effects.Length > 0), "unclassified write");
Check(index.Find("topsolid_save_document", client, 0) == null, "write exposed");
Check(index.Find("topsolid_sdk_work_work_managers_get_task_count", client, 718400000) == null, "work version filter");
Check(index.Find("topsolid_sdk_kernel_documents_get_open_documents", client, 716400000) != null, "legacy reads");
var server = new Dispatcher(worker, tools, (_, _) => throw new Exception("Unexpected approval"), _ => { });
int Size(JToken t) => Encoding.UTF8.GetByteCount(t.ToString(Formatting.None));
var baseline = Size(new JArray(tools.Where(o => (string?)o["name"] is not ("topsolid_get_work_manager_status" or "topsolid_compare_parameter_values" or "topsolid_review_modified_documents") && !((string)o["name"]!).StartsWith("topsolid_sdk_"))));
Console.WriteLine($"Registry {tools.Count} tools, legacy {baseline} B, compact {server.Tools.Count} tools / {Size(server.Tools)} B");
Check(Size(server.Tools) < baseline / 5, "catalog size");
var samples = new Dictionary<string, string>
{
    ["current edited document"] = "get_active_document",
    ["dirty files"] = "list_document_summaries",
    ["assembly components"] = "list_assembly_occurrences",
    ["toolpath"] = "read_cam_toolpath",
    ["thickness dimensions"] = "list_parameter_values",
    ["pdm ownership"] = "inspect_pdm_objects",
    ["drawing views"] = "list_drafting_views",
    ["machining recalculation"] = "list_cam_operation_summaries",
    ["solid volume"] = "list_shape_summaries",
    ["closed sketch geometry"] = "read_sketch2d_geometry",
    ["work managers task count"] = "sdk_work_work_managers_get_task_count",
    ["tooling cutters"] = "list_cam_tools",
    ["element properties"] = "read_element_properties",
    ["project libraries"] = "list_libraries",
    ["open documents"] = "list_documents",
    ["is work document"] = "sdk_work_work_documents_is_work_document",
    ["assembly parts"] = "list_assembly_parts",
    ["document dependencies"] = "get_document_references",
    ["connection status"] = "get_status",
    ["cae measures"] = "list_cae_measures",
    ["electrode mandrels"] = "list_electrode_mandrels",
    ["pdm revisions"] = "list_pdm_document_revisions",
    ["shape faces"] = "list_shape_faces",
    ["edge curve type"] = "get_edge_curve_type",
    ["point3d"] = "get_point3d",
    ["document properties"] = "list_document_properties",
    ["user selection"] = "get_user_selection",
    ["machine pockets"] = "list_machine_pockets",
    ["sketch2d profile segments"] = "get_sketch2d_profile_segments",
    ["parameter choices"] = "get_parameter_choices",
    ["machine magazines"] = "list_machine_magazines",
    ["shape vertices"] = "list_shape_vertices",
    ["NC files"] = "list_nc_files",
    ["selected pdm objects"] = "get_selected_pdm_objects",
    ["project templates"] = "get_template_projects",
    ["cam coordinate systems"] = "list_cam_coordinate_systems",
    ["active licenses"] = "list_active_licenses",
    ["element info"] = "get_element_info",
    ["postprocessor id"] = "get_postprocessor_id",
    ["cam program"] = "list_cam_programs",
    ["machining stale operations"] = "list_cam_operation_summaries",
    ["family parameters"] = "list_parameters",
    ["vertex point"] = "get_shape_vertex_point",
    ["get face area"] = "get_face_area",
    ["simulation complete"] = "is_simulation_complete",
    ["drafting view title"] = "get_drafting_view_title",
    ["parameter constraints"] = "inspect_parameters",
    ["modeling guide"] = "get_modeling_guide",
    ["entities structure"] = "inspect_entity_structure",
    ["parts setup"] = "list_cam_parts"
};
var misses = samples.Where(row => !index.Query(row.Key, client, 720400167).Any(x => (string?)x["id"] == "topsolid_" + row.Value)).ToArray();
var timings = new List<double>();
for (int n = 0; n < 10; n++) foreach (var row in samples)
{
    long start = Stopwatch.GetTimestamp();
    index.Query(row.Key, client, 720400167);
    timings.Add(Stopwatch.GetElapsedTime(start).TotalMilliseconds);
}
timings.Sort();
Console.WriteLine($"Search top five {samples.Count - misses.Length}/{samples.Count}, p95 {timings[474]:F2} ms. Misses: {string.Join(", ", misses.Select(x => x.Key))}");
Check(misses.Length <= 5 && timings[474] < 100, "search performance");

var mock = new Fixture();
int approvals = 0;
var router = new Dispatcher(mock, tools, (summary, _) =>
{
    Check(!summary.Contains("secret"), "approval leaked token");
    approvals++;
    return Task.FromResult(true);
}, _ => { });
var user = new Client { Name = "Test", Mode = AccessMode.Confirm };
user.Issue();
JObject Batch(string id, bool partial) => JObject.FromObject(new
{
    requestId = id,
    partial,
    items = Enumerable.Range(1, 10).Select(i =>
    new { id = "topsolid_set_parameter_values", arguments = new { documentId = i.ToString() } })
});
var denied = await router.Call(client, "topsolid_batch", Batch("denied", true), default);
Check((bool)denied["isError"]! && mock.Prepared == 0, "read-only bypass");
var strict = await router.Call(user, "topsolid_batch", Batch("strict", false), default);
Check((bool)strict["isError"]! && mock.Changes == 0 && approvals == 0, "strict preflight");
var partial = await router.Call(user, "topsolid_batch", Batch("partial", true), default);
Check(partial.ToString().Contains("skipped") && mock.Changes == 9 && approvals == 1, "partial execution");
await router.Call(user, "topsolid_batch", Batch("partial", true), default);
Check(mock.Changes == 9, "duplicate execution");
var conflict = await router.Call(user, "topsolid_batch", Batch("partial", false), default);
Check((bool)conflict["isError"]! && conflict.ToString().Contains("different request") && mock.Changes == 9, "conflicting requestId");
var malformed = Batch("unexpected", true);
malformed["allowEverything"] = true;
Check((bool)(await router.Call(user, "topsolid_batch", malformed, default))["isError"]! && mock.Changes == 9, "unrecognized flag");
user.Mode = AccessMode.Trusted;
user.Rules[Effect.Parameters] = (Decision)99;
Check(index.Find("topsolid_set_parameter_values", user, 0) == null, "invalid policy");
user.Rules[Effect.Parameters] = Decision.Allow;
Check(index.Find("topsolid_save_documents", user, 0) == null, "cross category escalation");
await router.Call(user, "topsolid_batch", Batch("trusted", true), default);
Check(mock.Changes == 18 && approvals == 1, "trusted category");
mock.Overlap = true;
await router.Call(user, "topsolid_batch", Batch("overlap", true), default);
Check(mock.Changes == 18, "overlapping targets");
Console.WriteLine("PASS permissions, batch preflight, approvals, replay and synchronized targets");

using var key = RSA.Create(2048);
var csr = new CertificateRequest("CN=localhost", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
var san = new SubjectAlternativeNameBuilder();
san.AddIpAddress(IPAddress.Loopback);
csr.CertificateExtensions.Add(san.Build());
using var temporary = csr.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-1), DateTimeOffset.UtcNow.AddHours(1));
// Windows Schannel needs a key container. Dispose the short-lived test certificate after use.
using var cert = X509CertificateLoader.LoadPkcs12(temporary.Export(X509ContentType.Pfx), null);
await using var app = Endpoint.Create(config, cert, server);
await app.StartAsync();
try
{
    using var handler = new HttpClientHandler { UseProxy = false, ServerCertificateCustomValidationCallback = (_, actual, _, _) => actual?.Thumbprint == cert.Thumbprint };
    using var http = new HttpClient(handler) { BaseAddress = new Uri(app.Urls.Single()) };
    async Task<HttpResponseMessage> Post(string json, bool auth = true, bool origin = false, string? method = null, string? name = null, string? host = null, bool sse = false)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/mcp") { Content = new StringContent(json, Encoding.UTF8, "application/json") };
        request.Headers.Accept.ParseAdd(sse ? "text/event-stream" : "application/json, text/event-stream");
        if (host != null) request.Headers.Host = host;
        if (auth) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        if (origin) request.Headers.Add("Origin", "https://invalid.example");
        if (method != null) { request.Headers.Add("MCP-Protocol-Version", "2026-07-28"); request.Headers.Add("Mcp-Method", method); }
        if (name != null) request.Headers.Add("Mcp-Name", name);
        return await http.SendAsync(request);
    }
    const string list = """{"jsonrpc":"2.0","id":2,"method":"tools/list"}""";
    Check((await Post(list, false)).StatusCode == HttpStatusCode.Unauthorized, "auth missing");
    Check((await Post(list, true, true)).StatusCode == HttpStatusCode.Forbidden, "Origin");
    Check((await Post(list, host: "other.example")).StatusCode == HttpStatusCode.Forbidden, "host mismatch");
    using var streamed = await Post(list, sse: true);
    Check(streamed.Content.Headers.ContentType?.MediaType == "text/event-stream" &&
        (await streamed.Content.ReadAsStringAsync()).StartsWith("data: "), "SSE response");
    Check((await http.GetAsync("/mcp")).StatusCode == HttpStatusCode.MethodNotAllowed, "GET");
    var init = await Post("""{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"2025-11-25","clientInfo":{"name":"test","version":"1"},"capabilities":{}}}""");
    Check((await init.Content.ReadAsStringAsync()).Contains("2025-11-25"), "initialize");
    Check((await Post("""{"jsonrpc":"2.0","method":"notifications/initialized"}""")).StatusCode == HttpStatusCode.Accepted, "notify");
    Check((await (await Post(list)).Content.ReadAsStringAsync()).Contains("topsolid_search"), "discovery");
    const string modern = """{"jsonrpc":"2.0","id":3,"method":"server/discover","params":{"_meta":{"io.modelcontextprotocol/protocolVersion":"2026-07-28","io.modelcontextprotocol/clientInfo":{"name":"test","version":"1"},"io.modelcontextprotocol/clientCapabilities":{}}}}""";
    Check((await Post(modern, method: "ping")).StatusCode == HttpStatusCode.BadRequest, "header mismatch");
    Check((await (await Post(modern, method: "server/discover")).Content.ReadAsStringAsync()).Contains("supportedVersions"), "modern discovery");
    var read = await Post("""{"jsonrpc":"2.0","id":4,"method":"tools/call","params":{"name":"topsolid_run","arguments":{"id":"topsolid_get_object_model","arguments":{}}}}""");
    var result = JObject.Parse(await read.Content.ReadAsStringAsync());
    Check((bool?)result["result"]?["isError"] == false, "offline worker read: " + result.ToString()[..Math.Min(200, result.ToString().Length)]);
    if (args.Contains("--live"))
    {
        async Task<JObject> Inspect(string name, object arguments)
        {
            using var reply = await Post(JsonConvert.SerializeObject(new { jsonrpc = "2.0", id = 10,
                method = "tools/call", @params = new { name, arguments } }));
            var output = JObject.Parse(await reply.Content.ReadAsStringAsync())["result"];
            Check((bool?)output?["isError"] == false, name + " unavailable");
            return JObject.Parse((string)output!["content"]![0]!["text"]!);
        }
        var status = await Inspect("topsolid_get_status", new { });
        Check((bool?)status["connected"] == true, "TopSolid is not ready");
        var page = await Inspect("topsolid_list_document_summaries", new { limit = 1 });
        Check((int?)page["failed"] == 0, "Document summary failed");
        var native = await Inspect("topsolid_run", new { id = "topsolid_sdk_kernel_documents_get_open_documents", arguments = new { limit = 1 } });
        Check((int?)native["total"] == (int?)page["total"], "Open document counts differ");
        Console.WriteLine($"PASS live host {status["hostVersionText"]}, SDK {status["automationAssemblyVersion"]}, open documents {page["total"]}");
    }
    if (args.Contains("--client-check") && Console.IsOutputRedirected && Console.IsInputRedirected)
    {
        Console.WriteLine("TEST-ENDPOINT " + JsonConvert.SerializeObject(new { url = app.Urls.Single() + "/mcp", token, pem = cert.ExportCertificatePem() }));
        await Console.In.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(120));
    }
    client.Issue();
    Check((await Post(list)).StatusCode == HttpStatusCode.Unauthorized, "revocation");
    Console.WriteLine("PASS real TLS loopback, authentication, lifecycle, discovery, stdio worker and revocation");
}
finally { await app.StopAsync(); }

sealed class Fixture : IWorker
{
    public int Changes, Prepared;
    public bool Overlap;
    public Task<JObject> Request(string method, JObject p)
    {
        if (method == "topsolid/prepare")
        {
            Prepared++;
            var id = (string)p["arguments"]!["documentId"]!;
            if (id == "8") throw new WorkerError("Driven dimension");
            return Task.FromResult(JObject.FromObject(new { confirmationToken = "secret", target = new { affectedDocuments = new[] { new { documentId = Overlap ? "shared" : id } } } }));
        }
        if (method == "tools/call") Changes++;
        return Task.FromResult(new JObject { ["isError"] = false });
    }
}
