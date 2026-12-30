using System;
using System.Collections.Generic;
using EFT;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using CombatAugmentationSystem.Client.Core;
using CombatAugmentationSystem.Client.Visuals;
using UnityEngine;

namespace CombatAugmentationSystem.Client.Skills;

/// <summary>
/// 「扫描仪」（分类描边 + 遮挡区域灰白斜线）：
///  · 轻点 V 开关；生效期每秒消耗能量，能量见底自动关闭；关闭后冷却。
///  · 屏幕中央角度域扫描框（开镜/收镜不打断扫描）；视线通畅 ≤600m、被遮挡 ≤50m（耗时 +25%）。
///  · 已标记目标：由 ScanOutlineService 通过 CommandBuffer 渲染轮廓描边，
///    可见部位保留完整原始细节，被掩体遮挡部位逐像素绘制 45° 灰白斜线。
/// </summary>
public sealed class ScanSkill : SkillBase
{
    private const float RefreshInterval = 0.12f;
    private const float SwitchCooldown = 1f;

    // 必须使用原生 Il2CppStructArray：传入 C# RaycastHit[] 会发生隐式临时拷贝，导致命中结果无法写回！
    private static Il2CppStructArray<RaycastHit>? _occlusionBuffer;
    private static int _occlusionMask = -1;

    private readonly ScanOutlineService _outline;
    private readonly LootScanner _loot;
    private readonly List<ScannedTarget> _targets = new();
    private readonly List<ScannedTarget> _fresh = new();
    private readonly List<ScannedTarget> _candidates = new();
    private readonly List<ScannedTarget> _marked = new();
    private readonly HashSet<IntPtr> _seenPtrs = new();

    private float _tanHalfX = 0.35f;
    private float _tanHalfY = 0.20f;
    private float _nextRefresh;
    private float _nextSwitchTime;

    public ScanSkill(RaidManager raid, ScanOutlineService outline)
        : base(
            raid,
            "scan",
            "SCN",
            "战术扫描",
            "SCANNER",
            "同步扫描人形与物品，优先识别高价值物品",
            "Scan hostiles and loot in parallel, valuables first")
    {
        _outline = outline;
        _loot = new LootScanner((cam, point) => IsOccluded(raid.MainPlayer, null, cam, point));
    }

    protected override float EnergyCostValue => 0f;

    public override float CooldownTotal => RzConfig.ScanOffCooldown.Value;

    protected override float ActiveDuration => 99999f;

    public override string StatusText =>
        IsActive ? Loc.T("扫描中", "ACTIVE")
        : CooldownRemaining > 0f ? $"{Loc.T("冷却", "CD")} {CooldownRemaining:0}s"
        : Loc.T("就绪", "READY");

    public IReadOnlyList<ScannedTarget> Targets => _targets;
    internal IReadOnlyList<LootMark> LootMarks => _loot.Marks;
    internal LootProgress? LootProgress => _loot.Progress;

    internal int MarkedCount
    {
        get
        {
            int c = 0;
            for (int i = 0; i < _targets.Count; i++)
                if (_targets[i].Marked && _targets[i].IsAlive)
                    c++;
            return c;
        }
    }

    internal int ScanningCount
    {
        get
        {
            int c = 0;
            for (int i = 0; i < _targets.Count; i++)
                if (!_targets[i].Marked && _targets[i].Progress > 0.001f && _targets[i].IsAlive)
                    c++;
            return c;
        }
    }

    /// <summary>激活时锁定的扫描框（角度域，正切值）——供 HUD 按当前 FOV 还原屏幕尺寸。</summary>
    internal float BoxTanHalfX => _tanHalfX;

    internal float BoxTanHalfY => _tanHalfY;

    public override bool TryActivate()
    {
        if (IsActive)
        {
            Plugin.Log.LogInfo("[CAS] scanner off (manual)");
            EndNow();
            return true;
        }

        return base.TryActivate();
    }

