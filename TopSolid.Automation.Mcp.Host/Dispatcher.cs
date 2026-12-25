using System.Collections.Concurrent;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace TopSolid.Automation.Mcp.Host;

public sealed class Dispatcher
{
    readonly SemaphoreSlim queue = new(1, 1);
    readonly IWorker worker;
    readonly SearchIndex index;
    readonly Func<string, CancellationToken, Task<bool>> approve;
    readonly Action<string> log;
    readonly CancellationToken stopping;
    readonly ConcurrentDictionary<(string, string), Job> jobs = new();
    sealed record Job(string Fingerprint, DateTime Created, TaskCompletionSource<JObject> Response);
    int version;
    public JArray Tools { get; }
    static readonly HashSet<string> Workflows = new(StringComparer.Ordinal)
    {
        "topsolid_get_status","topsolid_list_document_summaries","topsolid_list_shape_summaries","topsolid_list_parameter_values",
        "topsolid_list_cam_operation_summaries","topsolid_list_assembly_occurrences","topsolid_read_sketch2d_geometry",
        "topsolid_inspect_pdm_objects","topsolid_list_drafting_views","topsolid_get_work_manager_status",
        "topsolid_list_cae_measures","topsolid_list_electrodes","topsolid_list_cam_tools"
    };

    public Dispatcher(IWorker worker, JArray catalog, Func<string, CancellationToken, Task<bool>> approve, Action<string> log, CancellationToken stopping = default)
    {
        this.worker = worker;
        this.approve = approve;
        this.log = log;
        this.stopping = stopping;
        var operations = catalog.Cast<JObject>().Select(t => Operation.From((JObject)t.DeepClone())).ToList();
        foreach (var op in operations.Where(o => o.Name == "topsolid_export_nc_file"))
        {
            op.Schema["inputSchema"]!["properties"]!["fileName"]!["description"] =
                "New file name only in the local TopSolid MCP Exports folder. Use letters, digits, underscore or dash and .nc, .tap, .iso or .cnc.";
        }
        index = new SearchIndex(operations);
        Tools = new JArray(operations.Where(o => o.ReadOnly && Workflows.Contains(o.Name)).Select(o => new JObject
        {
            ["name"] = o.Name,
            ["description"] = o.Schema["description"],
            ["inputSchema"] = o.Schema["inputSchema"],
            ["annotations"] = o.Schema["annotations"]
        }));
        var id = new { type = "string", maxLength = 128 };
        var requestId = new { type = "string", description = "Unique caller-generated ID, required for any change. Reuse only to retrieve its outcome.", maxLength = 80 };
        var args = new { type = "object" };
        Add("search", "Find supported operations by task or exact ID. Availability depends on the connected host.", new
        {
            query = new { type = "string", maxLength = 256 },
            offset = new { type = "integer", minimum = 0 },
            limit = new { type = "integer", minimum = 1, maximum = 20 }
        }, true, "query");
        Add("describe", "Get the input schema and permission for an exact operation ID.", new { id }, true, "id");
        Add("run", "Run one reviewed operation. Changes require requestId and may wait for tray approval.", new { id, arguments = args, requestId }, false, "id");
        Add("batch", "Inspect up to 16 items or edit parameters on distinct documents. Strict unless partial is explicitly true. No mixed reads and writes.",
            new
            {
                items = new { type = "array", minItems = 1, maxItems = 16, items = new { type = "object", properties = new { id, arguments = args }, required = new[] { "id" }, additionalProperties = false } },
                partial = new { type = "boolean" },
                requestId
            }, false, "items");
        Add("status", "Look up a pending or completed change by its requestId. Never retry an uncertain change.", new { requestId }, true, "requestId");
    }

    public JArray ToolsFor(Client client)
    {
        int current = Volatile.Read(ref version);
        if (current == 0) return Tools;
        return new JArray(Tools.Where(t => !Workflows.Contains((string)t["name"]!) ||
            index.Find((string)t["name"]!, client, current) != null));
    }

