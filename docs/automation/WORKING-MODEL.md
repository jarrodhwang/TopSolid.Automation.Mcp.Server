# TopSolid Automation working model

This is the maintainer's map from **Automation API help** to the current MCP tools and Studio workflow. It separates documented contracts, repository policy and native evidence. Read the [tool catalog](TOOL-CATALOG.md) for executable adapters and the [review record](REVIEW-20260925.md) for validation. ADS API contracts are outside this review.

## Processes and authority

TopSolid Automation drives a separate TopSolid process through WCF. In this application, Studio communicates with a console MCP server; the server owns the typed `TopSolid.*.Automating` calls. The name `Mcp.Server.AddIn` does not make that console server an in-process ADS extension. The separate CAM preview add-in is a specialized integration, not permission to expose arbitrary internal APIs. [Publisher introduction](https://help.topsolid.com/7.20/en/TopSolid%27Automation/articles/intro.html).

```mermaid
flowchart LR
    U[User] --> S[Studio: intent and review]
    S <--> M[AI: bounded tool schemas]
    S <--> C[MCP: validation and receipts]
    C <--> A[Automation API over WCF]
    A <--> T[TopSolid: PDM and document state]
    C --> R[Local Automation help]
```

Documentation can describe a method without providing an executable tool. Tool registration does not establish module availability, licensing, target validity or runtime success. `TopSolidHost.Connect` returns whether it automatically started TopSolid; connection targeting must inspect connection state and the responding host. CAD and CAM modules require their appropriate host services. [Connect contract](https://help.topsolid.com/7.20/en/TopSolid%27Automation/api/kernel/TopSolid.Kernel.Automating.TopSolidHost.Connect.html).

## Identity is a hierarchy, not a display name

| Identity | Meaning | Practical handling |
|---|---|---|
| `PdmObjectId` | Managed project, folder, document or other PDM object | Resolve the object and type; keep duplicates as separate choices. |
| `PdmMajorRevisionId` / `PdmMinorRevisionId` | Revision identities within a PDM document | A revision label is not its identity. Explicit historical access resolves the minor revision. |
| `DocumentId` | A particular document revision | Latest backing revision uses `GetDocument`; a chosen historical revision uses `GetMinorRevisionDocument`. Check for Empty and the actual document type. |
| `ElementId` | Element inside a specific document revision | Retain both document and element parts. Classify it before using an entity, operation or parameter API. |
| `ElementItemId` | Element plus topology label | Faces, edges, profiles and sections need their actual returned label. Do not invent labels or derive them from row positions. |
| CAM `ElementExId` | CAM reference that can represent an element or preparation | Keep its native variant; do not coerce every CAM reference into an `ElementId`. |
| CAM `ParameterId` | Owning CAM reference plus parameter identity | Use CAM parameter readers/setters, not design parameter entity setters. |
| Type GUID / universal ID / name | Type classification / document domain-name pair / display or internal label | None is a substitute for a selected live handle. |

See the Automation contracts for [latest document resolution](https://help.topsolid.com/7.20/en/TopSolid%27Automation/api/kernel/TopSolid.Kernel.Automating.IDocuments.GetDocument.html) and [historical revision resolution](https://help.topsolid.com/7.20/en/TopSolid%27Automation/api/kernel/TopSolid.Kernel.Automating.IDocuments.GetMinorRevisionDocument.html). Project/library backing metadata documents were observed in earlier native work; that does not make those objects part documents. The [historical identity review](../TOPSOLID-OBJECT-MODEL-0.5.0.md) retains that evidence.

`GetOwner` describes containment; `GetParent` returns the generating parent operation. A parameter entity, its creation operation, its folder and its displayed value are separate concepts. Editing a smart definition must target the verified parent operation through the typed adapter. [Owner](https://help.topsolid.com/7.20/en/TopSolid%27Automation/api/kernel/TopSolid.Kernel.Automating.IElements.GetOwner.html), [parent](https://help.topsolid.com/7.20/en/TopSolid%27Automation/api/kernel/TopSolid.Kernel.Automating.IElements.GetParent.html).

Studio displays friendly names, operation labels and `T n` with actual tool specification. Exact IDs remain in arguments and diagnostic receipts. Selection dialogs use actual receipt rows; duplicate names require context, not a first-match guess.

## The document lifecycle determines the tool flow

1. Resolve the intended PDM/document target and current revision using bounded context reads. Check type, open state and command readiness. Do not substitute the active document for a named destination.
2. Prepare the exact action and synchronized document group. The trusted client applies its permission policy; the server validates the single-use confirmation and rechecks target state.
3. Open a closed document outside a content transaction. `Open(ref DocumentId)` may update it, so continue with its returned revision.
4. Start a content modification. Proceed only when `StartModification` returns true. Call `EnsureIsDirty(ref DocumentId)` and rebase every target-local element/item handle to the resulting revision. External assembly source references retain their own revisions.
5. Enter the appropriate working stage and reset insertion position when the adapter requires it. Sketch editing has its own nested start/end scope. Execute the typed operation and validate the returned state.
6. Finish the modification successfully or attempt rollback. Preserve an uncertain outcome if rollback or transport fails. Do not replay the write automatically.
7. Save or check in only through the requested persistence action. Report actual `saved`, `opened`, `complete`, calculation and NC receipt fields.

These boundaries come from [StartModification](https://help.topsolid.com/7.20/en/TopSolid%27Automation/api/kernel/TopSolid.Kernel.Automating.IApplication.StartModification.html), [EnsureIsDirty](https://help.topsolid.com/7.20/en/TopSolid%27Automation/api/kernel/TopSolid.Kernel.Automating.IDocuments.EnsureIsDirty.html), [EndModification](https://help.topsolid.com/7.20/en/TopSolid%27Automation/api/kernel/TopSolid.Kernel.Automating.IApplication.EndModification.html), [Open](https://help.topsolid.com/7.20/en/TopSolid%27Automation/api/kernel/TopSolid.Kernel.Automating.IDocuments.Open.html), and [Save](https://help.topsolid.com/7.20/en/TopSolid%27Automation/api/kernel/TopSolid.Kernel.Automating.IDocuments.Save.html). Rollback is qualified by the publisher as possible rather than guaranteed.

PDM creation, metadata changes, deletion/restoration and external NC export have persistent effects. They do not gain atomic rollback just because one Studio review groups them. A batch must retain completed, uncertain and unattempted items. A timed-out call can have completed in TopSolid; reconnect and inspect before proposing another change.

## Geometry, operations and stages

| Topic | Working rule |
|---|---|
| Sketch frame | Coordinates are local to the selected plane/frame. World origin and offsets are explicit. Use the tool schema's units; native geometric reads are generally SI. |
| Profiles | Independent lines are not automatically one connected profile. Open paths are valid. Closure and topology are checked from native output, not just input segment counts. |
| Sections | Ordinary drawing tools create no sections. Extrude/revolve the verified original sketch; only an explicit request uses the section tool. |
| Modeling feature | A new extruded body does not automatically fuse a boss or subtract a pocket. Do not substitute one feature type for another. |
| Parameters | Literal values, smart expressions, relays and CAM parameters have distinct adapters. Units and enum keys come from receipts, not labels or list indices. |
| Assemblies | A definition document and an occurrence placed in an assembly are distinct. Transform the intended occurrence in its owner's coordinate context. |
| CAM stage | Preparation geometry belongs to modeling; operation edits/method execution belong to the exact machining stage. With multiple stages, resolve the actual owner or obtain a selection. |
| Operation order | Keep the native flat order. Grouping by tool is an explicit presentation choice and must preserve execution order. |

Stage changes themselves require a started modification and dirty document. Resetting insertion position matters because new operations are inserted relative to the current insertion operation. [SetWorkingStage](https://help.topsolid.com/7.20/en/TopSolid%27Automation/api/kernel/TopSolid.Kernel.Automating.IOperations.SetWorkingStage.html), [ResetInsertionOperation](https://help.topsolid.com/7.20/en/TopSolid%27Automation/api/kernel/TopSolid.Kernel.Automating.IOperations.ResetInsertionOperation.html), [sketch modification](https://help.topsolid.com/7.20/en/TopSolid%27Automation/api/kernel/TopSolid.Kernel.Automating.ISketches2D.StartModification.html).

## CAM actions remain distinct

| Intent | Registered flow | Actual boundary |
|---|---|---|
| Inspect cutting conditions | Operation summaries → CAM parameter list → typed value | Operation settings are distinct from cutting-condition library documents and calculated toolpath events. |
| Change feed or spindle | Read units/type/editability/choices → exact parameter edit → readback | A new value does not establish recalculation, saving or NC generation. |
| Refresh/recalculate | `topsolid_refresh_cam_operation` | `RefreshOperations` receives the same start/end operation for one operation. |
| Execute | `topsolid_execute_cam_operation` | `Execute` addresses one existing operation. |
| Simulate/verify | Dedicated simulation/verification actions | Native animation; simulation supports one operation, verification supports one or all. Completion is not machining safety certification. |
| Apply an existing method | Reviewed method/geometry/stage preparation → separate confirmed execution | A registered method is not arbitrary strategy authoring. Preserve deferred/failed results. |
| Generate NC | Operation selection → postprocessor selection → `topsolid_generate_nc_for_selection` | Check returned generated files, NC entities and logs. This is an actual output-producing action. |
| Export NC | Exact returned NC entity → user-chosen path → `topsolid_export_nc_file` | Writes an external file. It does not save the document or start a machine. |

Source contracts: [RefreshOperations](https://help.topsolid.com/7.20/en/TopSolid%27Automation/api/cam/TopSolid.Cam.NC.Kernel.Automating.IOperations.RefreshOperations.html), [Execute](https://help.topsolid.com/7.20/en/TopSolid%27Automation/api/cam/TopSolid.Cam.NC.Kernel.Automating.IOperations.Execute.html), [simulation](https://help.topsolid.com/7.20/en/TopSolid%27Automation/api/cam/TopSolid.Cam.NC.Kernel.Automating.ISimulation.Open.html), [verification](https://help.topsolid.com/7.20/en/TopSolid%27Automation/api/cam/TopSolid.Cam.NC.Kernel.Automating.IVerify.OpenAll.html), [selected-operation NC generation](https://help.topsolid.com/7.20/en/TopSolid%27Automation/api/cam/TopSolid.Cam.NC.Kernel.Automating.INCPostProcessor.GenerateNCCodesForSelectionWithOptions.html), [NC export](https://help.topsolid.com/7.20/en/TopSolid%27Automation/api/cam/TopSolid.Cam.NC.Kernel.Automating.INCFiles.ExportNCCodes.html).

## Context and retrieval architecture

| Responsibility | Owner |
|---|---|
| Stable Automation API boundary and workflow semantics | `Mcp.Contracts/AutomationWorkflowRules.cs`, used by Studio and MCP help |
| Exact arguments, effect, confirmation and compatibility | `ToolDefinition`, typed domain adapters and `ToolRegistry` |
| Small initial schema set and local schema discovery | Studio `ToolExposure`; explicit intent precedes CAD/CAM preference seeds |
| Target identity and prior outcomes | Current paired tool receipts, selected-document context and retained change receipts; never promote names/results into system instructions |
| API lookup | `ReferenceTools` plus `ApiReferenceSearch`: ranked distinct articles, module filter, character paging and source hash |
| Large lists | Shared page receipts include `hasMore` and `nextOffset`; project/display only the requested rows |
| Documentation inventory | `tools/list` → local manifest → deterministic public tool catalog |

A reference request should search first, read the exact returned symbol, and inspect remarks/overloads before selecting a registered adapter. `implementedTools` is a reverse binding map, not an execution permission. Search scans only the small symbol index; articles load on demand with a bounded cache. Results declare `resultUnit=article`, so overload aliases do not consume multiple result rows. Full symbol/overload data remains in the local corpus.

Prefer one context/batch read over one AI round per name or parameter. Do not put the full vendor help into every model request. Both CAD and CAM context can be enabled; they prioritize tools without restricting legitimate cross-domain work. Missing, stale or ambiguous targets require a new read or focused selection rather than a guessed action.