    protected override bool OnActivate()
    {
        var player = Raid.MainPlayer;
        if (player == null)
            return false;

        var hc = player.ActiveHealthController;
        if (hc == null)
            return false;

        if (RzConfig.EnergyCostEnabled.Value)
        {
            float min = RzConfig.ScanMinEnergy.Value;
            try
            {
                if (hc.Energy.Current < min)
                {
                    Plugin.Log.LogInfo($"[CAS] scanner refused: energy {hc.Energy.Current:0.#} < {min:0.#}");
                    return false;
                }
            }
            catch
            {
            }
        }

        var cam = CameraResolver.Resolve();
        if (cam == null)
            return false;

        float frac = Mathf.Clamp(RzConfig.ScanBoxSize.Value, 5f, 95f) / 100f;
        float aspect = Mathf.Clamp(RzConfig.ScanBoxAspect.Value, 0.5f, 2.5f);
        float fov = Mathf.Clamp(cam.fieldOfView, 5f, 140f);
        float fovTan = Mathf.Tan(fov * 0.5f * Mathf.Deg2Rad);
        _tanHalfY = frac * fovTan;
        _tanHalfX = frac * aspect * fovTan;

        _outline.EnsureInitialized();
        _targets.Clear();
        _nextRefresh = 0f;
        _nextSwitchTime = 0f;

        Plugin.Log.LogInfo(
            $"[CAS] scanner on: box={RzConfig.ScanBoxSize.Value:0}% x{RzConfig.ScanBoxAspect.Value:0.00}, " +
            $"fov={fov:0}, processes={RzConfig.ScanProcesses.Value}, drain={RzConfig.ScanEnergyDrain.Value:0.#}/s");
        return true;
    }

    protected override void OnActiveTick(float now, float deltaTime)
    {
        var player = Raid.MainPlayer;
        if (player == null)
            return;

        var hc = player.ActiveHealthController;
        if (hc == null)
            return;

        if (RzConfig.EnergyCostEnabled.Value)
        {
            try
            {
                hc.ChangeEnergy(-RzConfig.ScanEnergyDrain.Value * deltaTime, null!);
                if (hc.Energy.Current <= 0f)
                {
                    Plugin.Log.LogInfo("[CAS] scanner off: energy depleted");
                    EndNow();
                    return;
                }
            }
            catch
            {
            }
        }

        if (now >= _nextRefresh)
        {
            _nextRefresh = now + RefreshInterval;
            RefreshWorld(player);
        }

        UpdateScanning(now, deltaTime);
        UpdateMarks(deltaTime);
        SyncOutlineTargets();
        // Never gate the secondary lane on player counts, or let it consume a human slot.
        _loot.Tick(Raid.World, now, deltaTime, _tanHalfX, _tanHalfY);
    }

    protected override void OnEndActive()
    {
        ClearAll();
        Plugin.Log.LogInfo("[CAS] scanner off — cooldown started");
    }

    public override void Dispose()
    {
        base.Dispose();
        ClearAll();
    }

    // ── 世界刷新：合并存活敌人 + 角度域框内判定 ─────────────

    private void RefreshWorld(Player player)
    {
        var cam = CameraResolver.Resolve();
        if (cam == null)
            return;

        TargetService.CollectEnemies(Raid.World, player, _fresh);

        _seenPtrs.Clear();
        for (int i = 0; i < _fresh.Count; i++)
        {
            var fresh = _fresh[i];
            if (Il2CppCompat.IsNull(fresh.Player))
                continue;

            _seenPtrs.Add(fresh.Player.Pointer);
            var entry = Find(fresh.Player);
            if (entry == null)
            {
                _targets.Add(fresh);
            }
            else
            {
                entry.Player = fresh.Player;
                entry.Kind = fresh.Kind;
                entry.IsAlive = true;
                entry.HealthRatio = fresh.HealthRatio;
            }
        }

        for (int i = _targets.Count - 1; i >= 0; i--)
        {
            var t = _targets[i];
            if (Il2CppCompat.IsNull(t.Player) || !_seenPtrs.Contains(t.Player.Pointer))
            {
                t.IsAlive = false;
                _targets.RemoveAt(i);
            }
        }

        for (int i = 0; i < _targets.Count; i++)
        {
            var t = _targets[i];
            try
            {
                var head = GetHeadPosition(t.Player);
                t.Position = t.Player.Transform.position;
                t.Distance = Vector3.Distance(cam.transform.position, head);

                var local = cam.transform.InverseTransformPoint(head);
                bool inFront = local.z > 0.1f;
                t.InBox = inFront &&
                          Mathf.Abs(local.x) <= _tanHalfX * local.z &&
                          Mathf.Abs(local.y) <= _tanHalfY * local.z;

                t.AimOffsetDeg = Vector3.Angle(cam.transform.forward, head - cam.transform.position);

                var sp = cam.WorldToScreenPoint(head);
                t.ScreenPoint = new Vector2(sp.x, sp.y);

                // 框内未标记目标 + 已标记目标均检测头部视线遮挡（用于距离门限 & HUD 标牌提示）
                t.Occluded = (t.InBox || t.Marked) && IsOccluded(player, t.Player, cam, head);
            }
            catch
            {
            }

            float maxDistance = t.Occluded
                ? Mathf.Max(1f, RzConfig.ScanMaxOccludedDistance.Value)
                : Mathf.Max(1f, RzConfig.ScanMaxVisibleDistance.Value);
            t.Eligible = t.InBox && t.Distance <= maxDistance;

            ComputeRequired(t);

            if (!t.Eligible && !t.Marked)
            {
                t.Progress = 0f;
                t.InSlot = false;
            }
        }
    }

