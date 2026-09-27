using System;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using TopSolid.Kernel.Automating;

namespace TopSolid.Automation.Mcp.Server.AddIn.Tools
{
    // Cache native conversion metadata per read batch, including offset units such as temperature.
    internal sealed class CamParameterUnits
    {
        private readonly IUnits units;
        private readonly Dictionary<string, JObject> cache = new Dictionary<string, JObject>();
        internal CamParameterUnits(IUnits units) { this.units = units; }
        internal JObject Read(JObject row)
        {
            if (!Enum.TryParse((string)row["unitType"], out UnitType type) || type == UnitType.None) return null;
            var symbol = (string)row["unitSymbol"];
            var key = type + ":" + symbol;
            if (cache.TryGetValue(key, out var cached)) return cached == null ? null : (JObject)cached.DeepClone();
            var index = string.IsNullOrWhiteSpace(symbol) ? -1 : units.SearchUnit(type, symbol);
            if (index < 0) {
                var preferred = type == UnitType.Length ? "mm" : type == UnitType.Angle ? "deg" : type == UnitType.Velocity ? "mm/min" :
                    type == UnitType.AngularVelocity ? "rpm" : type == UnitType.ToothFeedRate ? "mm/tooth" : type == UnitType.AngularFeedRate ? "mm/rev" :
                    type == UnitType.Pressure ? "bar" : null;
                if (preferred != null) index = units.SearchUnit(type, preferred);
            }
            if (index < 0) index = units.GetUnitCount(type) > 0 ? 0 : -1;
            if (index < 0) { cache[key] = null; return null; }
            var offset = units.ConvertFromSI(type, index, 0);
            var scale = units.ConvertFromSI(type, index, 1) - offset;
            if (double.IsNaN(scale) || double.IsInfinity(scale) || scale <= 0 || double.IsNaN(offset) || double.IsInfinity(offset) ||
                !ParameterValueInput.Close(units.ConvertFromSI(type, index, 2), offset + 2 * scale) ||
                !ParameterValueInput.Close(units.ConvertToSI(type, index, offset + 2 * scale), 2))
                throw new InvalidOperationException("The native unit did not provide a reversible affine conversion; keep SI display.");
            var result = new JObject { ["symbol"] = units.GetUnitSymbol(type, index), ["scale"] = scale, ["offset"] = offset };
            cache[key] = result; return (JObject)result.DeepClone();
        }
    }
}
