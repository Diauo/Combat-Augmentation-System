namespace CombatAugmentationSystem.Client.Core;

/// <summary>Pure scan rules. Type keys are EFT template ancestors, not translated display names.</summary>
internal sealed class LootRules(string include, string exclude)
{
    private readonly HashSet<string> _include = Parse(include);
    private readonly HashSet<string> _exclude = Parse(exclude);

    private static HashSet<string> Parse(string text) => new(
        text.Split([',', '，', ';', '；'], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries),
        StringComparer.OrdinalIgnoreCase);

    internal bool Matches(string templateId, IEnumerable<string> ancestors)
    {
        if (_exclude.Contains(templateId)) return false;
        bool allowed = _include.Count == 0 || _include.Contains(templateId);
        if (allowed && _exclude.Count == 0) return true;
        foreach (string key in ancestors)
        {
            if (_exclude.Contains(key)) return false;
            if (_include.Contains(key)) allowed = true;
        }
        return allowed;
    }

    // Counting thresholds reached is equivalent to sorting them, including ties, without allocations.
    internal static int Tier(long value, int second, int third, int fourth) =>
        1 + (value >= second ? 1 : 0) + (value >= third ? 1 : 0) + (value >= fourth ? 1 : 0);

    internal static bool TryValue(double unitPrice, int count, int min, int max, out long value)
    {
        value = 0;
        if (count <= 0 || !double.IsFinite(unitPrice) || unitPrice <= 0) return false;
        double total = Math.Round(unitPrice * count, MidpointRounding.AwayFromZero);
        if (total < 1 || total >= long.MaxValue || total < min || (max > 0 && total > max)) return false;
        value = (long)total;
        return true;
    }
}
