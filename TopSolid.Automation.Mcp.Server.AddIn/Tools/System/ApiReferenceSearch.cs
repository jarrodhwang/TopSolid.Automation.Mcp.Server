using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace TopSolid.Automation.Mcp.Server.AddIn.Tools
{
    // Search only the in-memory symbol index. Article IO happens after the user
    // selects a result, never once per symbol or once per tool binding.
    internal sealed class ApiReferenceSearch
    {
        private readonly Symbol[] symbols;

        internal ApiReferenceSearch(IEnumerable<JObject> entries)
        {
            symbols = entries.Select(e => new Symbol(e)).ToArray();
        }

        internal IEnumerable<Match> Find(string query, string module)
        {
            var words = (query ?? "").Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
            if (words.Length == 0) throw new ArgumentException("Provide at least one API name or search word.");
            var exact = query.Trim();
            return symbols.Where(s => (module == null || s.Module == module) &&
                    words.All(w => s.Uid.IndexOf(w, StringComparison.OrdinalIgnoreCase) >= 0))
                .Select(s => new { Symbol = s, Rank = s.Rank(exact) })
                .OrderBy(s => s.Rank).ThenBy(s => s.Symbol.Head, StringComparer.Ordinal)
                .ThenBy(s => s.Symbol.Uid.Length).ThenBy(s => s.Symbol.Uid, StringComparer.Ordinal)
                // Signature and overload-family xrefs share a page. Return that
                // page once, keeping the best matching exact symbol as its key.
                .GroupBy(s => s.Symbol.Href, StringComparer.Ordinal)
                .Select(g => new Match(g.First().Symbol.Entry, g.Count()));
        }

        internal sealed class Match
        {
            internal Match(JObject entry, int matchingSymbols) { Entry = entry; MatchingSymbols = matchingSymbols; }
            internal JObject Entry { get; }
            internal int MatchingSymbols { get; }
        }

        private sealed class Symbol
        {
            internal Symbol(JObject entry)
            {
                Entry = entry;
                Uid = (string)entry["uid"];
                Href = (string)entry["href"];
                var signature = Uid.IndexOf('(');
                Head = (signature < 0 ? Uid : Uid.Substring(0, signature)).TrimEnd('*');
                var parts = Href.Split('/');
                Module = parts.Length > 1 ? parts[1] : "";
            }
            internal JObject Entry { get; }
            internal string Uid { get; }
            internal string Href { get; }
            internal string Head { get; }
            internal string Module { get; }
            internal int Rank(string query)
            {
                if (string.Equals(Uid, query, StringComparison.OrdinalIgnoreCase)) return 0;
                if (string.Equals(Head, query, StringComparison.OrdinalIgnoreCase)) return 1;
                if (Head.EndsWith("." + query, StringComparison.OrdinalIgnoreCase)) return 2;
                return 3;
            }
        }
    }
}