    public async Task Probe(CancellationToken token)
    {
        var result = await Call(new Client(), "topsolid_get_status", new JObject(), token);
        if ((bool?)result["isError"] != false) throw new IOException("The worker did not respond. Wait for TopSolid startup and try again.");
        log(version == 0 ? "TopSolid unavailable. Check the instance and startup status." :
            "Connected to TopSolid " + Contracts.TopSolidVersionSupport.DisplayFull(version));
    }

    void Add(string suffix, string description, object properties, bool read, params string[] required) =>
        Tools.Add(JObject.FromObject(new
        {
            name = "topsolid_" + suffix,
            description,
            annotations = new { readOnlyHint = read },
            inputSchema = new { type = "object", properties, required, additionalProperties = false }
        }));

    static JObject Content(object value, bool error = false) => JObject.FromObject(new { isError = error, content = new[] { new { type = "text", text = JsonConvert.SerializeObject(value) } } });
    static string Text(JObject o, string key) => o[key]?.Type == JTokenType.String && !string.IsNullOrWhiteSpace((string?)o[key])
        ? (string)o[key]! : throw new ArgumentException($"Expected a non-empty {key}.");
    static int Number(JObject o, string key, int fallback) => o[key] == null ? fallback :
        o[key]!.Type == JTokenType.Integer ? (int)o[key]! : throw new ArgumentException($"Expected an integer {key}.");

