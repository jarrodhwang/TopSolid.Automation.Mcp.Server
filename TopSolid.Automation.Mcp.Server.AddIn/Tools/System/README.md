# System

Registered tools:

- `topsolid_get_status` — inspection/reference.
- `topsolid_get_object_model` — inspection/reference.
- `topsolid_get_capabilities` — inspection/reference.
- `topsolid_search_api_reference` — inspection/reference.
- `topsolid_get_api_reference` — inspection/reference.

See the [current tool catalog](../../../docs/automation/TOOL-CATALOG.md), [Automation working model](../../../docs/automation/WORKING-MODEL.md) and root [validation report](../../../VALIDATION.md).

API help concerns Automation, not ADS. Search is offline, ranks exact names first and returns one row per matching article with `matchingSymbols` and `resultUnit=article`. Follow `nextOffset` for more articles. Read the returned symbol through `topsolid_get_api_reference`; its `nextOffset` is a character offset within that article. `implementedTools` identifies declared bindings, not runtime validation or permission to execute.

`topsolid_get_capabilities` derives counts/categories from registration and includes the loaded SDK version and shared workflow rules. Object-model and reference tools declare `topsolid/offline=true`; the modeling guide also declares this in its Design3D category. Offline reference tools never pass through the host version gate.

## Focused capability discovery

Calling `topsolid_get_capabilities` with no arguments preserves the complete overview. Supplying any optional argument returns a bounded `items` page with `total`, `offset`, `limit`, `hasMore` and `nextOffset`. The default page size is 25 and maximum is 100. Filters combine:

| Argument | Meaning |
|---|---|
| `query` | All whitespace-separated words must match the name, description or category; case insensitive. |
| `category` | Exact category or parent; `Cam` includes `Cam/Operation`, `Cam/Nc`, etc. |
| `domain` | `cad`, `cam` or `shared`, using the same metadata as Studio context preferences. |
| `includeShared` | Defaults to true for CAD/CAM queries so common PDM, documents, entities and parameters remain discoverable. Use false for a focused domain inventory. |
| `readOnly` | true for inspection/reference tools, false for confirmed actions. |
| `offline` | true for tools that require no TopSolid connection. |

Example: `{"domain":"cam","includeShared":false,"readOnly":true,"limit":10}`. Continue with the same filters and returned `nextOffset`. Each row includes its category, domain, description, confirmation/offline flags and declared minimum host version. No tool is executed and no module/license availability is inferred by discovery. All tools advertise `topsolid/domain` in MCP metadata; this is a preference, never an authorization boundary.
