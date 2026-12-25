# TopSolid Automation MCP and AI Studio

**0.6.0 · Windows x64 · [MIT](LICENSE)**

Connect an MCP client to TopSolid on this PC or a private LAN or VPN. The standalone tray manager serves Streamable HTTP over HTTPS. AI Studio can also run independently with its own local stdio worker. Both use the licensed TopSolid installation in your Windows session.

[Install and configure clients](docs/HTTPS-SETUP.md) · [Version matrix and release notes](docs/RELEASE-0.6.0.md) · [Third-party notices](THIRD-PARTY-NOTICES.md)

## Install 0.6.0

[Download the Windows x64 installer](https://github.com/jarrodhwang/TopSolid.Automation.Mcp.Server/releases/download/v0.6.0/TopSolid-Automation-MCP-0.6.0-x64.msi) or [view the v0.6.0 release and checksums](https://github.com/jarrodhwang/TopSolid.Automation.Mcp.Server/releases/tag/v0.6.0). This evaluation build is unsigned. The build commands below produce the same set of files in `artifacts/release/0.6.0/`.

| File | Use |
| --- | --- |
| `TopSolid-Automation-MCP-0.6.0-x64.msi` | One installer with selectable **MCP Server and tray manager** and **AI Studio** features. Each includes its worker. |
| `SHA256SUMS.txt` | Compare the installer hash with `Get-FileHash .\TopSolid-Automation-MCP-0.6.0-x64.msi -Algorithm SHA256` before installation. |
| `HTTPS-SETUP.md`, `RELEASE-0.6.0.md` | Certificates, client configurations, first queries, upgrade and uninstall instructions, qualification limits |
| `LICENSE`, `THIRD-PARTY-NOTICES.md` | MIT terms for original code by snowfox and notices for dependencies |

1. Install licensed TopSolid, .NET Framework 4.8 and the x64 .NET 10 Desktop Runtime. For MCP Server also install ASP.NET Core Runtime 10 x64. The installer supplies no vendor SDK or licenses.
2. Run the MSI, select either component or both, and start TopSolid. Wait for startup to complete.
3. Open **TopSolid MCP Server Manager** from Start. Choose the running instance and a trusted server certificate with a private key. For local use keep `127.0.0.1` and use a certificate for `localhost`. Private access requires an explicit private IPv4 address, a matching certificate name and a restricted inbound firewall rule. Setup makes no trust or firewall changes.
4. Under **Client permissions**, issue a separate **ReadOnly** credential per client. Save the one-time token in the client environment as `TOPSOLID_MCP_TOKEN`. Click **Save and start**. The manager stores only the token hash. Closing the window keeps the server in the notification area.
5. Configure the client and call `topsolid_get_status`. Confirm the reported process and version, then call `topsolid_list_document_summaries`. Use **Stop and exit** in the tray before upgrading, changing features or uninstalling.

### Development clients

All examples use the endpoint `https://localhost:7443/mcp`. Set the environment variable before launching the client. Follow the linked examples for full configurations.

| Client | Configuration | Local verification |
| --- | --- | --- |
| [Codex](docs/HTTPS-SETUP.md#codex) | Set `url` and `bearer_token_env_var = "TOPSOLID_MCP_TOKEN"` under `[mcp_servers.topsolid]` in config.toml. | Discovery, search and live 7.20 empty-list query passed |
| [Claude Code](docs/HTTPS-SETUP.md#claude-code-and-vs-code-with-github-copilot) | Configure an HTTP server in `.mcp.json` with the Authorization header `Bearer ${TOPSOLID_MCP_TOKEN}`. | MCP health check passed |
| [VS Code with GitHub Copilot](docs/HTTPS-SETUP.md#claude-code-and-vs-code-with-github-copilot) | In `.vscode/mcp.json` use `servers.topsolid`, type `http` and `Bearer ${env:TOPSOLID_MCP_TOKEN}`. | Setup example |
| [Cursor](docs/HTTPS-SETUP.md#cursor) | Add `mcpServers.topsolid` in `.cursor/mcp.json` with the URL and environment-backed Authorization header. | Setup example |
| [Other MCP clients](docs/HTTPS-SETUP.md#other-clients-and-diagnostics) | Use Streamable HTTP with a bearer header and trusted HTTPS. | Loopback protocol tests |

### Find and run operations

The HTTPS client starts with up to **18 schemas**. Use the direct workflows for documents, parameters, shapes, sketches, assemblies, PDM, drafting, machining, CAE, electrodes and WorkManager. For a less common task, call the following tools in order.

1. `topsolid_search` with `{"query":"open documents","limit":5}` ranks operations locally using an inverted index, name matching and task aliases. Results respect permissions and the known host version.
2. `topsolid_describe` with `{"id":"topsolid_sdk_kernel_documents_get_open_documents"}` returns the input schema and required permission.
3. `topsolid_run` with `{"id":"topsolid_sdk_kernel_documents_get_open_documents","arguments":{"limit":5}}` executes that registered inspection.

**Changes** require a fresh `requestId`. Confirm mode shows the exact proposal in the tray. Trusted mode defaults to Deny for each category and can require confirmation or allow specific effects. Check pending changes with `topsolid_status`. Never replay an uncertain result. The tray policy applies to the HTTPS endpoint. Studio retains its own confirmation flow.

**Batches** support up to 16 inspections or independent parameter changes on distinct document groups. Strict preflight blocks changes if preparation fails. Explicit `partial: true` can skip invalid independent edits. Review the [batch examples and failure rules](docs/HTTPS-SETUP.md#workflows). There is no cross-document transaction.

**Compatibility** targets TopSolid 7.16 and newer for connection and core document reads. Most existing tools require 7.18, WorkManager requires 7.19, CAE and Electrode require 7.20 and native modeling requires 7.20.326. The SDK inventory covers five installed versions and 509 generated read bindings on 7.20. The 7.20 live session returned an empty document list. Nonempty document and write qualification remains open. The endpoint exposes compiled operations only. [See the evidence and limitations](docs/RELEASE-0.6.0.md).

## Build and test

Use PowerShell 7, .NET 10 SDK, the .NET Framework 4.8 targeting pack and a local 7.20 SDK. Package restore needs NuGet access or a populated cache. The default SDK folder is `C:\Program Files\TOPSOLID\TopSolid 7.20\bin`. For a custom location pass `-p:TopSolidAutomationDirectory="D:\SDK\TopSolid7.20"` to MSBuild. The installer resolves SDKs from the standard TopSolid installation tree at runtime.

```powershell
dotnet restore .\TopSolid.Automation.Mcp.Server.slnx
dotnet build .\TopSolid.Automation.Mcp.Server.slnx -c Release --no-restore -m:1
& .\TopSolid.Automation.Mcp.Host.Tests\bin\Release\net10.0\TopSolid.Automation.Mcp.Host.Tests.exe
& .\TopSolid.Automation.Mcp.Server.Tests\bin\Release\net48\TopSolid.Automation.Mcp.Server.Tests.exe
& .\TopSolid.Automation.Tests\bin\Release\net10.0-windows\TopSolid.Automation.Tests.exe
# Optional CLI checks with isolated configuration and a temporary certificate
python .\scripts\Test-McpClients.py
# Package with WiX Toolset 3.14, including WixUIExtension
.\installer\Build-Release.ps1 -WixBin 'C:\Tools\wix314'
```

The packaging script builds a fresh distribution, extracts the MSI and verifies each embedded file against its staged hash. The package omits vendor artwork, optional reference data and native preview libraries. Studio previews shown in the historical notes can require additional local resources.

<details>
<summary>Previous Studio releases and screenshots through 0.5.21</summary>

**0.5.21:** CAM tools use native pocket/name/type metadata and preview their referenced tool documents. Native GLB previews preserve surface colors and transparency, including large models; the viewport waits for complete initial geometry and rendered frames before displaying it. Light/dark backgrounds follow the installed TopSolid palette. Native data and regression checks passed; the production English Studio and opened-CAM preview are captured below. [Changes and validation](docs/TOOL-PREVIEW-FIX-20260918.md).

**0.5.20:** List requests automatically open searchable icon dialogs with read-only paging. Direct3D 11 rendering and parallel disk-backed STL tiles support large native previews; the open blade CAM document's 2,777,626 triangles were displayed on the NVIDIA GPU. Operation selection reuses the model and requests an exact-operation toolpath overlay. The installed TopSolid 7.20 API returns empty strings for 3D toolpath points, so this document shows an explicit coordinate-unavailable status; native toolpath display remains blocked. [Behavior, measured validation and remaining limits](docs/LIST-PREVIEW-0.5.20.md).

**0.5.19:** CAM selection cards use native operation names/types even for generic question choices. A larger right-hand tool area shows the actual pocket and definition (for example `T 1 : Ball Nose Mill D10 L25 SD10`) with one of 67 native tool-function icons. Display metadata is read once per distinct tool per page; unavailable tooling stays explicit, and operations without a tool have no tool area.

**0.5.18:** Document selection cards use native part, assembly, drafting, milling/turning and 2D document icons from receipt extensions/types, including when the assistant labels the choices as generic options. Unknown types use a neutral document icon; names and selected identities remain unchanged.

**0.5.17:** Studio verifies the required TopSolid license through the live TopSolid API before creating the main window or contacting an AI provider. Invalid or unverifiable licenses show a themed recovery path; an unavailable host opens the separate connection editor. Connection status opens from the toolbar and shows only compact license verification, active state and expiry information. [Startup rules and test instructions](docs/LICENSE-STARTUP-0.5.17.md).

**0.5.16:** Main-window caption controls match the supplied TopSolid reference: a light gray strip, thin gray minimize/maximize/restore/close glyphs, compact spacing and rounded ends on the dark title band. Other dialogs retain the shared 0.5.15 appearance.

**0.5.15:** Shared TopSolid window chrome, toolbars and controls across approvals, questions, connection status, Developer and error review. Includes native OK/Cancel icons, live custom palettes, narrow selection/preview tabs and clear/reselect recovery. [Dialog behavior and test prompts](docs/DIALOG-THEME-0.5.15.md).

**0.5.14:** TopSolid mouse gestures (Ctrl + right or wheel-button drag to rotate; right drag to pan), neutral gray proposed geometry, thin black feature/silhouette edges and 0.05 mm / 5° preview tessellation. Native STL export supplies explicit precision without changing document settings; WPF keeps the Direct3D hardware path. [Controls, precision, GPU behavior and test prompts](docs/PREVIEW-CONTROLS-0.5.14.md).

**0.5.13:** Approval reviews use flat, grouped facts with compact coordinates and one details disclosure. CAM choices preserve the native operation name/number, and 132 exact NC class mappings select original TopSolid icons. Dedicated tool, cutting-condition, geometry, strategy, comment, multi-axis and properties icons replace generic milling icons. [Review fixes and test prompts](docs/REVIEW-AND-CAM-ICONS-0.5.13.md).

**0.5.12:** Native interactive 3D previews in approval and geometry-bearing question dialogs, using actual TopSolid glTF exports. Includes orbit/pan/zoom/fit, TopSolid colors/icons, proposed cylinder/rectangle geometry, and cancellation that preserves the MCP approval session. [Graphical review behavior and limits](docs/GRAPHIC-PREVIEW-0.5.12.md).

**0.5.11:** Assistant questions use searchable icon cards and validated text, integer, decimal, image and color inputs. Object selections retain live receipt identities and scope while displaying friendly names. Cancelling stops the workflow; answering never replaces change approval. Includes the connection-status JSON-text fallback fix. [Question dialog contract](docs/QUESTION-DIALOG-0.5.11.md).

**0.5.10:** User Mode resolves friendly names for numeric/opaque references; approval uses TopSolid icons and formatted change cards; visible activity covers AI and TopSolid work. CAM cutting conditions default to operation parameters, with paginated values/types/units/choices and editability checks before approval. [Contracts, log findings and API limits](docs/CAM-USER-MODE-0.5.10.md).

Minimal Windows desktop chat with cloud service presets, OpenAI-compatible/Anthropic/Ollama adapters and a separate MCP console server. See the [generated tool catalog](docs/automation/TOOL-CATALOG.md) for the current registration counts, source contracts and offline/confirmation behavior. All TopSolid access stays inside the server.

Start with the [documentation index](docs/README.md) and [Automation working model](docs/automation/WORKING-MODEL.md). The current [Automation API review](docs/automation/REVIEW-20260925.md) covers reference lookup, model context, paging and documentation maintenance; versioned notes below retain their original release evidence.

<p align="center">
  <a href="README.md">English</a> ·
  <a href="README.ko.md">한국어</a> ·
  <a href="README.fr.md">Français</a> ·
  <a href="README.pt.md">Português</a> ·
  <a href="README.ja.md">日本語</a> ·
  <a href="README.de.md">Deutsch</a>
</p>

## Production Studio preview

These captures are from the published Windows application, with the Studio interface in English. The 3D view uses only the already-open TopSolid CAM document; it does not contain synthetic or invented geometry. The local-model examples intentionally show only Mistral, Gemma and GPT-OSS.

<p align="center">
  <img src="docs/images/ai-studio-main.png" alt="TopSolid Automation AI production chat window with the Mistral model icon" width="32%" />
  <img src="docs/images/ai-studio-model-selection.png" alt="English AI model settings with Ollama and the Mistral icon" width="32%" />
  <img src="docs/images/ai-studio-cam-preview.png" alt="English read-only 3D preview of the opened TopSolid CAM document" width="32%" />
</p>

The model selector resolves a provider icon from the selected model family and keeps that icon visible even before model discovery completes. Current local examples are **Mistral**, **Gemma** and **GPT-OSS**; Qwen and DeepSeek are not included in the public screenshots.

**0.5.9:** automatic sketch/shape names, unique suffixes for requested names, and a separate section action only for explicit requests. [Naming/section changes](docs/NAMING-AND-SECTIONS-0.5.9.md). Ordinary modeling needs no “no section” instruction.

**0.5.8:** verified cylinder workflows (extrude/revolve), analytic 2D slots, 3D curve batches, named/RGB element and face colors, native parameter references for feature dimensions, profile checks before confirmation and faster active-document context. [Log findings, examples, measured model timings and remaining API limits](docs/MODELING-0.5.8.md).

**0.5.7:** native entity/parameter concepts; typed value adapters for all 11 concrete ParameterTypes; 8 creation types; formula/reference creation and editing through verified parent operations; entity structure, property and folder tools; RGB/transparency edits; immediate compact local-model access. [Contracts, examples and validation limits](docs/ENTITIES-PARAMETERS-0.5.7.md).

**0.5.6:** section creation removed from sketch tools; direct extrusion from existing sketches; a computed smooth heart; one-call named project/document context; conversation preserved across model/provider changes; bounded invalid proposals; compact local tool exposure, optional fast Gemma 4 replies and inference timing metrics. [Log findings, contracts, measurements and native validation limits](docs/SKETCH-RELIABILITY-0.5.6.md).

**0.5.5:** native project/object check-in, one-confirmation batch saving, direct save/check-in commands without inference, server-computed stars and bounded ellipse approximations, compatible nested units, smaller model receipts, and separate tool/confirmation timings. [Log findings, scope, geometry contracts and measured performance](docs/LOG-REVIEW-0.5.5.md).

**0.5.4:** empty document creation by extension is the default (`useDefaultTemplate=false`). No loaded part or template lookup is required. The local catalog covers all 101 supplied extensions; context reads include active-command readiness, and retries retain the original workflow's tools. Specific templates remain available when explicitly requested. [Log findings, creation contracts and measured performance](docs/DOCUMENT-CREATION-0.5.4.md).

**0.5.3:** batch 2D sketch drawing, lines/arcs/B-splines/parabolas, explicit frames and offsets, native associative reference placement, friendly-name sketch context, coordinate conversion, and topology-label repair. Open paths stay open. Section opt-in from this earlier release was removed in 0.5.6. [Sketch contracts, supported reference limits and validation](docs/SKETCH2D-0.5.3.md).

**0.5.0:** TopSolid object/revision identity tools, duplicate-name lookup, confirmed PDM metadata/deletion/restoration, universal identifiers, stronger element guards, and native project/library creation-date ordering. The previous PDM Explorer requirement for ordering was incorrect for this installation; verified backing-document creation parameters now supply dates. See [object model, CRUD boundaries and validation](docs/TOPSOLID-OBJECT-MODEL-0.5.0.md).

**0.5.2:** configurable 15-minute AI wait, direct alphabetical PDM lists, one-call creation context, confirmed part creation, complete tool-name visibility, smaller inventory history and optional faster GPT-OSS thinking. [Log review, measurements and limits](docs/LOG-REVIEW-0.5.2.md). Sketch tools now omit sections entirely in 0.5.6; chat retains elapsed time and blue replies.

**0.4.0:** 25 new batch tools for detailed reads, parameters, element edits/deletion, 2D/3D points, multiple sketch profiles and multiple extrusion/revolution features. Pages return details together; write batches use one confirmation and one undoable transaction. Studio supplies at most 96 tool schemas per model request and can select other discovered schemas when needed. See [batch tools and validation](docs/BATCH_TOOLS.md).

**0.3.2:** project/library lists return `{pdmObjectId, name}` directly, eliminating one model call per name. Gemini model IDs are normalized; provider 404 details identify model access restrictions. A live Gemini 3.6 Flash run returned all 50 project and 66 library names in two MCP calls. See [PDM name-list validation](docs/PDM_NAME_LISTS.md).

```text
User → WPF Studio → selected AI model
                    ↕ tool requests / results
                 MCP client → console server → TopSolid Automation → TopSolid
```

</details>

## Use AI Studio

1. Choose **Cloud API** or **Ollama**.
2. Choose a cloud service: OpenAI, Google Gemini, Anthropic, xAI, Meta Model API, Groq / Meta Llama, Mistral, DeepSeek or OpenRouter. The API URL fills automatically; each service keeps its own protected key and model. **Custom OpenAI-compatible** permits another URL. Ollama uses its server root, such as `http://localhost:11434`. See [cloud presets and Gemini correction](docs/CLOUD_SERVICES.md).
3. Use **List models** to retrieve model IDs, then select a model that supports tool calling. Model discovery and successful inference are separate checks.
4. **Save settings** persists configuration. **Save log** exports the current chat, completed conversations, configuration metadata, discovered MCP tools, tool calls/results, and the current application-session diagnostics as a redacted JSON file. The session log starts when Studio starts; the separate all-history files remain available for manual inspection. Ordinary chat also works with MCP disconnected.
5. Open TopSolid in the same Windows session, then **Connect MCP**. Discovery lists the available tools in the trace. MCP connection and actual TopSolid availability are reported separately.
6. Ask “Am I connected to TopSolid?” or “What document is currently open?” The model calls MCP and receives the actual result before answering.
7. Describe a document or modeling task with its dimensions. The AI resolves the PDM destination, creates an empty document by extension, opens it, and then creates geometry. Templates are used only when requested. Each change has its own confirmation. The model first obtains its exact document ID. Studio displays a **Confirm TopSolid change** dialog containing the target, units and arguments. **Cancel is the default**; only **Apply change** submits the operation.

Examples: “In the active part, create a 20 mm by 10 mm rectangle on XY at the origin,” or “Create a 20 × 10 × 5 mm rectangular extrusion in this part.” A 2D drawing/sketch document uses `placement=2d`; a planar sketch in a 3D document uses `xy`, `xz` or `yz`.

**More thinking** is available for local Ollama only; when enabled, the model's default thinking behavior is used. When unchecked, Gemma 4 thinking is disabled and GPT-OSS uses low thinking for faster replies. The option is disabled for Cloud API. Model/provider changes preserve conversation context. **New chat** clears it.

**Ctrl+Enter** sends. **Cancel** interrupts model requests and inspection calls. Once a confirmed CAD modification is dispatched, cancellation, disconnect and close wait for commit/rollback; forcibly terminating the server could leave TopSolid locked. Geometry changes are not saved automatically; saving is a separate confirmed action.

## Implemented scope

| Area | Capabilities |
|---|---|
| System/reference | Live connection/version; capability listing; offline search and retrieval when the optional local API reference is present |
| Documents/PDM | Inspection plus confirmed project/folder/document creation, open, single/batch save, native object/project check-in, update, rebuild and rename; template and extension discovery |
| Entities/licenses | Named collections, containment/parent operations, shortcut and occurrence targets, element properties, entity folders/moves; rename, delete, appearance and translation; selection/licenses |
| Parameters | Typed values for Real, Integer, Boolean, Text, DateTime, Color, Tolerance, Enumeration, UserEnumeration, Code and Family; 8 creation types; batched formula/reference creation/editing, scoped lists, relay/constraint/choice inspection |
| Sketch2D/Sketch3D | Batched circles, rectangles, lines, arcs, polylines, cubic B-splines, parabolas, stars, smooth hearts and bounded ellipse approximations; explicit frames/offsets and native reference placement; named sketch context, topology/curve reads and coordinate conversion; 3D lines/polylines/circles/arcs/B-splines; analytic 2D slots; optional colors; fix/unfix; no new sections. New native creation/regeneration remains pending approved runtime qualification. |
| Design2D/Design3D | Shape/topology/volume inspection; cylinder creation/replacement, rectangular extrusion, profile-checked extrusion/revolution/loft, through drilling, face colors and optional native parameter references for feature dimensions |
| Assembly/tooling/drafting/electrode/CAE | Assembly insertion with fixed positioning and inclusion translation; existing occurrence/material/tool/view/page/electrode/CAE inspection |
| CAM | Existing setup/tool/operation/NC inspection; exact scalar parameter edits, calculation of one existing operation, bounded toolpath table reads, and confirmed NC generation/export for selected operations |

The new workflows follow the supplied manuals: **PDM document → native sketch/profile → shape → assembly (existing sections remain readable)**, with returned IDs carried through the model/tool loop. See [manual review and workflow mapping](docs/MANUALS_AND_WORKFLOWS.md).

The generated API-reference cache, assembly inventory and machine-readable coverage files are intentionally local-only and are excluded from this public repository. See [validation evidence](VALIDATION.md) for the public test boundary. A documented API is not automatically a callable tool. A discovered tool does not prove its TopSolid module is connected or licensed.

General fillet/pocket/chamfer/Boolean creation, dimensional sketch constraints, CAM strategy creation, and Wire/standalone PDM Explorer adapters remain extensions. Confirmed NC generation/export is limited to selected existing operations and the post-processor configured on the CAM document; the public SDK surface reviewed here does not provide a post-processor catalog, so no names are invented. CAM simulation and verification execution are exposed through the documented `ISimulation`/`IVerify` workflows; they start the native animation but do not generate NC, run a machine, or certify collision safety. The entire TopSolid UI is not exposed by the public Automation interfaces reviewed here; unverified commands are not advertised as tools. Technology folders for 2D/3D/4-axis/3+2/5-axis/MillTurn/Robot CAM map to the public SDK's shared services; they do not advertise invented technology-specific interfaces.

## Structure

```text
TopSolid.Automation.AI.Studio/
  AI/          provider adapters and provider-neutral messages
  Chat/        bounded model → tool → model loop and confirmation callback
  Mcp/         owned console process, discovery, calls, write-aware cancellation
  Settings/    persisted settings and Windows key protection
  Diagnostics/ flushed crash/error logging and redacted session export
  MainWindow / ChangeConfirmationWindow
TopSolid.Automation.Mcp.Host/        HTTPS endpoint, permissions, search and batch dispatch
TopSolid.Automation.Mcp.Tray/        Windows settings, credentials and approvals
TopSolid.Automation.Mcp.Host.Tests/  loopback TLS and worker checks
installer/                           WiX package and artifact verification
TopSolid.Automation.Mcp.Contracts/   DTOs; no vendor references
TopSolid.Automation.Mcp.Server.AddIn/
  Automation/  connection, ID/value conversion and native modeling transactions
  Protocol/    MCP JSON-RPC over stdio
  Tools/       domain folders; explicit compiled registrations and schemas
    System/ Documents/ Pdm/ Entities/ License/
    Sketch2D/ Sketch3D/ Design2D/ Design3D/ Assembly/ Tooling/
    Drafting/ Electrode/ Cae/
    Cam/ Machine/ PartSetup/ Operation/ CuttingConditions/ Nc/ ...
TopSolid.Automation.Tests/              provider/client/chat/UI harness
TopSolid.Automation.Mcp.Server.Tests/   schema/approval/transaction/geometry harness
scripts/ApiReference/                   reference cache, SDK catalog and coverage report
```

`Server.AddIn` retains its original name; it runs as a console process outside TopSolid. New providers implement `IAiProvider`. New capabilities get typed schemas, a domain registration, verified public API contracts and appropriate transaction tests. There is no generic reflection/invoke tool, database or planning framework.

## Quality and trade-offs

| Area | Implementation / practical limit |
|---|---|
| Functionality | Exact discovered names, typed arguments and live results. Unsupported parameter/property types are explicit. No guessed CAD IDs. |
| Reliability | One STA owns Automation. Modification start/dirty revision/commit/rollback follow the guide. Single-use approvals bind exact arguments for two minutes. The target and its synchronized document group are rechecked before execution. Document-local handles are rebased after EnsureIsDirty creates a new revision. PDM partial failures retain created-object receipts. Interrupted model follow-ups retain CAD receipts. Synchronous all-history and per-application-session Studio diagnostics are flushed on every event, with WPF/global crash handlers and server fatal-error capture. |
| Performance | 16 model rounds, 24 tool calls per turn; batch pages default to 100 and return a continuation offset when the character budget is reached. Most vendor list APIs still fetch the whole list before output pagination. At most 96 schemas are sent to the model; selecting omitted tools costs a model round. Local models still need sufficient context. |
| Security | Saved keys use DPAPI CurrentUser and endpoint binding. Cloud redirects are rejected; HTTPS is required except loopback. No arbitrary API, arbitrary file, shell or machine-execution tools. Typed NC generation/export requires human confirmation and the export path is chosen explicitly by the user. Diagnostic exports omit API keys and redact configured credentials before persistence. |
| Compatibility / portability | WPF/.NET 10 frontend and .NET Framework 4.8 x64 server isolate vendor dependencies. Windows x64. The separate tray manager serves MCP over HTTPS. Module availability is checked when used. |
| Usability / quality in use | Visible calls/results and exact preview; default cancellation; distinguish model discovery, inference, MCP and TopSolid states. Failure messages identify whether a change's outcome is uncertain. |

Settings are in `%LOCALAPPDATA%\TopSolid.Automation.AI.Studio\settings.json`. Studio writes all-history diagnostics to `%LOCALAPPDATA%\TopSolid.Automation.AI.Studio\Logs\studio-YYYY-MM-DD.log` and each application launch to a separate `studio-current-YYYYMMDD-HHmmss-<processId>-<sessionId>.log`; the separate MCP process writes fatal/protocol errors to the all-history `mcp-server-YYYY-MM-DD.log`. If LocalAppData is unavailable, Studio falls back to `%TEMP%\TopSolid.Automation.AI.Studio\Logs`. WPF crashes, unobserved task failures, handled errors, MCP stderr and server failures are recorded automatically. **Save log** includes the complete current-session log from Studio startup to the export, plus the current in-memory chat/trace snapshot; it includes all-history file paths for manual inspection but does not embed historical daily-log contents. API keys are omitted and redacted. Chat and traces remain bounded in memory. Cloud mode transmits chat and returned TopSolid information to the configured model service. Ollama LAN HTTP is supported; use HTTPS or a trusted network. TopSolid calls cannot be safely hard-cancelled during a modification; a vendor hang remains an operational limitation.

## Reference work and tests

The optional offline API-reference cache is generated locally from the installed SDK/reference source and is not part of the public repository. Current contracts and installed assemblies remain the implementation authority. Documentation is source material, not authorization to change workstation settings.

```powershell
dotnet run --project .\TopSolid.Automation.Tests -c Release -- --server .\artifacts\TopSolid-AI\McpServer\TopSolid.Automation.Mcp.Server.AddIn.exe --ui-smoke
& .\TopSolid.Automation.Mcp.Server.Tests\bin\Release\net48\TopSolid.Automation.Mcp.Server.Tests.exe
.\TopSolid.Automation.Mcp.Server.AddIn\scripts\Test-Protocol.ps1 -ServerPath .\artifacts\TopSolid-AI\McpServer\TopSolid.Automation.Mcp.Server.AddIn.exe
```

See [VALIDATION.md](VALIDATION.md) for what passed and what still needs real CAD/CAM fixtures. A concrete isolated native test is prepared in `scripts/LiveWorkflow/fixture-plan.json`; executing it requires explicit approval. See the validation report for its current execution status.

## Sources

- [TopSolid 7.20 Automation reference](https://help.topsolid.com/7.20/en/TopSolid%27Automation/ReferencesHomePage.html)
- [MCP stdio](https://modelcontextprotocol.io/specification/2025-03-26/basic/transports), [lifecycle](https://modelcontextprotocol.io/specification/2025-03-26/basic/lifecycle), [tools](https://modelcontextprotocol.io/specification/2025-03-26/server/tools)
- [OpenAI function calling](https://developers.openai.com/api/docs/guides/function-calling), [Ollama tool calling](https://docs.ollama.com/capabilities/tool-calling)
