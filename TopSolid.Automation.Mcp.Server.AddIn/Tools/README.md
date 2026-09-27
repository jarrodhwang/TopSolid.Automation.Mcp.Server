# Typed Automation tools

Use the [generated catalog](../../docs/automation/TOOL-CATALOG.md) for current tool names, categories, confirmation/offline flags and publisher contracts. Use the [Automation working model](../../docs/automation/WORKING-MODEL.md) before adding a workflow. Domain READMEs explain intent; they are not regenerated inventories.

| Domain | Responsibility |
|---|---|
| [System](System/README.md) | Host status, object model, capabilities and local Automation API reference lookup |
| [Pdm](Pdm/README.md), [Documents](Documents/README.md) | Persistent objects, revision resolution, creation, open/save and context reads |
| [Entities](Entities/README.md), [Parameters](Parameters/README.md) | Document entities, folders, properties, typed parameters and definitions |
| [Sketch2D](Sketch2D/README.md), [Sketch3D](Sketch3D/README.md) | Frames, curves, profiles and topology; explicit sections remain separate |
| [Design2D](Design2D/README.md), [Design3D](Design3D/README.md), [Assembly](Assembly/README.md) | Typed geometry, modeling guidance and assembly occurrence workflows |
| [CAM operations](Cam/Operation/README.md), [part setup](Cam/PartSetup/README.md), [machine](Cam/Machine/README.md) | Existing CAM state, exact stage ownership, parameter edits and reviewed method preparation |
| [CAM simulation](Cam/Simulation/README.md), [NC](Cam/Nc/README.md), [postprocessor](Cam/Postprocessor/README.md) | Separate simulation/verification, generated NC, export and configured postprocessor contracts |
| [Tooling](Tooling/README.md), [cutting conditions](Cam/CuttingConditions/README.md) | Tools and explicitly requested cutting-condition documents; operation settings use CAM parameters |
| [Drafting](Drafting/README.md), [Electrode](Electrode/README.md), [CAE](Cae/README.md), [License](License/README.md) | Domain inspection and availability checks |

CAM technology folders (2D, 3D, 4D, 3+2D, 5D, MillTurn and Robot) are organization points. They do not create new vendor interfaces. Automation uses the published shared CAM contracts.

## Extending a tool

1. Read the exact Automation method contract, remarks, version availability and units; verify the configured SDK. ADS signatures and product menu commands are not Automation evidence.
2. Put typed calls in the owning domain/Automation adapter. Register exact schemas through `ToolDefinition`; include `ApiRefs` bindings. Keep confirmation, schema validation, stage selection and receipt handling in the existing shared path.
3. Set `offline:true` only for a read-only tool that never accesses TopSolid. Set an exact `minimumTopSolidVersion` when a member was introduced in a later patch; the broad category floor is insufficient for that member.
4. For content edits use the shared modification/revision handling. Persistent PDM, opening/saving and file output need their own explicit effect and partial-failure receipts.
5. Keep reads bounded. Use shared paging with `nextOffset`; resolve display metadata only for requested rows. Prefer context/batch tools to extra model turns.
6. Add meaningful guard/receipt regression coverage; regenerate discovery and the catalog using [reference tooling](../../scripts/ApiReference/README.md). Describe native validation separately from offline tests.

`AutomationWorkflowRules` is the shared source for core model/offline-help semantics. Argument names and limits belong to schemas. Do not introduce a generic reflection, ADS, shell or arbitrary file-access dispatcher to bypass the typed tools.
