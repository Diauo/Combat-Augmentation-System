using EFT;
using UnityEngine;

namespace CombatAugmentationSystem.Client.Core;

/// <summary>Ignore only the outgoing grenade/field pair, never a shared map layer.</summary>
internal sealed class ShieldThrows
{
    private readonly record struct Pair(Grenade Grenade, Collider Body, Collider Field, float Deadline);
    private readonly List<Pair> _pairs = new();

    internal void OnInit(GameWorld world, Player main, Collider? field, Grenade grenade, bool planted, float now)
    {
        // Pooled grenades may be reinitialised for another player before the next tick.
        for (int i = _pairs.Count - 1; i >= 0; --i)
            if (Il2CppCompat.Same(_pairs[i].Grenade, grenade)) Restore(i);

        if (planted || field == null || !ShieldOwner.OwnsGrenade(world, main, grenade)) return;
        var body = grenade.Rigidbody;
        if (body == null) return;
        foreach (var collider in body.GetComponentsInChildren<Collider>())
        {
            if (collider == null || !collider.enabled || collider.isTrigger ||
                !Il2CppCompat.Same(collider.attachedRigidbody, body) || Physics.GetIgnoreCollision(collider, field))
                continue;

            Physics.IgnoreCollision(collider, field, true);
            _pairs.Add(new Pair(grenade, collider, field, now + 1f));
            Plugin.Dbg($"shield grenade pass: raidId={grenade.PlayerRaidId} grenade={grenade.Id}");
        }
    }

    internal void Tick(float now)
    {
        for (int i = _pairs.Count - 1; i >= 0; --i)
        {
            var p = _pairs[i];
            try
            {
                // Stop at the first bounce. The expanded front is at local z=0.809;
                // leave room for the capsule before restoring contact on a return flight.
                if (now < p.Deadline && p.Grenade != null && !p.Grenade._isDestroyed &&
                    p.Grenade.CollisionNumber == 0 && p.Body != null && p.Field != null &&
                    p.Field.transform.InverseTransformPoint(p.Body.bounds.center).z < 1f)
                    continue;
            }
            catch (Exception ex) { Plugin.Dbg($"shield grenade tracking ended: {ex.Message}"); }
            Restore(i);
        }
    }

    internal void Clear()
    {
        while (_pairs.Count != 0) Restore(_pairs.Count - 1);
    }

    private void Restore(int index)
    {
        var pair = _pairs[index];
        _pairs.RemoveAt(index);
        try
        {
            if (pair.Body != null && pair.Field != null)
                Physics.IgnoreCollision(pair.Body, pair.Field, false);
        }
        catch (Exception ex) { Plugin.Dbg($"shield grenade cleanup failed: {ex.Message}"); }
    }
}
