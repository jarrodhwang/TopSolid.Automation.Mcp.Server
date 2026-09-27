# Cam/Operation

Registered tools:

- `topsolid_list_cam_operations` — inspection/reference.
- `topsolid_list_cam_scenario` — inspection/reference.
- `topsolid_list_cam_parameters` — inspection/reference.
- `topsolid_list_cam_operation_summaries` — inspection/reference.
- `topsolid_get_cam_operation_info` — inspection/reference.
- `topsolid_get_cam_parameter_value` — inspection/reference.
- `topsolid_refresh_cam_operation` — recalculates one operation through `IOperations.RefreshOperations(start, end)` with the same operation for both arguments; requires explicit confirmation.
- `topsolid_execute_cam_operation` — executes one operation through `IOperations.Execute`; requires explicit confirmation.
- `topsolid_set_cam_parameter_value` — requires explicit confirmation.
- `topsolid_pick_cam_parameter_value` — stages an exact native Ask* selection for the explicit Studio parameter editor; does not modify the operation.
- `topsolid_set_cam_parameter_selection` — applies the staged selection through the registered CAM add-in with confirmation and readback.
- `topsolid_read_cam_toolpath` — inspection/reference.

API coverage is generated from the machine-local SDK/reference cache and is not published here. See the root [validation report](../../../../VALIDATION.md) for source contracts and runtime limits.

See [typed CAM parameter editors](../../../../docs/cam/parameter-editing.md) for supported types, units, host-version checks and native add-in requirements.
