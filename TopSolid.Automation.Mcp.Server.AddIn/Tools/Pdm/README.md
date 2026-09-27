# Pdm

Registered tools:

- `topsolid_list_projects` — inspection/reference.
- `topsolid_list_libraries` — inspection/reference.
- `topsolid_get_current_project` — inspection/reference.
- `topsolid_get_selected_pdm_objects` — inspection/reference.
- `topsolid_search_projects` — inspection/reference.
- `topsolid_search_documents` — inspection/reference.
- `topsolid_list_major_revisions` — inspection/reference.
- `topsolid_list_minor_revisions` — inspection/reference.
- `topsolid_resolve_pdm_document` — inspection/reference.
- `topsolid_resolve_pdm_documents` — inspection/reference.
- `topsolid_find_pdm_documents` — inspection/reference.
- `topsolid_list_pdm_document_revisions` — inspection/reference.
- `topsolid_get_modeling_context` — inspection/reference.
- `topsolid_update_pdm_objects` — requires explicit confirmation.
- `topsolid_delete_pdm_documents` — requires explicit confirmation.
- `topsolid_restore_pdm_documents` — requires explicit confirmation.
- `topsolid_check_in_pdm_objects` — requires explicit confirmation.
- `topsolid_inspect_pdm_objects` — inspection/reference.
- `topsolid_get_pdm_object_info` — inspection/reference.
- `topsolid_list_pdm_children` — inspection/reference.
- `topsolid_get_template_projects` — inspection/reference.
- `topsolid_create_project` — requires explicit confirmation.
- `topsolid_create_folder` — requires explicit confirmation.
- `topsolid_create_document` — requires explicit confirmation; optionally opens and saves the new document with `openAndSave=true`.
- `topsolid_list_document_types` — inspection/reference.
- `topsolid_get_document_creation_context` — inspection/reference.
- `topsolid_create_part_document` — requires explicit confirmation; legacy compatibility only. Studio uses `topsolid_create_document` with an explicit native extension, including `.TopPrt`.

API coverage is generated from the machine-local SDK/reference cache and is not published here. See the root [validation report](../../../VALIDATION.md) for source contracts and runtime limits.
