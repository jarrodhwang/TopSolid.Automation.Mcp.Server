# CAM parameter editors

Properties and selected Parameters share one typed editor. Boolean and enum values use selection-only lists. Real values show units and convert to native SI on submission. Bound, FeedRate and SpindleRate expose their native mode and numeric component. A mode-only change preserves the stored numeric component; refresh the mode before editing a value whose unit changes with that mode.

Native `IUnits` conversions supply display symbols, scales and offsets, including tooth/revolution feed rates and temperature. Conversion metadata is cached per read batch and checked for reversible conversion. Units with unavailable metadata retain an explicit SI display or the established basic-unit conversion; they are never inferred from a parameter's name.

The composite setter adapter is enabled for the inspected TopSolid 7.20.400.128 implementation, which accepts SmartInteger modes and SmartReal components although the public SetValue remarks still describe scalar-only support. A native refusal, unit change or mismatched readback aborts the undo transaction. Other host versions retain inspection without advertising this adapter until their implementation is verified.

Geometry editors use the registered Studio CAM add-in to discover each parameter's actual native handle type. `Select in TopSolid` routes to `IUser.AskFace[List]`, `AskEdge[List]`, `AskShape[s]`, `AskPoint3D[List]`, `AskDirection3D`, `AskAxis3D`, `AskPlane3D` or `AskFrame3D[List]`. No routing is inferred from a localized parameter name. Unsupported native handles and genuinely computed/read-only parameters remain visible with a reason.

Selection does not modify the operation. It creates a server-owned receipt tied to the exact operation, parameter, host process and previous value, expiring after 20 minutes. Apply uses the normal prepare/review/confirm transaction and verifies the resulting native objects. Escape cancels in TopSolid. The target document must already be active; the picker neither opens nor switches documents. The transport waits for native interaction to finish instead of killing it at the ordinary 30-second read timeout. The picker is available only to Studio's explicit editor workflow, not the model's tool catalog.

Native reference and formula metadata is retained when the bridge supplies it. Literal edits still replace definitions, and the editor says so. Partial read failures keep the row visible and allow an individual retry. Serialized values are formatted as values/names instead of JSON, while genuine text parameters retain their literal text.

The native bridge needs the updated DLL and a valid TopSolid registration certificate; see [installation](../../TopSolid.Automation.CamPreview.AddIn/README.md). A missing bridge does not prevent scalar/composite editing, but geometry editing is unavailable until the add-in loads. Native DLLs are not patched and registration is not bypassed.

Validation covers type/enum/unit constraints, composite readback/refusal, picker cancellation and exact item identity, UI draft retention, confirmation refusal, transport cancellation and light/dark layouts. Build and mocked-contract results do not prove native geometry application. Qualify geometry writes and Undo in a disposable CAM document with the registered add-in before deployment.
