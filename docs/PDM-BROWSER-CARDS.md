# PDM browser cards

Project, library, folder and document lists and selection questions now share `PdmBrowserWindow`. The staged project → folder → document workflow replaces the cards inside the same window. General text, numeric and CAM operation questions retain their specialized controls.

- Cards use 24 WPF units (18 pt), 32-unit native icons, an outlined surface and a selection checkmark.
- Selecting a container replaces the visible list with its children. Back restores the preceding scope and its loaded pages; Alt+Left also navigates back.
- Search, Back, pagination and OK share a compact toolbar. There is no bottom Close button or reserved footer. The title-bar close button and Escape remain available.
- In the standalone browser, OK can confirm the current container or a selected document. Navigation and preview never open, activate or modify a TopSolid document. CAM method registration retains its existing verified-document and permission flow.
- Confirmed identities and friendly paths are retained as structured conversation receipts. A subsequent document request can start inside the remembered project/library/folder. Cancellation and rejected staged answers are not promoted into remembered context. New conversations and connection resets clear the context.

## Icons

`scripts/DocumentIconMap.csv` covers all 106 requested extensions. `Import-DocumentIcons.ps1` copies unmodified artwork from the supplied TopSolid 7.19 icon collection, retaining source paths and SHA-256 hashes in the embedded provenance manifest. Studio does not depend on the Downloads folder at runtime. The review icon importer also reapplies this catalog.

90 extensions use matching document artwork. The remaining 16 use related native artwork because dedicated document artwork was not located in the supplied collection: Cadmould data/results, presets, NC dummy, field configuration, tool catalog, CAE data/results, and the eight external formats. These are explicitly marked `category` in the mapping and provenance; they are not claimed to be exact file-association icons.

## Validation

Release build, offline regression checks, and WPF fixture rendering cover card navigation, pagination, Back, scoped selection, conversation restoration, cancellation/rejection, packaging and decoding all extension icons. The CAM method browser is exercised across six languages and both light/dark themes. Fixtures make no native document changes and do not establish live TopSolid preview or machine execution behavior.

Commands:

```powershell
dotnet build TopSolid.Automation.Tests/TopSolid.Automation.Tests.csproj -c Release --no-restore
./TopSolid.Automation.Tests/bin/Release/net10.0-windows/TopSolid.Automation.Tests.exe
./TopSolid.Automation.Tests/bin/Release/net10.0-windows/TopSolid.Automation.Tests.exe --cam-document-browse-ui
./TopSolid.Automation.Tests/bin/Release/net10.0-windows/TopSolid.Automation.Tests.exe --cam-automation-ui
```

Screenshots are written under `artifacts/ui-redesign/pdm-cards-*.png`.
