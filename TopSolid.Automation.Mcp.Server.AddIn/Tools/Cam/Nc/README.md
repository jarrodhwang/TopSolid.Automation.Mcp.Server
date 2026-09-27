# Cam/Nc

Registered tools:

- `topsolid_list_nc_files` — inspection/reference.
- `topsolid_list_cam_programs` — inspection/reference.
- `topsolid_read_nc_code` — inspection/reference.
- `topsolid_generate_nc_for_selection` — requires explicit confirmation.
- `topsolid_export_nc_file` — requires explicit confirmation.

See the [current catalog](../../../../docs/automation/TOOL-CATALOG.md) and [Automation working model](../../../../docs/automation/WORKING-MODEL.md) for source contracts and workflow boundaries.

Selected-operation generation requires at least **7.18.400.240**, the documented introduction of `INCPostProcessor.GenerateNCCodesForSelectionWithOptions`. The adapter declares that precise floor. Generation, exporting an exact returned NC entity to the user's chosen path, and document saving are separate effects. Retain native logs and receipts; a successful file generation/export is not machine execution or machining safety validation.
