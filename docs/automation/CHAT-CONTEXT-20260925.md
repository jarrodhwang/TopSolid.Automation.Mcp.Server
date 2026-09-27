# Main chat, CAD/CAM context and MCP discovery — 2026-09-25

This pass focuses on the main chat and CAD/CAM context controls, following the [Automation API review](REVIEW-20260925.md). It uses the TopSolid Automation integration, not ADS API. Existing work in the checkout was preserved.

## Operator behavior

- The existing `+` menu keeps Files, CAD and CAM selectors. CAD/CAM indicators beside the permission control appear when those modes are active and hide when off, as before this pass. The two settings remain independent and persist through new chats and settings reloads.
- The Add menu and active composer indicators reflect the same settings. Context is a tool preference; it never switches native CAD/CAM stages, connects MCP, executes a tool or changes the permission policy. Busy requests and attachment loading disable context changes.
- Starter prompts use current document, sketch creation, CAM operations, projects and available tools according to the context. Clicking one fills the draft; the operator sends it explicitly.
- Send is enabled for a nonblank draft or an attachment. Removing the last attachment, loading files, starting work and completing work all update the same composer state. Drafting the next message during work remains possible.
- An empty model selector now reads “Select a model.” Long selected names use an ellipsis with the full model name in the tooltip. The composer remains usable at the 760-pixel minimum width in both themes; new strings follow the existing localization/fallback system.

## Tool discovery contract

All 199 registered tools now advertise `topsolid/domain`: `cad`, `cam` or `shared`. The shared contract class owns category mapping. PDM, documents, entities, parameters, system and license tools remain shared; CAM categories and Tooling belong to CAM; design/sketch/assembly/drafting/CAE/electrode categories belong to CAD. These are discovery preferences, not exclusive technical capabilities.

Studio uses the metadata to prioritize domain inspection tools after explicit request matches and curated workflow tools. Older servers fall back to the same category mapping. Both domains remain selectable through local schema discovery, with the existing cloud/local schema budgets and confirmation rules intact. Context alone does not prioritize arbitrary writes.

`topsolid_get_capabilities` supports composable `query`, `category`, `domain`, `includeShared`, `readOnly` and `offline` filters plus `offset`/`limit`. Any argument requests a page, default 25 and maximum 100, ordered by exact tool name with `nextOffset`. With no arguments it preserves the existing complete overview and workflows. CAD/CAM queries include common tools by default. Discovery runs without a host connection and does not establish module or license availability. See the [System tool guide](../../TopSolid.Automation.Mcp.Server.AddIn/Tools/System/README.md) and [generated catalog](TOOL-CATALOG.md).

## Validation

| Check | Result |
|---|---|
| Full solution, Release, `--no-restore` | Passed with 0 warnings and 0 errors. |
| Studio, Debug, `--no-restore`, isolated output | Passed with 0 warnings and 0 errors. The normal Debug destination is held open by the running Studio process. |
| Full server regression executable | 16,480 checks passed; includes every registered domain, offline filtering, combined filters, schema rejection and complete deterministic pagination. |
| Studio default regression suite | 59/59 groups passed, including context prioritization, older server fallback, schema budgets, cross-domain discovery and confirmation preservation. |
| Focused WPF harness, `--cam-colors-ui` | The earlier run checked the temporary always-visible UI. The harness now asserts Add-menu selection and hidden inactive indicators; it was not rerun after this correction. |
| Configured Debug MCP executable, offline protocol harness | 2,672 checks passed, including filtered capabilities, legacy response shape and unchanged unapproved-write rejection. |
| Offline catalog generator | Five tests passed; regenerated from current MCP discovery and checked for drift. |

The configured MCP copy was rebuilt and tested at `TopSolid.Automation.AI.Studio/bin/Debug/net10.0-windows/McpServer/TopSolid.Automation.Mcp.Server.AddIn.exe`. The harness uses temporary settings and verified that the user's settings file was unchanged. The earlier light, dark and Korean renders show the temporary always-visible selector design and are stale; they do not represent the restored context UI. Test logs are under `artifacts/automation-review-20260925`.

These are offline protocol/regression tests and offscreen WPF renders, not an interactive user-session or screen-reader certification. No live model inference, TopSolid document mutation, CAM calculation or NC generation was performed. An already running Studio must restart to load the rebuilt UI; no process was terminated by this pass.

## Practical quality review

| Quality | Improvement and trade-off |
|---|---|
| Functional suitability | UI context state and discovery agree; shared tools remain available across CAD/CAM workflows. Domain metadata describes preference, not runtime capability. |
| Reliability | One composer-state update covers draft, attachment and operation transitions. Persistence failure restores the saved toggle state through the existing error path. |
| Performance | Focused discovery returns only requested pages without host calls; Studio retains its schema limits. The no-argument overview remains larger for compatibility. No comparative latency benchmark is claimed. |
| Maintainability | Category mapping is shared by server and client. The generated inventory includes domains without rewriting authored guides. |
| Compatibility | Optional query arguments and metadata are additive; existing empty-argument callers retain the overview. Older server metadata still works in Studio. |
| Security | Context metadata cannot grant permissions or execute actions. Existing confirmation, exact identity and transaction checks remain in force. |
| Usability | Independent menu check states, active indicators, localized prompts and an identifiable model selector improve chat use while retaining the original context controls. |
| Portability | Runtime remains Windows/WPF/TopSolid dependent. Offline catalog generation needs Python only; unsupported UI translations use the existing language fallback. |

For quality in use, visible state and appropriate starter prompts improve task effectiveness and reduce navigation effort. Stable drafts and predictable controls improve the experience. Preserved permission and native-stage boundaries reduce operational risk. Validation covers offline startup, narrow windows, themes, language settings, older server metadata and local/cloud schema budgets; live devices and all installed host/module combinations remain outside this evidence.
