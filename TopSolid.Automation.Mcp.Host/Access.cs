using System.Security.Cryptography;
using System.Text;
using Newtonsoft.Json.Linq;
using TopSolid.Automation.Mcp.Contracts;

namespace TopSolid.Automation.Mcp.Host;

public enum AccessMode { ReadOnly, Confirm, Trusted }
public enum Decision { Deny, Confirm, Allow }
public enum Effect { Modeling, Parameters, Documents, Save, Delete, Pdm, CheckIn, Cam, Calculation, Simulation, GenerateNc, ExportNc }

public sealed class Client
{
    public string Name { get; set; } = "";
    public string TokenHash { get; set; } = "";
    public AccessMode Mode { get; set; }
    public Dictionary<Effect, Decision> Rules { get; set; } = new();

    public string Issue()
    {
        var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        TokenHash = Convert.ToHexString(SHA256.HashData(Encoding.ASCII.GetBytes(token)));
        return token;
    }

    public Decision Decide(Operation op)
    {
        if (op.ReadOnly) return Decision.Allow;
        if (Mode == AccessMode.ReadOnly || op.Effects.Length == 0) return Decision.Deny;
        if (Mode == AccessMode.Confirm) return Decision.Confirm;
        if (Mode != AccessMode.Trusted) return Decision.Deny;
        return op.Effects.Select(e => Rules.TryGetValue(e, out var d) && Enum.IsDefined(d) ? d : Decision.Deny).Min();
    }
}

public sealed class Settings
{
    public string Address { get; set; } = "127.0.0.1";
    public int Port { get; set; } = 7443;
    public string Certificate { get; set; } = "";
    public TopSolidConnectionOptions Target { get; set; } = new();
    public List<Client> Clients { get; set; } = new();

    public Client? Authenticate(string header)
    {
        if (header.Length != 71 || !header.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase)) return null;
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(header[7..]));
        return Clients.FirstOrDefault(c => c.TokenHash.Length == 64 &&
            CryptographicOperations.FixedTimeEquals(hash, Convert.FromHexString(c.TokenHash)));
    }
}

public sealed record Operation(string Name, string Category, int Minimum, bool ReadOnly, JObject Schema, Effect[] Effects)
{
    public static Operation From(JObject tool)
    {
        var name = (string)tool["name"]!;
        var meta = (JObject)tool["_meta"]!;
        var read = (bool?)tool["annotations"]?["readOnlyHint"] == true && (bool?)meta["topsolid/requiresConfirmation"] == false;
        return new(name, (string)meta["topsolid/category"]!, (int)meta["topsolid/minimumVersionValue"]!,
            read, tool, read ? [] : Classify(name));
    }

    // Explicit registration: a new action cannot inherit unattended execution from its display category.
    static Effect[] Classify(string name) => name switch
    {
        "topsolid_export_nc_file" => [Effect.ExportNc],
        "topsolid_generate_nc_for_selection" => [Effect.GenerateNc],
        "topsolid_execute_cam_operation" or "topsolid_refresh_cam_operation" => [Effect.Calculation],
        "topsolid_execute_cam_method" => [Effect.Cam, Effect.Calculation],
        "topsolid_apply_cam_color_plan" => [Effect.Cam, Effect.Modeling],
        "topsolid_set_cam_parameter_value" or "topsolid_set_cam_parameter_selection" => [Effect.Cam, Effect.Parameters],
        "topsolid_simulate_cam_operation" or "topsolid_verify_all_cam_operations" or "topsolid_verify_cam_operation" => [Effect.Simulation],
        "topsolid_save_document" or "topsolid_save_documents" => [Effect.Save],
        "topsolid_check_in_pdm_objects" => [Effect.CheckIn],
        "topsolid_delete_pdm_documents" => [Effect.Delete, Effect.Pdm],
        "topsolid_delete_elements" or "topsolid_delete_sketch2d_items" => [Effect.Delete, Effect.Modeling],
        "topsolid_create_document" or "topsolid_create_part_document" => [Effect.Pdm, Effect.Documents, Effect.Save],
        "topsolid_create_folder" or "topsolid_create_project" or "topsolid_restore_pdm_documents" or "topsolid_update_pdm_objects" => [Effect.Pdm],
        "topsolid_create_parameter_expressions" or "topsolid_create_parameters" or "topsolid_set_parameter_expressions" or
        "topsolid_set_parameter_value" or "topsolid_set_parameter_values" => [Effect.Parameters],
        "topsolid_open_document" or "topsolid_open_document_by_name" or "topsolid_rebuild_document" or "topsolid_rename_document" or
        "topsolid_set_document_universal_id" or "topsolid_update_document" => [Effect.Documents],
        "topsolid_include_assembly_document" or "topsolid_translate_assembly_inclusion" or "topsolid_create_points2d" or
        "topsolid_update_points2d" or "topsolid_color_shape_faces" or "topsolid_create_cylinder" or "topsolid_create_extruded_rectangle" or
        "topsolid_create_points3d" or "topsolid_create_through_drilling" or "topsolid_extrude_sections" or "topsolid_extrude_sketch" or
        "topsolid_loft_sketch" or "topsolid_revolve_sections" or "topsolid_revolve_sketch" or "topsolid_update_points3d" or
        "topsolid_create_entity_folders" or "topsolid_move_entities" or "topsolid_rename_element" or "topsolid_set_element_visibility" or
        "topsolid_set_entity_colors" or "topsolid_translate_element" or "topsolid_translate_elements" or "topsolid_update_elements" or
        "topsolid_append_sketch_contour" or "topsolid_create_circle2d" or "topsolid_create_contour2d" or "topsolid_create_heart_sketch" or
        "topsolid_create_rectangle2d" or "topsolid_create_sketch_profiles" or "topsolid_create_sketch_section" or "topsolid_create_sketches2d" or
        "topsolid_set_sketch2d_items_fixed" or "topsolid_set_sketch_item_fixed" or "topsolid_create_polyline3d" or
        "topsolid_create_sketch3d_curves" => [Effect.Modeling],
        _ => []
    };
}
