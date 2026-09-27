# Documentation index

Start with the [Automation working model](automation/WORKING-MODEL.md), then use the [generated tool catalog](automation/TOOL-CATALOG.md) for the current executable surface. These documents concern **TopSolid Automation API**, not ADS API.

## Current guides

| Need | Guide |
|---|---|
| Understand processes, PDM, revisions, entities, operations, stages and transactions | [Automation working model](automation/WORKING-MODEL.md) |
| Find an implemented tool, its source contract and offline/confirmation behavior | [Tool catalog](automation/TOOL-CATALOG.md) |
| Understand this review's changes, checks and limits | [Automation review](automation/REVIEW-20260925.md) |
| Connect to the intended TopSolid instance | [Connection](TOPSOLID-CONNECTION.md) |
| Browse projects and documents | [PDM browser](PDM-BROWSER-CARDS.md) |
| Work with Studio, model context and dialogs | [Studio UI](AI-STUDIO-UI.md) |
| Review main chat, CAD/CAM controls and filtered MCP discovery | [Chat/context enhancement](automation/CHAT-CONTEXT-20260925.md) |
| Follow reviewed CAM method preparation and execution | [CAM automation](cam/automation.md) |
| Inspect CAM operations, parameters, tools and previews | [Operation details](cam/operation-detail.md), [document browsing](cam/document-operation-browse.md), [preview layers](cam/preview-layers.md) |
| Understand geometry/color preparation and machine display | [Color preparation](cam/color-preparation.md), [machine elements](cam/machine-elements.md) |
| Maintain local reference data and regenerate the catalog | [Reference tooling](../scripts/ApiReference/README.md) |
| Build and run the harnesses | [Server](../TopSolid.Automation.Mcp.Server.AddIn/README.md), [Studio tests](../TopSolid.Automation.Tests/README.md), [validation history](../VALIDATION.md) |

## Source and evidence rules

- The official 7.20 Automation help and the installed, matched `*.Automating` assemblies establish API signatures. Product manuals explain workflows; they do not establish callable functions.
- The machine-local `docs/api/` and server `TopSolid.Automation/` folders contain generated manifests and cached vendor reference material. They stay outside the public source tree. The public tool catalog contains our tool descriptions and publisher links, not copied vendor articles.
- MCP discovery establishes registration. Successful compilation, offline regression, native reads, native writes, Studio UI checks, and machine qualification are separate evidence levels.
- `Tools/<domain>/README.md` files are maintained explanations. Catalog generation does not overwrite them. The generated catalog is authoritative for the current list of registered tools.

## Historical design and release notes

Files with release versions or dates record the behavior and evidence of that release. Keep their paths for existing links; do not apply old tool counts or old limitations to the current build.

| Topic | Historical notes |
|---|---|
| Identity, CRUD, parameters | [Object model 0.5.0](TOPSOLID-OBJECT-MODEL-0.5.0.md), [entities/parameters 0.5.7](ENTITIES-PARAMETERS-0.5.7.md) |
| Modeling and sketches | [Sketch2D 0.5.3](SKETCH2D-0.5.3.md), [reliability 0.5.6](SKETCH-RELIABILITY-0.5.6.md), [modeling 0.5.8](MODELING-0.5.8.md), [names/sections 0.5.9](NAMING-AND-SECTIONS-0.5.9.md) |
| PDM and persistence | [Batches 0.4.0](BATCH_TOOLS.md), [PDM performance 0.4.2](PDM-PERFORMANCE-0.4.2.md), [PDM sorting 0.4.3](PDM-SORTING-0.4.3.md), [document creation 0.5.4](DOCUMENT-CREATION-0.5.4.md) |
| Native dialogs and previews | [Questions 0.5.11](QUESTION-DIALOG-0.5.11.md), [graphic preview 0.5.12](GRAPHIC-PREVIEW-0.5.12.md), [preview controls 0.5.14](PREVIEW-CONTROLS-0.5.14.md), [theme 0.5.15](DIALOG-THEME-0.5.15.md), [list preview 0.5.20](LIST-PREVIEW-0.5.20.md) |
| CAM findings | [User mode 0.5.10](CAM-USER-MODE-0.5.10.md), [selection review](CAM-SELECTION-REVIEW-20260918.md), [tool preview review](TOOL-PREVIEW-FIX-20260918.md), [toolpath investigation](TOOLPATH-AUTOMATION-20260920.md) |
| Manual research | [Manual editions and workflow mapping](MANUALS_AND_WORKFLOWS.md) |