    private void SyncOutlineTargets()
    {
        _marked.Clear();
        for (int i = 0; i < _targets.Count; i++)
        {
            var t = _targets[i];
            if (t.Marked && t.IsAlive && !Il2CppCompat.IsNull(t.Player))
                _marked.Add(t);
        }

        _outline.SyncMarkedTargets(_marked);
    }

    private static void ComputeRequired(ScannedTarget target)
    {
        float baseTime = Mathf.Clamp(RzConfig.ScanBaseTime.Value, 0.5f, 30f);
        float maxTime = Mathf.Max(baseTime, RzConfig.ScanMaxTime.Value);
        float far = Mathf.Max(1f, RzConfig.ScanFarDistance.Value);
        float time = baseTime + (maxTime - baseTime) * Mathf.Clamp01(target.Distance / far);

        if (target.Occluded)
            time *= 1f + Mathf.Clamp(RzConfig.ScanOccludedTimePenalty.Value, 0f, 100f) / 100f;

        target.Required = time;
    }

    /// <summary>主线程共用的遮挡检测：人形测头部，物品测其世界坐标。</summary>
    private static bool IsOccluded(Player self, Player? target, Camera cam, Vector3 point)
    {
        var origin = cam.transform.position;
        var delta = point - origin;
        float length = delta.magnitude;
        bool isLoot = target == null;
        if (length < (isLoot ? 0.1f : 1.5f))
            return false;

        if (_occlusionMask == -1)
        {
            int mask = LayerMask.GetMask("Terrain", "HighPolyCollider", "LowPolyCollider");
            _occlusionMask = mask != 0 ? mask : Physics.DefaultRaycastLayers;
        }

        _occlusionBuffer ??= new Il2CppStructArray<RaycastHit>(16);

        float castLength = length - (isLoot ? 0.05f : 0.4f);
        int count = Physics.RaycastNonAlloc(
            origin, delta / length, _occlusionBuffer, castLength, _occlusionMask, QueryTriggerInteraction.Ignore);

        for (int i = 0; i < count; i++)
        {
            var collider = _occlusionBuffer[i].collider;
            if (collider == null)
                continue;

            if (IsOwn(self, collider) || (target != null && IsOwn(target, collider)))
                continue;

            return true;
        }

        return false;
    }

    private static bool IsOwn(Player player, Collider collider)
    {
        try
        {
            if (player.HasBodyPartCollider(collider))
                return true;
        }
        catch
        {
        }

        try
        {
            var root = player.gameObject;
            var transform = collider.transform;
            while (transform != null)
            {
                if (Il2CppCompat.Same(transform.gameObject, root))
                    return true;
                transform = transform.parent;
            }
        }
        catch
        {
        }

        return false;
    }

    // ── 扫描进程：评分制 + 滞回抢占的目标切换策略 ───────────

    private static float ScoreOf(ScannedTarget target)
    {
        float weight = Mathf.Clamp(RzConfig.ScanDistanceWeight.Value, 0f, 10f);
        return target.AimOffsetDeg + target.Distance * 0.01f * weight;
    }

