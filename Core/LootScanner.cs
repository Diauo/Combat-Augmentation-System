using EFT;
using EFT.Interactive;
using EFT.InventoryLogic;
using SPTushonka.Common.Http;
using UnityEngine;

namespace CombatAugmentationSystem.Client.Core;

internal readonly record struct LootMark(Vector3 Position, float Distance, long Value, string TemplateId,
    string Name, int Count, bool InContainer);
internal readonly record struct LootProgress(Vector3 Position, float Ratio, bool Occluded);

/// <summary>Unity-thread adapter for the secondary lane. No player slots, renderers or inventory mutations.</summary>
internal sealed class LootScanner(Func<Camera, Vector3, bool> isOccluded)
{
    private readonly record struct Spot(LootItem? Loose, LootableContainer? Container);
    private const int DiscoveryBudget = 64;
    private readonly FleaPriceCache _prices = new(RequestHandler.PostJsonAsync, msg => Plugin.Log.LogWarning(msg));
    private readonly List<LootMark> _marks = new();
    private readonly Dictionary<LootKey, LootMark> _details = new();
    private LootScanLane? _lane;
    private float _elapsed;
    private float _submittedElapsed;
    private (Vector3 Position, float Remaining, float Duration, bool Occluded)? _imaging;
    private float _slowdown = 1f;
    private readonly Dictionary<string, bool> _accepted = new();
    private Dictionary<IntPtr, Spot> _nearby = new(), _building = new();
    private int _looseIndex, _containerIndex;
    private float _nextSweep, _nextRefresh, _nextWarning;
    private string _include = "", _exclude = "";
    private LootRules _rules = new("", "");

    internal IReadOnlyList<LootMark> Marks => _marks;
    internal Task? Pending { get; private set; }

    // HUD reads only the last published snapshot. Include time in flight so the ring advances
    // every frame, not in 120 ms jumps. Only a completed worker result can reveal the label.
    internal LootProgress? Progress
    {
        get
        {
            if (_imaging is not { } active) return null;
            float remaining = active.Remaining - (_submittedElapsed + _elapsed) / _slowdown;
            float ratio = Math.Clamp(1f - remaining / active.Duration, 0f, 0.99f);
            return new LootProgress(active.Position, ratio, active.Occluded);
        }
    }

    internal void Clear()
    {
        // Detached jobs own their own managed lane; no callback can publish into a later scan.
        Pending = null;
        _lane = null;
        _imaging = null;
        _elapsed = _submittedElapsed = 0;
        _slowdown = 1f;
        _details.Clear();
        _marks.Clear();
        _nearby.Clear();
        _building.Clear();
        _looseIndex = _containerIndex = 0;
        _nextSweep = _nextRefresh = 0;
    }

    internal void Tick(GameWorld world, float now, float deltaTime, float halfX, float halfY)
    {
        if (!RzConfig.LootEnabled.Value)
        {
            Clear();
            return;
        }

        try
        {
            var cam = CameraResolver.Resolve();
            if (cam == null) { Clear(); return; }
            var eye = cam.transform;
            float range = RzConfig.LootRange.Value;
            bool containers = RzConfig.LootContainers.Value;
            if (now >= _nextSweep) Discover(world, eye.position, range, containers, now);
            _elapsed += deltaTime;
            var lane = _lane ??= new LootScanLane();
            if (Pending != null)
            {
                if (!Pending.IsCompleted) return; // at most one job, never wait on the Update thread
                Pending.GetAwaiter().GetResult();
                Pending = null;
                _submittedElapsed = 0;
                _marks.Clear();
                foreach (var done in lane.Completed)
                    _marks.Add(_details[done.Key] with { Value = done.Value });

                // Only the selected item costs a ray. Unity physics must not run on the worker.
                _imaging = null;
                _slowdown = 1f;
                if (lane.Active is { } key)
                {
                    var position = _details[key].Position;
                    bool covered = isOccluded(cam, position);
                    if (covered) _slowdown += RzConfig.ScanOccludedTimePenalty.Value / 100f;
                    _imaging = (position, lane.Remaining, lane.Duration, covered);
                }
            }
            float nextEvent = Math.Min(lane.Remaining * _slowdown, lane.NextExpiry);
            if (now < _nextRefresh && _elapsed + 0.00001f < nextEvent) return;
            _nextRefresh = now + 0.12f;
            _details.Clear();
            lane.Samples.Clear();
            _prices.Poll(now);
            if (_include != RzConfig.LootInclude.Value || _exclude != RzConfig.LootExclude.Value)
            {
                _include = RzConfig.LootInclude.Value;
                _exclude = RzConfig.LootExclude.Value;
                _rules = new LootRules(_include, _exclude);
                _accepted.Clear();
            }

            foreach (var spot in _nearby.Values)
            {
                try
                {
                    var source = spot.Loose != null ? (InteractableObject)spot.Loose : spot.Container;
                    if (source == null || !source.gameObject.activeInHierarchy) continue;
                    var position = source.transform.position;
                    var local = eye.InverseTransformPoint(position);
                    if (local.sqrMagnitude > range * range) continue;
                    bool inBox = local.z > 0.1f && Mathf.Abs(local.x) <= halfX * local.z &&
                                 Mathf.Abs(local.y) <= halfY * local.z;
                    // Outside the frame, only revisit an already identified stack. Never discover
                    // a new item or price other contents of a container behind the player.
                    long sourceId = source.Pointer.ToInt64();
                    string? retainedId = inBox ? null : lane.MarkedItemId(sourceId);
                    if (!inBox && retainedId == null) continue;

                    if (spot.Loose != null)
                    {
                        Sample(lane, sourceId, spot.Loose.Item, position, local.magnitude, false, retainedId, now);
                    }
                    else if (containers && spot.Container != null)
                    {
                        var root = Il2CppCompat.TryCast<CompoundItem>(spot.Container.ItemOwner?.RootItem);
                        var grids = root?.Grids;
                        if (grids == null) continue;
                        foreach (var grid in grids)
                        {
                            if (grid == null) continue;
                            foreach (var item in Il2CppCompat.Enumerate(grid.Items))
                                Sample(lane, sourceId, item, position, local.magnitude, true, retainedId, now);
                        }
                    }
                }
                catch (Exception ex) { Report(now, ex); } // Despawned or pooled during a sweep.
            }

            float elapsed = _elapsed, slowdown = _slowdown, seconds = RzConfig.LootScanTime.Value;
            _elapsed = 0;
            if (lane.Samples.Count == 0)
            {
                _marks.Clear();
                _imaging = null;
                if (lane.HasProgress) _lane = null;
                return;
            }
            int min = RzConfig.LootMinValue.Value, max = RzConfig.LootMaxValue.Value;
            float markDuration = Math.Max(1f, RzConfig.ScanMarkDuration.Value);
            _submittedElapsed = elapsed;
            Pending = Task.Run(() => lane.Step(min, max, seconds, elapsed, slowdown, markDuration));
        }
        catch (Exception ex)
        {
            Clear();
            _nextSweep = now + 1f;
            Report(now, ex);
        }
    }

