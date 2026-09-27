namespace TopSolid.Automation.AI.Studio.Settings;

/// <summary>Display-only graphics preferences. The current WPF viewport backend is Direct3D 11.</summary>
public sealed record GraphicsPreferences(string Api = "direct3d11", string Quality = "high")
{
    internal static GraphicsPreferences Current { get; set; } = new();

    internal static string NormalizeApi(string? value) => value?.ToLowerInvariant() switch
    {
        "direct3d11" or "direct3d12" or "vulkan" => value.ToLowerInvariant(),
        "auto" => "direct3d11",
        _ => "direct3d11"
    };

    internal static string NormalizeQuality(string? value) => value?.ToLowerInvariant() switch
    {
        "lowest" or "low" or "medium" or "high" or "maximum" => value.ToLowerInvariant(),
        _ => "high"
    };
}