    private void UpdateScanning(float now, float deltaTime)
    {
        int slots = Mathf.Clamp(RzConfig.ScanProcesses.Value, 1, 6);

        _candidates.Clear();
        int occupied = 0;
        for (int i = 0; i < _targets.Count; i++)
        {
            var t = _targets[i];
            if (!t.IsAlive || t.Marked || !t.Eligible)
                continue;

            _candidates.Add(t);
            if (t.InSlot)
                occupied++;
        }

        if (_candidates.Count == 0)
            return;

        _candidates.Sort((a, b) => ScoreOf(a).CompareTo(ScoreOf(b)));

        if (occupied >= slots && _candidates.Count > occupied && now >= _nextSwitchTime)
        {
            ScannedTarget? worstHolder = null;
            ScannedTarget? bestChallenger = null;

            for (int i = 0; i < _candidates.Count; i++)
            {
                var t = _candidates[i];
                if (t.InSlot)
                {
                    if (worstHolder == null || ScoreOf(t) > ScoreOf(worstHolder))
                        worstHolder = t;
                }
                else if (bestChallenger == null)
                {
                    bestChallenger = t;
                }
            }

            float margin = Mathf.Clamp(RzConfig.ScanSwitchMargin.Value, 0.3f, 1f);
            if (worstHolder != null && bestChallenger != null &&
                ScoreOf(bestChallenger) < ScoreOf(worstHolder) * margin)
            {
                float oldScore = ScoreOf(worstHolder);
                float newScore = ScoreOf(bestChallenger);

                worstHolder.InSlot = false;
                bestChallenger.InSlot = true;
                _nextSwitchTime = now + SwitchCooldown;

                Plugin.Dbg(
                    $"scan slot switch: '{NameOf(worstHolder)}' ({oldScore:0.0}) -> " +
                    $"'{NameOf(bestChallenger)}' ({newScore:0.0})  [d={bestChallenger.Distance:0}m]");
            }
        }

        if (occupied < slots)
        {
            for (int i = 0; i < _candidates.Count && occupied < slots; i++)
            {
                var t = _candidates[i];
                if (t.InSlot)
                    continue;

                t.InSlot = true;
                occupied++;
            }
        }

        for (int i = 0; i < _targets.Count; i++)
        {
            var t = _targets[i];
            if (!t.InSlot || !t.Eligible || t.Marked || !t.IsAlive)
                continue;

            t.Progress += deltaTime;
            if (t.Progress < t.Required)
                continue;

            t.Marked = true;
            t.MarkRemaining = Mathf.Max(1f, RzConfig.ScanMarkDuration.Value);
            t.Progress = 0f;
            t.InSlot = false;

            Plugin.Log.LogInfo(
                $"[CAS] marked '{NameOf(t)}' ({t.Kind}) d={t.Distance:0}m in {t.Required:0.0}s" +
                $"{(t.Occluded ? " [occluded]" : string.Empty)}");
        }
    }

    // ── 标记生命周期：在框内冻结，离开框才倒计时 ────────────

    private void UpdateMarks(float deltaTime)
    {
        float duration = Mathf.Max(1f, RzConfig.ScanMarkDuration.Value);

        for (int i = 0; i < _targets.Count; i++)
        {
            var t = _targets[i];
            if (!t.Marked)
                continue;

            if (t.InBox)
            {
                if (t.MarkRemaining > duration)
                    t.MarkRemaining = duration;
                continue;
            }

            t.MarkRemaining -= deltaTime;
            if (t.MarkRemaining <= 0f)
            {
                t.Marked = false;
                t.MarkRemaining = 0f;
                t.InSlot = false;
                Plugin.Dbg("mark expired (out of box)");
            }
        }
    }

    private static string NameOf(ScannedTarget target)
    {
        try
        {
            return target.Player?.Profile?.Nickname ?? "?";
        }
        catch
        {
            return "?";
        }
    }

    private ScannedTarget? Find(Player player)
    {
        for (int i = 0; i < _targets.Count; i++)
        {
            if (Il2CppCompat.Same(_targets[i].Player, player))
                return _targets[i];
        }

        return null;
    }

    private static Vector3 GetHeadPosition(Player player)
    {
        var bones = player.PlayerBones;
        return bones != null
            ? bones.Head.position
            : player.Transform.position + Vector3.up * 1.6f;
    }

    private void ClearAll()
    {
        _loot.Clear();
        _outline.Clear();
        _targets.Clear();
    }
}