    public async Task<JObject> Call(Client client, string name, JObject input, CancellationToken cancel)
    {
        try
        {
            if (name is "topsolid_run" or "topsolid_batch" or "topsolid_search" or "topsolid_describe" or "topsolid_status")
            {
                var props = (JObject)Tools.Single(t => (string?)t["name"] == name)["inputSchema"]!["properties"]!;
                if (input.Properties().Any(p => props.Property(p.Name) == null)) throw new ArgumentException("Unexpected tool argument.");
            }
            var v = Volatile.Read(ref version);
            if (name == "topsolid_search")
                return Content(index.Query(Text(input, "query"), client, v, Number(input, "offset", 0), Number(input, "limit", 5)));
            if (name == "topsolid_describe")
            {
                var op = index.Find(Text(input, "id"), client, v) ?? throw new ArgumentException("Operation unavailable.");
                return Content(new
                {
                    id = op.Name,
                    description = op.Schema["description"],
                    inputSchema = op.Schema["inputSchema"],
                    permission = client.Decide(op).ToString(),
                    effects = op.Effects.Select(x => x.ToString()),
                    minimumVersion = op.Minimum
                });
            }
            if (name == "topsolid_status")
                return jobs.TryGetValue((client.TokenHash, Text(input, "requestId")), out var job)
                    ? Outcome(job) : Content(new { message = "Unknown request. Inspect TopSolid before any retry." }, true);
            if (name != "topsolid_batch" && name != "topsolid_run" && !Workflows.Contains(name))
                throw new ArgumentException("Use topsolid_search, topsolid_describe and topsolid_run.");
            if (input["partial"] != null && name == "topsolid_batch" && input["partial"]!.Type != JTokenType.Boolean)
                throw new ArgumentException("partial must be boolean.");
            var partial = name == "topsolid_batch" && (bool?)input["partial"] == true;
            var items = name switch
            {
                "topsolid_batch" => input["items"] as JArray ?? throw new ArgumentException("Expected items."),
                "topsolid_run" => new JArray(input),
                _ => new JArray(new JObject { ["id"] = name, ["arguments"] = input })
            };
            if (items.Count is < 1 or > 16) throw new ArgumentException("Expected 1–16 items.");
            var steps = new List<Step>();
            foreach (var item in items)
            {
                if (item is not JObject entry) throw new ArgumentException("Expected operation object.");
                if (name == "topsolid_batch" && entry.Properties().Any(p => p.Name is not ("id" or "arguments")))
                    throw new ArgumentException("Unexpected batch item argument.");
                var op = index.Find(Text(entry, "id"), client, v) ?? throw new ArgumentException("Unknown, unavailable or denied operation.");
                if (name != "topsolid_run" && name != "topsolid_batch" && !op.ReadOnly) throw new ArgumentException("Invalid workflow.");
                if (entry["arguments"] != null && entry["arguments"] is not JObject) throw new ArgumentException("Expected an arguments object.");
                var args = (JObject?)entry["arguments"] ?? new();
                if (op.Name == "topsolid_export_nc_file")
                {
                    // Network callers supply a leaf name only. They cannot select a share,
                    // executable extension, existing file or arbitrary path on the CAD PC.
                    var leaf = Text(args, "fileName");
                    if (!System.Text.RegularExpressions.Regex.IsMatch(leaf, @"\A[A-Za-z0-9_-]{1,100}\.(nc|tap|iso|cnc)\z",
                        System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant)
                        || System.Text.RegularExpressions.Regex.IsMatch(leaf, @"\A(CON|PRN|AUX|NUL|COM[0-9]|LPT[0-9])\.",
                            System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant))
                        throw new ArgumentException("Provide a new NC file name without a path, using .nc, .tap, .iso or .cnc.");
                    var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "TopSolid MCP", "Exports");
                    var destination = Path.Combine(folder, leaf);
                    if (!Directory.Exists(folder) || File.Exists(destination) || Directory.Exists(destination) ||
                        (File.GetAttributes(folder) & FileAttributes.ReparsePoint) != 0)
                        throw new ArgumentException("Create the local Exports folder and choose a new file name.");
                    args = (JObject)args.DeepClone();
                    args["fileName"] = destination;
                }
                steps.Add(new Step(op, args));
            }
            bool writes = steps.Any(x => !x.Op.ReadOnly);
            if (writes && steps.Count > 1)
            {
                var docs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var s in steps)
                    if (s.Op.Name is not ("topsolid_set_parameter_values" or "topsolid_set_parameter_value") || !docs.Add(Text(s.Args, "documentId")))
                        throw new ArgumentException("Batch writes support independent parameter edits on distinct documents only.");
            }
            if (!writes) return await Execute(steps, client, partial, cancel);
            string id = Text(input, "requestId");
            if (id.Length > 80) throw new ArgumentException("requestId is too long.");
            var key = (client.TokenHash, id);
            var fingerprint = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
                System.Text.Encoding.UTF8.GetBytes(name + "\n" + input.ToString(Formatting.None))));
            JObject Retrieve(Job prior) => prior.Fingerprint == fingerprint ? Outcome(prior) :
                Content(new { message = "requestId already belongs to a different request. Check its status." }, true);
            if (jobs.TryGetValue(key, out var prior)) return Retrieve(prior);
            foreach (var row in jobs)
                if (row.Value.Response.Task.IsCompleted && row.Value.Created < DateTime.UtcNow.AddHours(-1)) jobs.TryRemove(row.Key, out _);
            if (jobs.Count >= 256) throw new ArgumentException("Request history full. Wait before starting another change.");
            var current = new Job(fingerprint, DateTime.UtcNow, new(TaskCreationOptions.RunContinuationsAsynchronously));
            if (!jobs.TryAdd(key, current)) return Retrieve(jobs[key]);
            _ = Complete(current, steps, client, partial, stopping);
            await Task.WhenAny(current.Response.Task, Task.Delay(TimeSpan.FromSeconds(2), cancel));
            return Outcome(current);
        }
        catch (Exception ex) when (ex is ArgumentException or OverflowException or FormatException or InvalidCastException)
        { return Content(new { message = ex.Message }, true); }
    }

    static JObject Outcome(Job job) => job.Response.Task.IsCompletedSuccessfully ? job.Response.Task.Result :
        Content(new { state = "pending", message = "Check topsolid_status with the original requestId." });

    async Task Complete(Job job, List<Step> steps, Client client, bool partial, CancellationToken cancel)
    {
        try { job.Response.SetResult(await Execute(steps, client, partial, cancel)); }
        catch (Exception) { job.Response.TrySetResult(Content(new { state = "uncertain", message = "Inspect the target. Do not replay." }, true)); }
    }

    sealed record Step(Operation Op, JObject Args)
    {
        public string? Token;
        public JObject Row = new() { ["id"] = Op.Name, ["state"] = "unattempted" };
        public JObject Parameters() => new() { ["name"] = Op.Name, ["arguments"] = Args };
    }

    async Task<JObject> Execute(List<Step> steps, Client client, bool partial, CancellationToken cancel)
    {
        if (!await queue.WaitAsync(TimeSpan.FromSeconds(15), cancel)) return Content(new { message = "Worker busy. Nothing dispatched." }, true);
        try
        {
            var preview = new JArray();
            var affected = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            bool confirm = false, rejected = false;
            foreach (var s in steps.Where(x => !x.Op.ReadOnly))
            {
                cancel.ThrowIfCancellationRequested();
                try
                {
                    var proposal = await worker.Request("topsolid/prepare", s.Parameters());
                    s.Token = Text(proposal, "confirmationToken");
                    if (steps.Count > 1 && (proposal["target"]?["affectedDocuments"] is not JArray group ||
                        group.Count == 0 || group.Any(d => d is not JObject doc || !affected.Add(Text(doc, "documentId")))))
                        return Content(new { message = "Overlapping or unknown synchronized document groups. Nothing changed." }, true);
                    proposal.Remove("confirmationToken");
                    preview.Add(proposal);
                    confirm |= client.Decide(s.Op) == Decision.Confirm;
                }
                catch (WorkerError ex)
                {
                    rejected = true;
                    s.Row["state"] = "skipped";
                    s.Row["error"] = ex.Message;
                }
            }
            JObject Report() => Content(new { items = steps.Select(x => x.Row) }, steps.Any(x => (string?)x.Row["state"] != "completed"));
            if (rejected && !partial) return Report();
            if (confirm)
            {
                using var expiry = CancellationTokenSource.CreateLinkedTokenSource(cancel);
                expiry.CancelAfter(TimeSpan.FromSeconds(90));
                var summary = new JObject
                {
                    ["client"] = client.Name,
                    ["partial"] = partial,
                    ["changes"] = preview,
                    ["skipped"] = new JArray(steps.Where(x => x.Token == null).Select(x => x.Row))
                };
                if (!await approve(summary.ToString(), expiry.Token).WaitAsync(expiry.Token))
                    return Content(new { message = "Approval declined. No changes made." }, true);
            }
            foreach (var step in steps)
            {
                if (!step.Op.ReadOnly && step.Token == null) continue;
                if (cancel.IsCancellationRequested || client.Decide(step.Op) == Decision.Deny) break;
                var args = step.Parameters();
                if (step.Token != null) args["_meta"] = new JObject { ["confirmationToken"] = step.Token };
                try
                {
                    var result = await worker.Request("tools/call", args);
                    bool error = (bool?)result["isError"] != false;
                    step.Row["state"] = error ? step.Op.ReadOnly ? "failed" : "uncertain" : "completed";
                    log($"{client.Name}  {step.Op.Name}  {step.Row["state"]}");
                    if (step.Op.Name == "topsolid_get_status" && !error)
                    {
                        var status = JObject.Parse((string)result["content"]![0]!["text"]!);
                        Volatile.Write(ref version, (int?)status["hostVersion"] ?? 0);
                    }
                    if (steps.Count == 1 && step.Op.ReadOnly) return result;
                    step.Row["content"] = result["content"];
                    if (error && !step.Op.ReadOnly) break;
                }
                catch (WorkerError ex)
                {
                    step.Row["state"] = step.Op.ReadOnly ? "failed" : "uncertain";
                    step.Row["error"] = ex.Message;
                    if (!step.Op.ReadOnly) break;
                }
                catch (Exception)
                {
                    step.Row["state"] = step.Op.ReadOnly ? "failed" : "uncertain";
                    break;
                }
            }
            return Report();
        }
        catch (OperationCanceledException) { return Content(new { message = "Cancelled before dispatch." }, true); }
        finally
        {
            try
            {
                var unused = new JArray(steps.Where(s => s.Token != null && (string?)s.Row["state"] == "unattempted").Select(s => s.Token));
                if (unused.Count != 0) await worker.Request("topsolid/discard", new JObject { ["tokens"] = unused });
            }
            catch (IOException) { }
            catch (WorkerError) { }
            finally { queue.Release(); }
        }
    }

    public async Task Drain() { await queue.WaitAsync(); queue.Release(); }
}
