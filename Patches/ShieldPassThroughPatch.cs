using System;
using System.Reflection;
using EFT;
using EFT.Ballistics;
using HarmonyLib;
using CombatAugmentationSystem.Client.Skills;
using SPTushonka.Reflection.Patching;
using UnityEngine;

namespace CombatAugmentationSystem.Client.Patches;

/// <summary>
/// 护盾单向穿透（实例路径）：Shot.IsHitIgnored 命中过滤——
/// 主玩家自己的射击忽略盾面碰撞体（敌人子弹正常命中盾面）。
/// </summary>
public sealed class ShieldPassThroughPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod() =>
        AccessTools.Method(typeof(Shot), nameof(Shot.IsHitIgnored), new[] { typeof(RaycastHit) });

    [PatchPostfix]
    private static void Postfix(Shot __instance, RaycastHit hit, ref bool __result)
    {
        if (__result)
            return;

        var gate = ShieldGate.Active;
        if (gate == null || !gate.PassThroughArmed)
            return;

        if (gate.IsShieldCollider(hit.collider) && gate.IsOwnerShot(__instance))
        {
            Plugin.Dbg($"shield predicate ignore (instance): raidId={__instance.PlayerRaidId}");
            __result = true;
        }
    }
}

/// <summary>
/// 护盾单向穿透（终极保险）：Shot.CheckCollision 谓词包裹（IL2CPP 委托版）——
/// 在子弹碰撞扫描入口把主人的射击从"命中过滤"中直接剔除。
/// 仅在护盾激活期间包裹，其余时间零开销。
/// </summary>
public sealed class ShieldCheckCollisionPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod() =>
        AccessTools.Method(typeof(Shot), nameof(Shot.CheckCollision),
            new[]
            {
                typeof(Vector3),
                typeof(Vector3),
                typeof(LayerMask),
                typeof(LayerMask),
                typeof(Il2CppSystem.Func<RaycastHit, bool>),
            });

    [PatchPrefix]
    private static void Prefix(Shot __instance, ref Il2CppSystem.Func<RaycastHit, bool>? isHitIgnoredTest)
    {
        var gate = ShieldGate.Active;
        if (gate == null || !gate.PassThroughArmed)
            return;

        var original = isHitIgnoredTest;
        var shot = __instance;

        isHitIgnoredTest = (Il2CppSystem.Func<RaycastHit, bool>)(Func<RaycastHit, bool>)(hit =>
        {
            try
            {
                if (original != null && original.Invoke(hit))
                    return true;
            }
            catch
            {
            }

            try
            {
                return gate.IsShieldCollider(hit.collider) && gate.IsOwnerShot(shot);
            }
            catch
            {
                return false;
            }
        });
    }
}

/// <summary>
/// 护盾单向穿透（静态路径）：通过桥接身份比对主玩家射击。
/// </summary>
public sealed class ShieldPassThroughStaticPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod() =>
        AccessTools.Method(typeof(Shot), nameof(Shot.IsHitIgnored),
            new[] { typeof(IObserverToPlayerBridge), typeof(RaycastHit), typeof(bool) });

    [PatchPostfix]
    private static void Postfix(IObserverToPlayerBridge player, RaycastHit hit, ref bool __result)
    {
        if (__result)
            return;

        var gate = ShieldGate.Active;
        if (gate == null || !gate.PassThroughArmed)
            return;

        if (gate.IsShieldCollider(hit.collider) && gate.IsOwnerShooter(player))
        {
            Plugin.Dbg("shield predicate ignore (static-bridge)");
            __result = true;
        }
    }
}

/// <summary>
/// IL2CPP 盾面弹道拦截补丁（替代 Mono 时代的 BallisticCollider 子类虚函数覆写）：
///  · 主人射击 → 返回 true 直接穿行，不扣耐久、不闪光；
///  · 敌方射击 → 回调扣耐久与局部受击涟漪，返回 false 彻底拦截（子弹停在盾面）。
/// </summary>
public sealed class ShieldBallisticIsPenetratedPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod() =>
        AccessTools.Method(typeof(BallisticCollider), nameof(BallisticCollider.IsPenetrated),
            new[] { typeof(Shot), typeof(Vector3) });

    [PatchPrefix]
    private static bool Prefix(BallisticCollider __instance, Shot shot, Vector3 hitPoint, ref bool __result)
    {
        var gate = ShieldGate.Active;
        if (gate == null || !gate.IsShieldBallistic(__instance))
            return true;

        __result = gate.HandleBallisticPenetrationCheck(shot, hitPoint);
        return false;
    }
}

/// <summary>
/// IL2CPP 盾面跳弹禁止补丁：立场盾吸收弹丸能量，不触发物理跳弹。
/// </summary>
public sealed class ShieldBallisticDeflectsPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod() =>
        AccessTools.Method(typeof(BallisticCollider), nameof(BallisticCollider.Deflects),
            new[] { typeof(float), typeof(Shot), typeof(Vector3), typeof(Vector3), typeof(Vector3) });

    [PatchPrefix]
    private static bool Prefix(BallisticCollider __instance, ref bool __result)
    {
        var gate = ShieldGate.Active;
        if (gate == null || !gate.IsShieldBallistic(__instance))
            return true;

        __result = false;
        return false;
    }
}