    // Walk the registered world lists in slices, never FindObjectsOfType or a whole-map loop per frame.
    // Only nearby sources survive a sweep. Re-read their current contents and aim on each refresh.
    private void Discover(GameWorld world, Vector3 origin, float range, bool containers, float now)
    {
        float radius = range + 4f;
        var loose = world.LootItems;
        int count = loose?.Count ?? 0;
        int end = Math.Min(count, _looseIndex + DiscoveryBudget);
        for (; _looseIndex < end; _looseIndex++)
        {
            try
            {
                var item = loose!.GetByIndex(_looseIndex);
                if (item == null || (item.transform.position - origin).sqrMagnitude > radius * radius ||
                    Il2CppCompat.TryCast<Corpse>(item) != null) continue;
                _building[item.Pointer] = new Spot(item, null);
            }
            catch (Exception ex) { Report(now, ex); }
        }

        var registered = containers ? world.LootList : null;
        int registeredCount = registered?.Count ?? 0;
        end = Math.Min(registeredCount, _containerIndex + DiscoveryBudget);
        for (; _containerIndex < end; _containerIndex++)
        {
            try
            {
                var box = Il2CppCompat.TryCast<LootableContainer>(registered![_containerIndex]);
                if (box != null && (box.transform.position - origin).sqrMagnitude <= radius * radius)
                    _building[box.Pointer] = new Spot(null, box);
            }
            catch (Exception ex) { Report(now, ex); }
        }

        if (_looseIndex < count || _containerIndex < registeredCount) return;
        (_nearby, _building) = (_building, _nearby);
        _building.Clear();
        _looseIndex = _containerIndex = 0;
        _nextSweep = now + 0.35f;
    }

    private void Sample(LootScanLane lane, long source, Item? item, Vector3 position, float distance,
        bool inContainer, string? retainedId, float now)
    {
        if (item == null || item.QuestItem) return;
        var key = new LootKey(source, item.Id);
        if (string.IsNullOrEmpty(key.ItemId) || (retainedId != null && key.ItemId != retainedId)) return;
        string id = item.StringTemplateId;
        if (string.IsNullOrEmpty(id)) return;
        if (!_accepted.TryGetValue(id, out bool accepted))
        {
            var template = item.Template;
            accepted = template != null && !template.Unlootable && template.CanSellOnRagfair &&
                       _rules.Matches(id, Ancestors(template));
            _accepted[id] = accepted;
        }
        if (!accepted) return;
        int count = item.StackObjectsCount;
        if (count < 1) return;
        bool inBox = retainedId == null;
        if (!_prices.TryGet(id, now, out double unit))
        {
            if (lane.MarkedItemId(source) == key.ItemId)
                lane.Samples.Add(new LootSample(key, null, count, distance, inBox));
            return;
        }
        string name = item.LocalizedShortName();
        if (string.IsNullOrWhiteSpace(name)) name = item.Template._name;
        _details[key] = new LootMark(position, distance, 0, id, name, count, inContainer);
        lane.Samples.Add(new LootSample(key, unit, count, distance, inBox));
    }

    private static IEnumerable<string> Ancestors(ItemTemplate template)
    {
        // Modded templates may contain a broken or cyclic parent link.
        var parent = template.Parent;
        for (int depth = 0; parent != null && depth < 32; depth++, parent = parent.Parent)
        {
            yield return parent.StringId;
            yield return parent._name;
        }
    }

    private void Report(float now, Exception ex)
    {
        if (now < _nextWarning) return;
        _nextWarning = now + 30f;
        Plugin.Dbg($"Loot scan skipped invalid source: {ex.Message}");
    }
}
