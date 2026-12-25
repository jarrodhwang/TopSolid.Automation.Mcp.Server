# 0.6.0 Windows x64 evaluation build

[TopSolid Automation MCP v0.6.0](https://github.com/jarrodhwang/TopSolid.Automation.Mcp.Server/releases/tag/v0.6.0) introduces a private HTTPS endpoint, a standalone Windows tray manager and a two-feature MSI. The existing Studio stdio path remains available.

## Verification boundaries

The current standard worker lists 201 tools, including 69 actions. The HTTPS host adds 509 compiled inspections and three workflows for WorkManager status, parameter comparison and modified document review in its private registry. These bindings can overlap existing operations. Clients start with up to 18 tool schemas and fetch detailed inputs as needed. The HTTP endpoint returns JSON or a single completed SSE event. It does not provide resumable streams or an OAuth authorization server.

| SDK loaded from local installation | Public interface methods | Additional typed read bindings with matching signatures |
| --- | ---: | ---: |
| 7.16.400.251 | 1,509 | 418 |
| 7.17.400.249 | 1,542 | 423 |
| 7.18.400.283 | 1,611 | 433 |
| 7.19.400.247 | 1,755 | 462 |
| 7.20.400.167 | 1,941 | 509 |

The inventory includes callbacks, overloads and methods from the separate PDM Explorer interface. It excludes property accessors from the method totals. Counts describe SDK metadata and generated adapters. They do not measure end-to-end coverage. The installed 7.20 SDK is the compile target. Runtime selection of an older SDK does not prove that every dependency is compatible.

The test worker loaded each of these five local SDKs. Local HTTPS tests use an isolated test certificate, synthetic permission and batch fixtures, and the real worker for offline queries. On the development build the initial tool list used 11,828 bytes compared with 466,144 bytes for the standard registry, measured as compact UTF-8 arrays. The 50 local search cases are regression examples used to tune ranking. All 50 matched in the first five. No independent quality evaluation was run.

## Remaining qualification

- Live TopSolid 7.20.400.167 returned zero open documents through both the summary workflow and the generated native inspection. A local Codex client also completed the summary call over HTTPS. TopSolid 7.16 stopped at account selection. Nonempty document reads, changes, module licenses, synchronization and rollback still need disposable fixtures for each build. No automatic claim of compatibility is made for a newer installation.
- Connection and basic document reads target 7.16. Legacy operations normally retain a 7.18 minimum. CAE and Electrode remain gated at 7.20. Native modeling retains its higher patch floor. The new WorkManager checks cover status, task count and work document identification. Standalone PDM Explorer commands and arbitrary native invocation are unavailable.
- Codex discovered tools and Claude Code passed an MCP health check over loopback TLS using temporary credentials. Verify interactive calls, VS Code with Copilot, Cursor, certificate trust on a second PC, tray dialogs and all installer combinations on clean Windows machines. Exercise upgrade, repair, feature removal and uninstall. The package is unsigned and intended for evaluation.
- Original project code is MIT licensed by snowfox. Review third-party notices before redistributing assets. This build omits optional vendor resources and native preview libraries. Studio uses generic icons and labels where resources are absent. Some preview features require a separately qualified deployment.

## Reproduce the inventory

Use PowerShell 7 from the repository root, Windows PowerShell 5.1 for the isolated SDK scans, and Python 3.10 or later.

```powershell
.\scripts\ApiReference\Inventory-Installed.ps1
python .\scripts\ApiReference\generate_inspections.py
```

The generator expects 7.16 through 7.20. It writes private per-signature ledgers under artifacts/inventory. Review the generated C# diff before building. Only compiled, registered operations are executable. Existing hand-written tools may implement additional methods. Check the public tool catalog separately.
