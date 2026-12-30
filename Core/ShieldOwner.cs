using EFT;
using EFT.Ballistics;

namespace CombatAugmentationSystem.Client.Core;

/// <summary>Identify the local projectile without treating a nearby shooter as its owner.</summary>
internal static class ShieldOwner
{
    // Raid IDs are signed. A missing ID must not match a second missing ID.
    private static bool? FromId(int id, int mainId) =>
        id is 0 or -1 || mainId is 0 or -1 ? null : id == mainId;

    internal static bool? FromBridge(GameWorld world, Player main, IObserverToPlayerBridge? shooter)
    {
        if (main == null || shooter == null) return null;
        try
        {
            var player = shooter.iPlayer;
            if (player != null)
                return Il2CppCompat.Same(player, main) || player.IsYourPlayer;
        }
        catch { /* An observed bridge can outlive its player. */ }

        try
        {
            // Do not cache a null bridge during spawn, or a bridge from a previous player.
            var self = world.GetEverExistedBridgeByRaidID(main.RaidId);
            if (self != null && Il2CppCompat.Same(self, shooter)) return true;
        }
        catch { /* No bridge yet. */ }
        return null;
    }

    internal static bool OwnsShot(GameWorld world, Player main, Shot shot)
    {
        if (main == null || shot == null) return false;
        try
        {
            if (FromId(shot.PlayerRaidId, main.RaidId) is bool byId) return byId;
            if (FromBridge(world, main, shot.Player) is bool owner) return owner;
        }
        catch { /* A missing shooter must not prevent an exact weapon match. */ }

        try
        {
            var weapon = shot.Weapon;
            return weapon != null && Il2CppCompat.Same(weapon, main.HandsController?.Item);
        }
        catch { return false; }
    }

    internal static bool OwnsGrenade(GameWorld world, Player main, Grenade grenade)
    {
        if (main == null) return false;
        return FromId(grenade.PlayerRaidId, main.RaidId) ?? FromBridge(world, main, grenade.Player) == true;
    }
}
