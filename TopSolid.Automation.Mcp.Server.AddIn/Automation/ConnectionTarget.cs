using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;
using TopSolid.Automation.Mcp.Contracts;
using TopSolid.Kernel.Automating;

namespace TopSolid.Automation.Mcp.Server.AddIn.Automation
{
    internal sealed class ConnectionTargetException : InvalidOperationException
    {
        internal string Code { get; }
        internal ConnectionTargetException(string code, string message) : base(message) { Code = code; }
    }

    internal sealed class ConnectionTarget
    {
        internal readonly TopSolidConnectionOptions Options;
        private TopSolidInstanceInfo pinned;
        private int connectedProcessId;

        internal ConnectionTarget(TopSolidConnectionOptions options) { Options = options; options.Validate(); }
        internal static TopSolidConnectionOptions FromEnvironment()
        {
            var json = Environment.GetEnvironmentVariable(TopSolidConnectionOptions.EnvironmentName);
            if (json != null && json.Length > 8192) throw new ArgumentException("Connection settings are too large.");
            var result = json == null ? new TopSolidConnectionOptions() : JsonConvert.DeserializeObject<TopSolidConnectionOptions>(json);
            if (result == null) throw new ArgumentException("Missing connection settings.");
            result.Validate(); return result;
        }
        internal void Configure()
        {
            if (Options.Mode == "tcp") { TopSolidHost.DefineConnection(Options.Host, Options.Port, null, 0); return; }
            if (Options.Mode != "local") throw new InvalidOperationException("HTTPS requires the gateway relay.");
            if (Options.Selection == "pipe") TopSolidHost.PipeName = Options.PipeName;
            else
            {
                var candidates = TopSolidInstances.Discover();
                if (pinned == null) pinned = SelectTarget(Options, candidates);
                if (!candidates.Any(i => i.ProcessId == pinned.ProcessId && i.StartTimeUtcTicks == pinned.StartTimeUtcTicks))
                    throw new ConnectionTargetException("exited", "The selected instance has exited. Refresh the instance list and select it again.");
                if (!pinned.Supported) throw new ConnectionTargetException("unsupported", "These tools require TopSolid 7.16 or newer. Older versions are shown for identification only.");
                TopSolidHost.PipeName = pinned.PipeKnown && pinned.PipeName.Length > 0 ? pinned.PipeName : null;
            }
            TopSolidHost.DefineConnection(null, 0, null, 0);
        }

        internal static TopSolidInstanceInfo SelectTarget(TopSolidConnectionOptions options, IReadOnlyList<TopSolidInstanceInfo> candidates)
        {
            var matches = candidates.Where(i => options.Selection == "instance"
                ? i.ProcessId == options.ProcessId && i.StartTimeUtcTicks == options.StartTimeUtcTicks
                : options.ExpectedVersion.Length == 0 || i.Version == options.ExpectedVersion).ToList();
            if (matches.Count != 1)
                throw new ConnectionTargetException("selection", "Refresh the instance list and select one running TopSolid instance.");
            return matches[0];
        }

        internal void Verify(int processId, int version)
        {
            if ((pinned != null && processId != pinned.ProcessId) || (Options.Mode == "tcp" && Options.ProcessId > 0 && processId != Options.ProcessId) ||
                (connectedProcessId != 0 && processId != connectedProcessId))
                throw new ConnectionTargetException("differentInstance", "A different TopSolid instance answered. Configure a unique -pipeName or Automation TCP port for the selected instance.");
            var text = version / 100000000 + "." + version / 1000000 % 100;
            if (Options.ExpectedVersion.Length > 0 && Options.ExpectedVersion != text)
                throw new ConnectionTargetException("wrongVersion", "The connected TopSolid version does not match the selected version.");
            connectedProcessId = processId;
        }
    }
}
