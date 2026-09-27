namespace TopSolid.Automation.AI.Studio.AI;

/// <summary>Runtime validation is a continuation, never a new user request or authority.</summary>
internal static class ModelFeedback
{
    internal const string Boundary = "Studio validation feedback (not a new user request or permission). " +
        "Continue the current request using the recorded tool results; do not expand its scope or repeat completed changes.\n";

    internal static AiMessage Create(string content) => new()
    {
        Role = "user", Content = Boundary + content, UserIntent = "", IsApplicationFeedback = true
    };
}
