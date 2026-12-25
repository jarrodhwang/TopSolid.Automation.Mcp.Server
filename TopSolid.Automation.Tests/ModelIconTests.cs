using TopSolid.Automation.AI.Studio.AI;
using Newtonsoft.Json.Linq;
using TopSolid.Automation.AI.Studio.Appearance;

namespace TopSolid.Automation.Tests;

internal static class ModelIconTests
{
    public static Task Run()
    {
        Check.Equal("mistral-ai-icon.png",
            ModelIconCatalog.ResolveIconResource("Ollama", "", "mistral-small-3-24b-q4_K_M-mistral:latest"),
            "Local Mistral model icon");
        Check.Equal("qwen-ai-icon.png",
            ModelIconCatalog.ResolveIconResource("Ollama", "", "qwen2.5:latest"),
            "Local Qwen model icon");
        Check.Equal("claude-color.png",
            ModelIconCatalog.ResolveIconResource("OpenAI-compatible", "anthropic", "claude-sonnet"),
            "Cloud Claude icon");
        Check.Equal("meta-icon.png",
            ModelIconCatalog.ResolveIconResource("OpenAI-compatible", "openrouter", "meta-llama/llama-4"),
            "OpenRouter model-family icon");
        Check.Equal("google-gemma-ai-icon.png",
            ModelIconCatalog.ResolveIconResource("Ollama", "", "gemma3:12b"),
            "Local Gemma model icon");
        Check.Equal("ollama-icon.png",
            ModelIconCatalog.ResolveIconResource("Ollama", "", "custom-local-model"),
            "Unknown local model must use the Ollama icon");

        var options = ModelIconCatalog.CreateOptions(["a", "a", "b"], "Ollama", "");
        Check.Equal(2, options.Count, "Model selector should de-duplicate model IDs");
        Check.Equal("a", options[0].ToString(), "Model option ToString must preserve the API model ID");
        Check.True(options[0].IconUri?.ToString().Contains("Assets/Providers/", StringComparison.Ordinal) == true,
            "Model option icon must use the packaged provider asset");
        Check.True(ModelIconCatalog.CreateOptions(["gpt-oss"], "Ollama", "")[0].IconPlateBrush != System.Windows.Media.Brushes.Transparent,
            "White model artwork must have a contrast plate");
        Check.True(ModelIconCatalog.CreateOptions(["custom-local-model"], "Ollama", "")[0].IconPlateBrush != System.Windows.Media.Brushes.Transparent,
            "Black Ollama artwork must have a contrast plate");
        Check.Equal(24d, ModelIconCatalog.CreateOptions(["gemma3:12b"], "Ollama", "")[0].IconSize,
            "Gemma artwork must remain legible at selector size");

        Check.Equal("document-part-setting", TopSolidIcons.DocumentKey(JObject.Parse("{extension:'.TopNewPrtSet'}")),
            "TopSolid part-setting extension must use the native PRTSET icon");
        Check.Equal("document-part-setting", TopSolidIcons.DocumentKey(JObject.Parse("{extension:'.TopPrtSet'}")),
            "Legacy part-setting extension must use the native PRTSET icon");
        Check.Equal("document-millturn-method", TopSolidIcons.DocumentKey(JObject.Parse("{typeFullName:'TopSolid.Cam.NC.MillTurn.DB.Methods.Documents.MillTurnMethodDocument'}")),
            "CAM method document type must use the native method icon");
        foreach (var key in new[] { "document-part-setting", "document-millturn-method" })
            Check.True(TopSolidIcons.Get(key) is System.Windows.Media.ImageSource, "Missing packaged document icon: " + key);
        return Task.CompletedTask;
    }
}
