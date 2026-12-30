using System;
using BepInEx;
using BepInEx.Logging;
using BepInEx.Unity.IL2CPP;
using Comfort.Common;
using EFT;
using Il2CppInterop.Runtime.Attributes;
using Il2CppInterop.Runtime.Injection;
using Il2CppInterop.Runtime.InteropTypes;
using CombatAugmentationSystem.Client.Core;
using CombatAugmentationSystem.Client.Patches;
using UnityEngine;

namespace CombatAugmentationSystem.Client;

/// <summary>
/// Combat Augmentation System（Tushonka-800）— 战术增强系统（客户端，SPT 5.0 / IL2CPP 线）。
/// 技能：①扫描仪（屏幕扫描框 + 逐目标成像 + 描边与被遮挡部分灰白斜线标记）
///      ②立场盾（一体化科幻弧形护盾 + 弹道实体拦截 + 单向穿透 + 零滞后实时跟随）
///      ③超频 COMBAT OVERDRIVE（绝境战斗增益包）。
/// 资源机制：技能消耗能量（食物回填）；技能冷却消耗水分，冷却中按技能键可切换加速。
/// 交互：按住技能键弹轮盘（选择）→ 单击技能键触发选中技能；技能冷却中单击 = 切换加速冷却。
/// Target: SPT 5.0 (BepInEx 6 + IL2CPP + Unity 6)
/// </summary>
[BepInPlugin(PluginGuid, PluginName, PluginVersion)]
[BepInDependency("com.sptushonka.core")]
public sealed class Plugin : BasePlugin
{
    public const string PluginGuid = "com.rz99.combat-augmentation-system";
    public const string PluginName = "Combat Augmentation System";
    public const string PluginVersion = "2.3.4";

    internal static Plugin Instance = null!;
    internal new static ManualLogSource Log = null!;

    public override void Load()
    {
        Instance = this;
        Log = base.Log;

        RegisterIl2CppType<PluginHost>();
        RegisterIl2CppType<RaidManager>();

        RzConfig.Bind(Config);
        ShieldLayers.Setup();

        try
        {
            new WheelCommandBlockPatch().Enable();
            new WheelAxesBlockPatch().Enable();
            Log.LogInfo($"[CAS] {PluginVersion} loaded for SPT 5.0 (wheel input block enabled)");
        }
        catch (Exception ex)
        {
            Log.LogError($"[CAS] Failed to enable input-block patches: {ex}");
        }

        try
        {
            new GameStartPatch().Enable();
            Log.LogInfo("[CAS] GameStart patch enabled");
        }
        catch (Exception ex)
        {
            Log.LogInfo($"[CAS] GameStart patch unavailable, poll fallback will attach: {ex.Message}");
        }

        try
        {
            new ShieldDamagePatch().Enable();
            new ShieldPassThroughPatch().Enable();
            new ShieldPassThroughStaticPatch().Enable();
            new ShieldCheckCollisionPatch().Enable();
            new ShieldBallisticIsPenetratedPatch().Enable();
            new ShieldBallisticDeflectsPatch().Enable();
            Log.LogInfo("[CAS] shield patches enabled");
        }
        catch (Exception ex)
        {
            Log.LogError($"[CAS] Failed to enable shield patches: {ex}");
        }

        try
        {
            new ShieldGrenadePatch().Enable();
        }
        catch (Exception ex)
        {
            Log.LogWarning($"[CAS] Grenade shield hook unavailable: {ex.Message}");
        }

        try
        {
            new SequenceSubtitlePatch().Enable();
        }
        catch (Exception ex)
        {
            Log.LogWarning($"[CAS] Sequence subtitle hook unavailable: {ex.Message}");
        }

        AddComponent<PluginHost>();
    }

    private static void RegisterIl2CppType<T>() where T : Il2CppObjectBase
    {
        if (!ClassInjector.IsTypeRegisteredInIl2Cpp<T>())
            ClassInjector.RegisterTypeInIl2Cpp<T>();
    }

    /// <summary>Debug-gated logging (F12 → 1. General).</summary>
    internal static void Dbg(string message)
    {
        if (RzConfig.DebugLog.Value)
            Log.LogInfo("[CAS][dbg] " + message);
    }
}

/// <summary>常驻轮询宿主：OnGameStarted 补丁漏触发时兜底把 RaidManager 挂进战局。</summary>
public sealed class PluginHost : MonoBehaviour
{
    public PluginHost(IntPtr ptr) : base(ptr) { }

    private void Update()
    {
        try
        {
            RaidManager.SyncWorld(Singleton<GameWorld>.Instantiated ? Singleton<GameWorld>.Instance : null);
        }
        catch
        {
            // never throw from the polling fallback
        }
    }
}
