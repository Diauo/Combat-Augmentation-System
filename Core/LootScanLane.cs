namespace CombatAugmentationSystem.Client.Core;

// A new stack in the same box (or pooled world object) must earn its own scan.
internal readonly record struct LootKey(long Source, string ItemId);
internal readonly record struct LootSample(LootKey Key, double? UnitPrice, int Count, float Distance, bool InBox = true);
internal readonly record struct RankedLoot(LootKey Key, long Value, float Distance, bool InBox);

/// <summary>
/// One independent value-priority scanner. The worker owns the lane exclusively until the job finishes.
/// Only managed snapshots cross this boundary; no Unity, IL2CPP, plugin config or live collections here.
/// </summary>
internal sealed class LootScanLane
{
    // One winning stack per world source. Keep its identity even when its quote is refreshing.
    private record struct State(string ItemId, float Work = 0, float MarkRemaining = 0);
    private readonly List<RankedLoot> _ranked = new();
    private Dictionary<long, State> _progress = new(), _next = new();

    internal List<LootSample> Samples { get; } = new();
    internal List<RankedLoot> Completed { get; } = new();
    internal LootKey? Active { get; private set; }
    internal float Duration { get; private set; }
    internal float Remaining { get; private set; } = float.PositiveInfinity;
    internal float NextExpiry { get; private set; } = float.PositiveInfinity;
    internal bool HasProgress => _progress.Count != 0;

    internal string? MarkedItemId(long source) =>
        _progress.TryGetValue(source, out var state) && state.MarkRemaining > 0 ? state.ItemId : null;

    internal void Step(int min, int max, float seconds, float elapsed, float slowdown, float markDuration)
    {
        _ranked.Clear();
        foreach (var sample in Samples)
        {
            // A missing quote temporarily hides a known mark. A valid price outside the filter drops it.
            long total = 0;
            if (sample.UnitPrice is double price && !LootRules.TryValue(price, sample.Count, min, max, out total))
                continue;
            _ranked.Add(new RankedLoot(sample.Key, total, sample.Distance, sample.InBox));
        }
        _ranked.Sort(static (a, b) =>
        {
            int order = b.Value.CompareTo(a.Value);
            if (order == 0) order = a.Distance.CompareTo(b.Distance);
            return order != 0 ? order : string.CompareOrdinal(a.Key.ItemId, b.Key.ItemId);
        });

        var previous = Active;
        Active = null;
        Duration = seconds;
        Remaining = float.PositiveInfinity;
        NextExpiry = float.PositiveInfinity;
        Completed.Clear();
        _next.Clear();
        foreach (var item in _ranked)
        {
            // Each box contributes only the highest matching stack, after the price filter.
            long source = item.Key.Source;
            if (_next.ContainsKey(source)) continue;
            if (!_progress.TryGetValue(source, out var state) || state.ItemId != item.Key.ItemId)
                state = new State(item.Key.ItemId);

            if (state.MarkRemaining > 0)
            {
                // Match human marks: returning pauses the remaining budget, it never refills it.
                if (item.InBox)
                    state.MarkRemaining = Math.Min(state.MarkRemaining, markDuration);
                else
                {
                    state.MarkRemaining -= elapsed;
                    if (state.MarkRemaining <= 0.00001f) continue;
                    NextExpiry = Math.Min(NextExpiry, state.MarkRemaining);
                }
            }
            else
            {
                // Only the selected stack earns work. An unfinished scan cannot continue outside.
                if (!item.InBox || item.Value == 0) continue;
                if (item.Key == previous) state.Work += elapsed / slowdown;
                if (state.Work + 0.00001f >= seconds)
                    state.MarkRemaining = markDuration;
                else if (Active == null)
                {
                    Active = item.Key;
                    Remaining = seconds - state.Work;
                }
            }
            if (state.MarkRemaining > 0 && item.Value > 0)
                Completed.Add(item);
            _next[source] = state;
        }
        (_progress, _next) = (_next, _progress);
    }
}
