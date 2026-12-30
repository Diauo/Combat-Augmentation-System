using System;
using EFT;
using Il2CppInterop.Runtime.Attributes;
using CombatAugmentationSystem.Client.Inputs;
using CombatAugmentationSystem.Client.Skills;
using CombatAugmentationSystem.Client.Visuals;
using UnityEngine;

namespace CombatAugmentationSystem.Client.Core;

/// <summary>战局内运行时宿主（IL2CPP）：持有 GameWorld / 玩家引用与全部技能服务。</summary>
public sealed class RaidManager : MonoBehaviour
{
    internal static RaidManager? Instance;

    internal GameWorld World = null!;
    internal Player MainPlayer = null!;

    private ScanOutlineService _outline = null!;
    private ScanSkill _scan = null!;
    private ShieldSkill _shield = null!;
    private BoostSkill _boost = null!;
    private WheelInputController _wheel = null!;
    private OverlayService _overlay = null!;
    private float _nextRefCheck;
    private bool _cleaned;
    private Action? _onWorldDispose;
    private Camera.CameraCallback? _onPreCull;

    public RaidManager(IntPtr ptr) : base(ptr) { }

    internal ScanOutlineService Outline
    {
        [HideFromIl2Cpp] get => _outline;
    }

    internal ScanSkill Scan
    {
        [HideFromIl2Cpp] get => _scan;
    }

    internal ShieldSkill Shield
    {
        [HideFromIl2Cpp] get => _shield;
    }

    internal BoostSkill Boost
    {
        [HideFromIl2Cpp] get => _boost;
    }

    internal WheelInputController Wheel
    {
        [HideFromIl2Cpp] get => _wheel;
    }

    // Both entry points run on the Unity thread. A hideout object can outlive its world.
    [HideFromIl2Cpp]
    internal static void SyncWorld(GameWorld? world)
    {
        if (Instance != null)
        {
            if (world != null && Il2CppCompat.Same(Instance.World, world))
                return;

            Instance.Retire();
        }

        if (world == null || world.MainPlayer == null)
            return;

        var owner = world.gameObject;
        if (owner != null && owner.GetComponent<RaidManager>() == null)
            owner.AddComponent<RaidManager>();
    }

    private void Awake()
    {
        var world = GetComponent<GameWorld>();
        if (world == null || (Instance != null && !Il2CppCompat.Same(Instance, this)))
        {
            // A rejected component never owned the cursor, camera cache or keyboard hook.
            _cleaned = true;
            Destroy(this);
            return;
        }

        World = world;
        Instance = this;
        CameraResolver.Reset();
        MainPlayer = World.MainPlayer;

        _outline = new ScanOutlineService();
        _scan = new ScanSkill(this, _outline);
        _shield = new ShieldSkill(this);
        _boost = new BoostSkill(this);
        ShieldGate.Active = _shield;
        _wheel = new WheelInputController(this);
        _overlay = new OverlayService(this);

        _onWorldDispose = Retire;
        GameWorld.OnDispose += _onWorldDispose;

        _onPreCull = (Camera.CameraCallback)(Action<Camera>)HandleCameraPreCull;
        Camera.onPreCull += _onPreCull;

        Plugin.Log.LogInfo($"[CAS] RaidManager attached ({World.LocationId}), camera hook registered");
    }

    private void Update()
    {
        if (_cleaned || World == null)
            return;

        if (MainPlayer == null)
        {
            if (Time.unscaledTime >= _nextRefCheck)
            {
                _nextRefCheck = Time.unscaledTime + 1f;
                MainPlayer = World.MainPlayer;
            }

            return;
        }

        MaintainHook();
        MaintainCursor();

        float now = Time.unscaledTime;
        _wheel.Tick(now);
        MaintainCooldownBoostState();
        _scan.Tick(now, Time.deltaTime);
        _shield.Tick(now, Time.deltaTime);
        _boost.Tick(now, Time.deltaTime);
        EnforceLowEnergy();
    }

    private void FixedUpdate()
    {
        if (_cleaned || World == null || MainPlayer == null)
            return;

        // 物理步同步护盾位姿，保证弹道射线检测精准
        _shield?.SyncPoseImmediate(null);
    }

    private void LateUpdate()
    {
        if (_cleaned || World == null || MainPlayer == null)
            return;

        MaintainCursor();
        _shield?.SyncPoseImmediate(null);
        _overlay?.Update();
    }

    [HideFromIl2Cpp]
    private void HandleCameraPreCull(Camera cam)
    {
        if (_cleaned || cam == null || World == null || MainPlayer == null)
            return;

        try
        {
            var fpsCam = CameraResolver.Resolve();
            var opticCam = CameraResolver.ResolveOptic();
            bool isFps = fpsCam != null && Il2CppCompat.Same(cam, fpsCam);
            bool isOptic = opticCam != null && Il2CppCompat.Same(cam, opticCam);

            if (!isFps && !isOptic)
                return;

            // 渲染前最后时刻锁死护盾到当前帧真实相机姿态 → 零滞后实时跟随玩家正面
            if (isFps)
                _shield?.SyncPoseImmediate(cam);

            // 重建扫描描边与遮挡斜线 CommandBuffer
            _outline?.OnCameraPreCull(cam);
        }
        catch
        {
            // never disrupt Unity camera culling
        }
    }

