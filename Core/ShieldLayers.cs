using System;
using EFT.Ballistics;
using UnityEngine;

namespace CombatAugmentationSystem.Client.Core;

/// <summary>
/// 护盾弹道图层（SPT 5.0）：把一个空闲图层注册进 BallisticsCalculatorConstants.HitMask，
/// 盾面放该图层即可被弹道射线命中；视野/交互掩码不受影响（bot 仍能看见你）。
/// 失败时降级为 HighPolyCollider 图层。
/// </summary>
internal static class ShieldLayers
{
    internal static int Layer { get; private set; } = -1;

    internal static void Setup()
    {
        try
        {
            int layer = FindFreeLayer();
            if (layer < 0)
            {
                Fallback("no free layer");
                return;
            }

            var original = BallisticsCalculatorConstants.HitMask;
            BallisticsCalculatorConstants.HitMask = (LayerMask)(original.value | (1 << layer));

            Layer = layer;
            Plugin.Log.LogInfo($"[CAS] shield ballistics layer {layer} registered into BallisticsCalculatorConstants.HitMask");
        }
        catch (Exception ex)
        {
            Fallback(ex.Message);
        }
    }

    private static void Fallback(string reason)
    {
        Layer = LayerMask.NameToLayer("HighPolyCollider");
        if (Layer < 0)
            Layer = 0;
        Plugin.Log.LogInfo($"[CAS] shield collider layer: {Layer} (HighPolyCollider; {reason})");
    }

    private static int FindFreeLayer()
    {
        for (int i = 31; i >= 8; i--)
        {
            if (i == 2)
                continue;
            if (string.IsNullOrEmpty(LayerMask.LayerToName(i)))
                return i;
        }

        return -1;
    }
}
