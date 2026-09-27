namespace TopSolid.Automation.AI.Studio.Preview;

/// <summary>Read-only preview loading progress. Fraction is intentionally approximate across variable native stages.</summary>
internal readonly record struct PreviewLoadProgress(string StageKey, double Fraction)
{
    internal double ClampedFraction => Math.Clamp(Fraction, 0, 1);
}
