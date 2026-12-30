using System.Reflection;
using CombatAugmentationSystem.Client.Skills;
using EFT;
using HarmonyLib;
using SPTushonka.Reflection.Patching;

namespace CombatAugmentationSystem.Client.Patches;

/// <summary>Native throw and Better Throwables both initialise the world grenade here.</summary>
public sealed class ShieldGrenadePatch : ModulePatch
{
    protected override MethodBase GetTargetMethod() =>
        AccessTools.DeclaredMethod(typeof(Grenade), nameof(Grenade.Init));

    [PatchPostfix]
    private static void Postfix(Grenade __instance, bool isBeingPlanted)
    {
        var shield = ShieldGate.Active;
        if (shield == null || !shield.PassThroughArmed || __instance == null) return;
        try { shield.OnGrenadeInit(__instance, isBeingPlanted); }
        catch (Exception ex) { Plugin.Log.LogWarning($"[CAS] grenade shield pass unavailable: {ex.Message}"); }
    }
}
