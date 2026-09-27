# Automation reference and tool documentation

This directory handles TopSolid **Automation API** help and typed MCP bindings. ADS API material belongs to a separate integration and must not be used as Automation method evidence.

## Rebuild the current tool catalog

Build the server, then run offline protocol discovery. Use a Python 3.10+ interpreter (the Codex bundled interpreter also works).

```powershell
dotnet build TopSolid.Automation.Mcp.Server.slnx -c Release --no-restore
& .\TopSolid.Automation.Mcp.Server.AddIn\scripts\Test-Protocol.ps1 -ServerPath .\TopSolid.Automation.Mcp.Server.AddIn\bin\Release\net48\TopSolid.Automation.Mcp.Server.AddIn.exe -SkipTopSolidQueries
python scripts/ApiReference/write_coverage_report.py
python scripts/ApiReference/write_coverage_report.py --check
python scripts/ApiReference/test_coverage_report.py
```

Discovery writes the ignored machine-local `docs/api/mcp-tools.json`. The generator writes [the public tool catalog](../../docs/automation/TOOL-CATALOG.md). It validates tool names, confirmation/offline metadata and reference provenance; sorts deterministically; and supports `--manifest`, `--index`, `--output` and `--check`. It makes no network calls and never rewrites `Tools/*/README.md`. Unknown hashed reference paths require the matching local index. Embedded reference paths can be resolved without that index.

The earlier generator replaced domain READMEs and could fetch missing website pages during a documentation rebuild. Those behaviors have been removed. Existing machine-local `docs/api/COVERAGE.md` and `binding-verification.json` files are historical outputs; the new generator does not refresh them. Use the public catalog and current protocol receipt.

## Reference corpus maintenance

| Script | Purpose and effect |
|---|---|
| `cache_reference.py` | Explicit network refresh of the publisher's 7.20 Automation xref/API pages into the ignored local cache. |
| `export_local_reference.py` | Export that cache into local JSON articles, Markdown, original HTML and provenance manifests. Can fetch missing cached pages; run intentionally. |
| `verify_local_reference.py` | Validate local corpus completeness/hashes; inspect its options before running. |
| `test_local_reference.py` | Read-only stdio lookup checks across the eight indexed reference modules; no native document queries. |
| `Export-AssemblyCatalog.ps1` | Reflect the matched installed SDK into local metadata; use Windows PowerShell/.NET Framework as documented in the script. |
| `generate_read_tools.py` | Regenerate only the reviewed allowlist of simple typed read bindings; inspect the resulting diff. It is not a generic API executor. |

Vendor articles stay in the ignored server `TopSolid.Automation/` folder and are copied beside the server when present. SDK references come from the configured matched installation, not legacy DLLs in the documentation folder. Public source without a corpus can still expose tool registration and local workflow guides; full article lookup requires a local or embedded corpus.

See the [documentation index](../../docs/README.md), [working model](../../docs/automation/WORKING-MODEL.md) and [review validation](../../docs/automation/REVIEW-20260925.md).
