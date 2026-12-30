using EFT;

namespace CombatAugmentationSystem.Client.Core;

/// <summary>Positive relationship evidence only. Rechecked before admission on every world refresh.</summary>
internal static class FriendlyTargets
{
    // VisitAPI is optional. Bind once on the first raid, after all BepInEx plugins have loaded.
    private static readonly Func<string, bool>? IsEscort = FindEscortCheck();

    private static Func<string, bool>? FindEscortCheck()
    {
        try
        {
            var raid = AppDomain.CurrentDomain.GetAssemblies()
                .Select(a => a.GetType("VisitAPI.Client.EscortRaid", throwOnError: false))
                .FirstOrDefault(t => t != null);
            return raid?.GetMethod("IsEscortProfile", [typeof(string)])?.CreateDelegate<Func<string, bool>>();
        }
        catch (Exception ex)
        {
            Plugin.Dbg($"VisitAPI escort check unavailable: {ex.Message}");
            return null;
        }
    }

    internal static bool IsFriendly(Player self, Player other)
    {
        bool squad = false;
        try
        {
            // Fika 3.0's IsGroupMember uses precisely this ID. Observed AI does not get it.
            var groupId = other.GroupId;
            if (groupId == "Fika") return true;
            squad = SameSquad(self.GroupId, groupId) || SameSquad(self.TeamId, other.TeamId);
        }
        catch { /* Partial profiles during spawn: try other sources. */ }

        if (IsEscort != null)
        {
            try
            {
                var id = other.Profile?.Id;
                if (!string.IsNullOrEmpty(id) && IsEscort(id)) return true;
            }
            catch { /* A missing optional API must not break native relationship checks. */ }
        }

        if (!RzConfig.ScanExcludeFriendlyAI.Value) return squad;
        try
        {
            var bot = other.AIData?.BotOwner;
            if (bot == null) return squad; // remote AI may have no local brain
            var group = bot.BotsGroup;
            // A provoked bot may still have an old team ID or follow order.
            if (Il2CppCompat.Same(bot.Memory?.GoalEnemy?.Person, self) || group?.IsEnemy(self) == true)
                return false;
            if (squad || group?.IsAlly(self) == true) return true;

            var leader = bot.BotFollower?.BossToFollow?.Player();
            if (leader != null && (Il2CppCompat.Same(leader, self) || leader.GroupId == "Fika" ||
                                   SameSquad(self.GroupId, leader.GroupId))) return true;
            return bot.PlayerFollowData?.IsFollower(self) == true;
        }
        catch
        {
            // No assumption based on faction, role, lack of aggression or a missing brain.
            return squad;
        }
    }

    private static bool SameSquad(string? a, string? b) => !string.IsNullOrWhiteSpace(a) && a == b &&
        a is not ("0" or "-1" or "None" or "Default" or "USEC" or "BEAR" or "Savage" or "Scav" or "PMC");
}
