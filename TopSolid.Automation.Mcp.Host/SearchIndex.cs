using System.Text.RegularExpressions;
using Newtonsoft.Json.Linq;

namespace TopSolid.Automation.Mcp.Host;

public sealed class SearchIndex
{
    readonly Dictionary<string, List<(Operation Tool, int Count, int Length)>> postings = new(StringComparer.Ordinal);
    readonly Dictionary<string, Operation> names;
    readonly double meanLength;
    static readonly Dictionary<string, string> Aliases = new()
    {
        ["topsolid_list_parameter_values"] = "dimensions thickness width compare parameters",
        ["topsolid_set_parameter_values"] = "modify dimensions width thickness change batch",
        ["topsolid_list_cam_operation_summaries"] = "machining recalculation stale operations update",
        ["topsolid_list_document_summaries"] = "modified unsaved dirty documents open files",
        ["topsolid_inspect_pdm_objects"] = "ownership owner project files",
        ["topsolid_list_assembly_occurrences"] = "assembly components instances",
        ["topsolid_list_shape_summaries"] = "solid volume bodies geometry",
        ["topsolid_list_drafting_views"] = "drawing views",
        ["topsolid_read_sketch2d_geometry"] = "closed sketch profiles geometry",
        ["topsolid_list_cam_tools"] = "cutters machining tools",
        ["topsolid_get_status"] = "connection available version",
        ["topsolid_get_document_references"] = "dependencies links",
        ["topsolid_get_template_projects"] = "project templates",
        ["topsolid_list_parameters"] = "family parameters",
        ["topsolid_check_in_pdm_objects"] = "checkin publish project",
        ["topsolid_get_active_document"] = "current edited document"
    };

    static string[] Words(string s) => Regex.Split(Regex.Replace(s, @"([a-z])([A-Z])", "$1 $2").ToLowerInvariant(), @"[^\p{L}\p{N}]+")
        .Where(x => x.Length > 0 && x != "topsolid").ToArray();

    public SearchIndex(IEnumerable<Operation> tools)
    {
        names = tools.ToDictionary(o => o.Name, StringComparer.Ordinal);
        int total = 0;
        foreach (var op in names.Values)
        {
            string text = $"{op.Name} {op.Name} {op.Category} {Aliases.GetValueOrDefault(op.Name)} {op.Schema["description"]}";
            var terms = Words(text);
            total += terms.Length;
            foreach (var g in terms.GroupBy(w => w))
            {
                if (!postings.TryGetValue(g.Key, out var entries)) postings[g.Key] = entries = [];
                entries.Add((op, g.Count(), terms.Length));
            }
        }
        meanLength = Math.Max(1, total / (double)Math.Max(1, names.Count));
    }

    public Operation? Find(string id, Client client, int version) =>
        names.TryGetValue(id, out var op) && Visible(op, client, version) ? op : null;

    static bool Visible(Operation op, Client client, int version) =>
        (version == 0 || version >= op.Minimum || op.Category == "System" || (bool?)op.Schema["_meta"]?["topsolid/offline"] == true)
        && client.Decide(op) != Decision.Deny;

    public JArray Query(string query, Client client, int version, int offset = 0, int limit = 5)
    {
        if (query.Length > 256 || offset < 0 || limit is < 1 or > 20) throw new ArgumentException("Invalid search bounds.");
        var scores = new Dictionary<Operation, double>();
        if (Find(query, client, version) is Operation exact) scores[exact] = 10000;
        foreach (string word in Words(query).Distinct())
        {
            if (!postings.TryGetValue(word, out var rows)) continue;
            var idf = Math.Log(1 + (names.Count - rows.Count + 0.5) / (rows.Count + 0.5));
            foreach (var (op, tf, length) in rows)
            {
                if (!Visible(op, client, version)) continue;
                var weight = op.Name.Contains(word, StringComparison.Ordinal) ||
                    (Aliases.TryGetValue(op.Name, out var aliases) && aliases.Split(' ').Contains(word)) ? 3 : 1;
                scores[op] = scores.GetValueOrDefault(op) + weight * idf * tf * 2.2 / (tf + 1.2 * (0.25 + 0.75 * length / meanLength));
            }
        }
        return JArray.FromObject(scores.OrderByDescending(pair => pair.Value).ThenBy(pair => pair.Key.Name, StringComparer.Ordinal)
            .Skip(offset).Take(limit).Select(pair => new
            {
                id = pair.Key.Name,
                category = pair.Key.Category,
                description = (string?)pair.Key.Schema["description"],
                permission = client.Decide(pair.Key).ToString(),
                minimumVersion = pair.Key.Minimum,
                availability = version == 0 ? "host not verified" : "module checked on call"
            }));
    }
}