    /// <summary>低能量封锁：能量 ≤ 阈值时，结束所有技能（且 SkillBase 会拒绝新的激活）。</summary>
    [HideFromIl2Cpp]
    private void EnforceLowEnergy()
    {
        if (!RzConfig.EnergyCostEnabled.Value)
            return;

        float threshold = RzConfig.EnergyLockout.Value;
        if (threshold <= 0f)
            return;

        bool low;
        try
        {
            var hc = MainPlayer.ActiveHealthController;
            low = hc != null && hc.Energy.Current <= threshold;
        }
        catch
        {
            return;
        }

        if (!low)
            return;

        _scan.ForceEnd();
        _shield.ForceEnd();
        _boost.ForceEnd();
    }

    /// <summary>
    /// 冷却加速开关的自动解除：无技能冷却 / 水分 ≤ 阈值时关闭。
    /// </summary>
    [HideFromIl2Cpp]
    private void MaintainCooldownBoostState()
    {
        if (!SkillBase.CooldownBoostActive)
            return;

        bool anyCooling = _scan.CooldownRemaining > 0f || _shield.CooldownRemaining > 0f || _boost.CooldownRemaining > 0f;
        if (!anyCooling)
        {
            SkillBase.CooldownBoostActive = false;
            return;
        }

        float threshold = Mathf.Max(0f, RzConfig.WaterThreshold.Value);
        try
        {
            var hc = MainPlayer?.ActiveHealthController;
            if (hc != null && hc.Hydration.Current <= threshold)
                SkillBase.CooldownBoostActive = false;
        }
        catch
        {
        }
    }

    /// <summary>键盘钩子维护：仅当技能键 = CapsLock 时安装（吞掉大写切换）；其他键不需要钩子。</summary>
    [HideFromIl2Cpp]
    private void MaintainHook()
    {
        bool wantHook = RzConfig.SkillKey.Value == KeyCode.CapsLock;
        if (wantHook)
        {
            CapsLockHook.SwallowToggle = RzConfig.SwallowCapsToggle.Value;
            if (!CapsLockHook.Installed)
                CapsLockHook.Install();
        }
        else if (CapsLockHook.Installed)
        {
            CapsLockHook.Uninstall();
        }
    }

    /// <summary>轮盘打开期间每帧把被游戏锁回去的光标压回自由态。</summary>
    [HideFromIl2Cpp]
    private void MaintainCursor()
    {
        if (_wheel != null && _wheel.IsOpen)
            CursorGate.Maintain();
    }

    [HideFromIl2Cpp]
    private void Retire()
    {
        if (_cleaned)
            return;

        // Destroy is deferred. Release ownership and callbacks before another world starts.
        Cleanup();
        Destroy(this);
    }

    [HideFromIl2Cpp]
    private void Cleanup()
    {
        if (_cleaned)
            return;
        _cleaned = true;

        if (Il2CppCompat.Same(Instance, this))
            Instance = null;

        if (_onWorldDispose != null)
        {
            try
            {
                GameWorld.OnDispose -= _onWorldDispose;
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning($"[CAS] world hook removal failed: {ex.Message}");
            }

            _onWorldDispose = null;
        }

        if (_onPreCull != null)
        {
            try
            {
                Camera.onPreCull -= _onPreCull;
            }
            catch
            {
            }

            _onPreCull = null;
        }

        try
        {
            _wheel?.ForceClose();
        }
        catch (Exception ex)
        {
            Plugin.Log.LogError($"[CAS] wheel close failed: {ex}");
        }

        try
        {
            CursorGate.Exit();
        }
        catch (Exception ex)
        {
            Plugin.Log.LogError($"[CAS] cursor release failed: {ex}");
        }

        try
        {
            _scan?.Dispose();
        }
        catch (Exception ex)
        {
            Plugin.Log.LogError($"[CAS] scan dispose failed: {ex}");
        }

        try
        {
            _shield?.Dispose();
        }
        catch (Exception ex)
        {
            Plugin.Log.LogError($"[CAS] shield dispose failed: {ex}");
        }

        try
        {
            _boost?.Dispose();
        }
        catch (Exception ex)
        {
            Plugin.Log.LogError($"[CAS] boost dispose failed: {ex}");
        }

        if (ShieldGate.Active == _shield)
            ShieldGate.Active = null;

        try
        {
            _outline?.Dispose();
        }
        catch (Exception ex)
        {
            Plugin.Log.LogError($"[CAS] outline dispose failed: {ex}");
        }

        try
        {
            _overlay?.Dispose();
        }
        catch (Exception ex)
        {
            Plugin.Log.LogError($"[CAS] overlay dispose failed: {ex}");
        }

        CapsLockHook.Uninstall();
        CameraResolver.Reset();
        Plugin.Log.LogInfo("[CAS] RaidManager released");
    }

    private void OnDestroy() => Cleanup();
}
