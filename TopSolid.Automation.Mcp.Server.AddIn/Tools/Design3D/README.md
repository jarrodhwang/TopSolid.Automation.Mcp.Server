# Design3D

Registered tools:

- `topsolid_list_points3d` — inspection/reference.
- `topsolid_get_point3d` — inspection/reference.
- `topsolid_list_shapes` — inspection/reference.
- `topsolid_get_shape_volume` — inspection/reference.
- `topsolid_get_shape_type` — inspection/reference.
- `topsolid_get_shape_vertex_point` — inspection/reference.
- `topsolid_get_face_area` — inspection/reference.
- `topsolid_get_edge_curve_type` — inspection/reference.
- `topsolid_list_shape_faces` — inspection/reference.
- `topsolid_list_shape_edges` — inspection/reference.
- `topsolid_list_shape_vertices` — inspection/reference.
- `topsolid_list_shape_summaries` — inspection/reference.
- `topsolid_color_shape_faces` — requires explicit confirmation.
- `topsolid_update_points3d` — requires explicit confirmation.
- `topsolid_create_points3d` — requires explicit confirmation.
- `topsolid_extrude_sections` — requires explicit confirmation.
- `topsolid_revolve_sections` — requires explicit confirmation.
- `topsolid_extrude_sketch` — requires explicit confirmation.
- `topsolid_revolve_sketch` — requires explicit confirmation.
- `topsolid_loft_sketch` — requires explicit confirmation.
- `topsolid_create_through_drilling` — requires explicit confirmation.
- `topsolid_create_cylinder` — requires explicit confirmation.
- `topsolid_get_modeling_guide` — offline inspection/reference; no TopSolid connection or version probe.
- `topsolid_create_extruded_rectangle` — requires explicit confirmation.

See the [current catalog](../../../docs/automation/TOOL-CATALOG.md), [Automation working model](../../../docs/automation/WORKING-MODEL.md) and root [validation report](../../../VALIDATION.md) for source contracts and runtime limits. Ordinary modeling passes the verified sketch directly to extrusion/revolution; sections remain an explicit request.
