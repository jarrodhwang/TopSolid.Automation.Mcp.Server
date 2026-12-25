using System;
using System.IO;
using System.Linq;
using System.Reflection;
using Newtonsoft.Json;
using TopSolid.Automation.Mcp.Contracts;

namespace TopSolid.Automation.Mcp.Server.AddIn
{
    internal static class InstalledSdk
    {
        internal static void Configure()
        {
            // Developer builds already contain the selected SDK. Public builds resolve
            // all vendor dependencies from one installed SDK in Program Files.
            if (File.Exists(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "TopSolid.Kernel.Automating.dll"))) return;
            var root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "TOPSOLID");
            if (!Directory.Exists(root)) return;
            var requested = Environment.GetEnvironmentVariable(TopSolidConnectionOptions.EnvironmentName);
            var target = string.IsNullOrEmpty(requested) ? null : JsonConvert.DeserializeObject<TopSolidConnectionOptions>(requested);
            var expected = target?.ExpectedVersion;
            if (string.IsNullOrEmpty(expected) && (target == null || target.Mode == "local" && target.Selection == "auto"))
            {
                var candidates = Automation.TopSolidInstances.Discover();
                if (candidates.Count == 1) expected = candidates[0].Version;
            }
            var folder = Directory.GetDirectories(root, "TopSolid *")
                .Select(d => new { Path = Path.Combine(d, "bin"), Version = Parse(Path.GetFileName(d).Substring(9)) })
                .Where(d => d.Version >= new Version(7,16) && File.Exists(Path.Combine(d.Path,"TopSolid.Kernel.Automating.dll")))
                .OrderByDescending(d => d.Version.ToString() == expected)
                .ThenByDescending(d => d.Version).FirstOrDefault();
            if (folder == null) return;
            AppDomain.CurrentDomain.AssemblyResolve += (_, e) =>
            {
                var name = new AssemblyName(e.Name).Name;
                if (string.IsNullOrEmpty(name) || name != Path.GetFileName(name) || name.EndsWith(".resources",StringComparison.OrdinalIgnoreCase)) return null;
                var file = Path.Combine(folder.Path, name + ".dll");
                return File.Exists(file) ? Assembly.LoadFrom(file) : null;
            };
        }
        private static Version Parse(string s) => Version.TryParse(s, out var version) ? version : new Version();
    }
}
