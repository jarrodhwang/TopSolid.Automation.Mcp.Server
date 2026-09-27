using System;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using Microsoft.Win32.SafeHandles;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using TopSolid.Automation.CamInterop;
using TopSolid.Kernel.Automating;
using TopSolid.Cam.NC.Kernel.Automating;

namespace TopSolid.Automation.Mcp.Server.AddIn.Automation
{
    internal static class CamParameterBridge
    {
        private static DateTime retryAfter; private static int unavailableProcess;
        internal static void Enrich(ElementExId operation, JArray rows)
        {
            if (!operation.IsCreated || rows.Count == 0) return;
            var pid = TopSolidHost.Application.ProcessId;
            if (pid == unavailableProcess && DateTime.UtcNow < retryAfter) { Unavailable(rows); return; }
            try {
                var result = Call(new JObject { ["parameterAction"] = "inspect", ["operation"] = CamNativeValueCodec.Encode(operation.ElementId), ["names"] = new JArray(rows.Select(r => r["name"])) });
                if (result["items"] is not JArray details || details.Count != rows.Count) throw new InvalidDataException("Incomplete native parameter response.");
                for (var i = 0; i < rows.Count; i++) {
                    if ((string)details[i]["name"] != (string)rows[i]["name"]) throw new InvalidDataException("Native parameter identity mismatch.");
                    var detail = (JObject)details[i];
                    ((JObject)rows[i]).Merge(details[i]);
                    if ((bool?)rows[i]["nativeEditSupported"] == true && (bool?)rows[i]["readOnly"] == false) rows[i]["editSupported"] = true;
                }
                unavailableProcess = 0;
            } catch (Exception ex) when (ex is IOException || ex is TimeoutException || ex is ObjectDisposedException || ex is InvalidOperationException || ex is JsonException || ex is ArgumentException) {
                unavailableProcess = pid; retryAfter = DateTime.UtcNow.AddSeconds(15); Unavailable(rows);
            }
        }
        private static void Unavailable(JArray rows)
        {
            foreach (var row in rows.OfType<JObject>().Where(r => (string)r["valueType"] is "Element" or "Geometry" or "Unclassified" or "Untyped")) {
                row["nativeEditSupported"] = false; row["nativeEditorStatus"] = "bridgeUnavailable";
            }
        }
        internal static JObject Inspect(ElementExId operation, string name)
        {
            var result = Call(new JObject { ["parameterAction"] = "inspect", ["operation"] = CamNativeValueCodec.Encode(operation.ElementId), ["names"] = new JArray(name) });
            if (result["items"] is not JArray { Count: 1 } rows || (string)rows[0]["name"] != name) throw new InvalidDataException("Native parameter identity mismatch.");
            return (JObject)rows[0];
        }
        internal static JObject Call(JObject request)
        {
            var pid = TopSolidHost.Application.ProcessId; request = (JObject)request.DeepClone(); request["version"] = 1;
            using (var pipe = new NamedPipeClientStream(".", "StudioCamPreview-" + pid, PipeDirection.InOut))
            using (var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(35)))
            using (deadline.Token.Register(() => pipe.Dispose())) {
                pipe.Connect(250);
                if (!GetNamedPipeServerProcessId(pipe.SafePipeHandle, out var actual) || actual != pid) throw new IOException("Native CAM host identity mismatch.");
                var bytes = Encoding.UTF8.GetBytes(request.ToString(Formatting.None));
                if (bytes.Length > 256 * 1024) throw new ArgumentException("Reduce the selection size.");
                using (var writer = new BinaryWriter(pipe, Encoding.UTF8, true)) { writer.Write(bytes.Length); writer.Write(bytes); writer.Flush(); }
                using (var reader = new BinaryReader(pipe, Encoding.UTF8, true)) {
                    var size = reader.ReadInt32(); if (size < 2 || size > 4 * 1024 * 1024) throw new InvalidDataException("Invalid parameter response size.");
                    var output = reader.ReadBytes(size); if (output.Length != size) throw new EndOfStreamException();
                    using (var json = new JsonTextReader(new StringReader(Encoding.UTF8.GetString(output))) { MaxDepth = 20 }) {
                        var result = JObject.Load(json, new JsonLoadSettings { DuplicatePropertyNameHandling = DuplicatePropertyNameHandling.Error });
                        if (json.Read() || (string)result["status"] != "ready") throw new InvalidOperationException((string)result["reason"] ?? "Native CAM parameter service unavailable.");
                        if ((int?)result["version"] != 1 || (string)result["hostVersion"] != typeof(TopSolidHost).Assembly.GetName().Version.ToString()) throw new InvalidDataException("Native CAM parameter SDK/protocol mismatch.");
                        return result;
                    }
                }
            }
        }
        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GetNamedPipeServerProcessId(SafePipeHandle handle, out int processId);
    }
}
