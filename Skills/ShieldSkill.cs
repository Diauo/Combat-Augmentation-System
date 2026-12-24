using EFT;
using EFT.Ballistics;
using CombatAugmentationSystem.Client.Core;
using CombatAugmentationSystem.Client.Visuals;
using UnityEngine;

namespace CombatAugmentationSystem.Client.Skills;

/// <summary>全局门面：伤害拦截 / 穿透豁免 / 弹道碰撞补丁通过它找到当前战局的护盾（无战局时为空）。</summary>
internal static class ShieldGate
{
    internal static ShieldSkill? Active;
}

/// <summary>
/// 「立场护盾」（v7：1.80m × 1.50m 楔形一体化护盾 + 航向角防御 + 渲染前零滞后实时跟随）：
///  · 严格按三视图（总宽 1.80m、高 1.50m、侧翼 47° 后掠、上下 28° 内收）构建 9 折面一体楔形立场盾；
///  · 在 FixedUpdate + LateUpdate + Camera.onPreCull 同步至真实相机视线位置与水平航向角，消除滞后；
///  · IL2CPP 补丁驱动单向穿透与弹道拦截（主人子弹穿行，敌方子弹被拦截并触发局部扩散光环）；
///  · 兜底判定层：ApplyDamageInfo 拦截对 9 折面（14 三角形）做精确线段求交。
/// </summary>
public sealed class ShieldSkill : SkillBase
{
    private readonly ShieldVisual _visual;

    private float _durabilityLeft;
    private float _durabilityMax = 1f;
    private float _activeScale = 1f;

    private IObserverToPlayerBridge? _mainBridge;
    private bool _bridgeResolved;
    private Vector3 _lastValidForward = Vector3.forward;

    public ShieldSkill(RaidManager raid)
        : base(
            raid,
            "shield",
            "SHD",
            "立场盾",
            "AEGIS SHIELD",
            "部署 1.8m×1.5m 楔形一体化立场盾，提供重型大包络航向角防御与单向射击",
            "Deploy 1.8m x 1.5m integrated wedge barrier with heavy frontal arc defense")
    {
        _visual = new ShieldVisual();
    }

    protected override float EnergyCostValue => RzConfig.ShieldEnergyCost.Value;

    public override float CooldownTotal => RzConfig.ShieldCooldown.Value;

    protected override float ActiveDuration => 99999f;

    internal float DurabilityLeft => _durabilityLeft;

    internal float DurabilityMax => _durabilityMax;

    internal float DurabilityRatio => _durabilityMax > 0f ? Mathf.Clamp01(_durabilityLeft / _durabilityMax) : 0f;

    public override string StatusText =>
        IsActive ? $"{Mathf.CeilToInt(DurabilityRatio * 100f)}%"
        : CooldownRemaining > 0f ? $"{Loc.T("冷却", "CD")} {CooldownRemaining:0}s"
        : Loc.T("就绪", "READY");

    public override bool TryActivate()
    {
        if (IsActive)
        {
            Plugin.Log.LogInfo("[CAS] shield off (manual)");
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

        var cam = CameraResolver.Resolve();
        if (cam == null)
            return false;

        _durabilityMax = Mathf.Max(1f, RzConfig.ShieldDurability.Value);
        _durabilityLeft = _durabilityMax;
        _activeScale = Mathf.Clamp(RzConfig.ShieldPanelSize.Value, 0.6f, 2.2f);

        _visual.Ensure();
        _visual.SetShieldScale(_activeScale);
        _visual.SetVisible(true);
        _visual.TriggerDeploy();
        _visual.SetDurabilityRatio(1f);
        SyncPoseImmediate(cam);
        _visual.Tick(0f);

        Plugin.Log.LogInfo(
            $"[CAS] Wedge shield activated: durability={_durabilityMax:0}, scale={_activeScale:0.00}, " +
            $"drain={RzConfig.ShieldEnergyDrain.Value:0.#}/s");
        return true;
    }

    protected override void OnActiveTick(float now, float deltaTime)
    {
        var player = Raid.MainPlayer;
        if (player == null)
            return;

        if (RzConfig.EnergyCostEnabled.Value)
        {
            try
            {
                var hc = player.ActiveHealthController;
                if (hc != null)
                {
                    hc.ChangeEnergy(-RzConfig.ShieldEnergyDrain.Value * deltaTime, null!);
                    if (hc.Energy.Current <= 0f)
                    {
                        Plugin.Log.LogInfo("[CAS] shield off: energy depleted");
                        EndNow();
                        return;
                    }
                }
            }
            catch
            {
            }
        }

        // 支持 F12 实时调节整体缩放
        float cfgScale = Mathf.Clamp(RzConfig.ShieldPanelSize.Value, 0.6f, 2.2f);
        if (Mathf.Abs(cfgScale - _activeScale) > 0.005f)
        {
            _activeScale = cfgScale;
            _visual.SetShieldScale(_activeScale);
        }

        _visual.SetDurabilityRatio(DurabilityRatio);
        _visual.Tick(deltaTime);
    }

    /// <summary>
    /// 零滞后位姿同步：由 FixedUpdate / LateUpdate / Camera.onPreCull 调用，
    /// 将楔形立场盾锚定于玩家视线位置（与设计图 Y_eye = 1.68m 精确对齐）并锁定水平航向角。
    /// </summary>
    internal void SyncPoseImmediate(Camera? overrideCam)
    {
        if (!IsActive)
            return;

        var cam = overrideCam != null ? overrideCam : CameraResolver.Resolve();
        if (cam == null)
            return;

        var camTf = cam.transform;
        var flat = camTf.forward;
        flat.y = 0f;

        if (flat.sqrMagnitude > 0.0004f)
        {
            flat.Normalize();
            _lastValidForward = flat;
        }
        else
        {
            try
            {
                var player = Raid.MainPlayer;
                if (player != null)
                {
                    float yaw = player.Rotation.x;
                    flat = Quaternion.Euler(0f, yaw, 0f) * Vector3.forward;
                    flat.y = 0f;
                    if (flat.sqrMagnitude > 0.0004f)
                    {
                        flat.Normalize();
                        _lastValidForward = flat;
                    }
                }
            }
            catch
            {
            }

            flat = _lastValidForward;
        }

        float forwardOffset = Mathf.Clamp(RzConfig.ShieldDistanceOffset.Value, 0f, 1.2f);
        var anchorPos = camTf.position + flat * forwardOffset;
        _visual.SnapTo(anchorPos, Quaternion.LookRotation(flat, Vector3.up));
    }

    protected override void OnEndActive()
    {
        _visual.SetVisible(false);
        Plugin.Log.LogInfo("[CAS] shield ended — cooldown started");
    }

    internal bool PassThroughArmed => IsActive && _durabilityLeft > 0f;

    public override void Dispose()
    {
        base.Dispose();
        _visual.Dispose();
    }

    // ── 物理拦截（IL2CPP BallisticCollider.IsPenetrated 补丁入口） ──

    internal bool IsShieldBallistic(BallisticCollider? ballistic)
    {
        if (ballistic == null || !IsActive)
            return false;
        return _visual.MatchesBallistic(ballistic);
    }

    internal bool HandleBallisticPenetrationCheck(Shot shot, Vector3 hitPoint)
    {
        try
        {
            if (IsOwnerShot(shot))
            {
                Plugin.Dbg($"shield owner-pass: raidId={shot?.PlayerRaidId}");
                return true;
            }

            OnShieldBulletImpact(shot, hitPoint);
        }
        catch
        {
        }

        return false;
    }

    private void OnShieldBulletImpact(Shot shot, Vector3 point)
    {
        if (!IsActive || _durabilityLeft <= 0f)
            return;

        float damage;
        float penetration;
        try
        {
            damage = Mathf.Max(0.5f, shot.Damage);
            penetration = shot.PenetrationPower;
        }
        catch
        {
            damage = 10f;
            penetration = 20f;
        }

        float loss = ComputeDurabilityLoss(damage, penetration);
        _durabilityLeft -= loss;
        _visual.FlashAt(point);

        if (_durabilityLeft <= 0f)
        {
            _durabilityLeft = 0f;
            Plugin.Log.LogInfo($"[CAS] Shield broken (last hit dmg={damage:0.#} pen={penetration:0})");
            EndNow();
        }
        else
        {
            Plugin.Dbg($"shield blocked bullet dmg={damage:0.#} pen={penetration:0} drain={loss:0.#} left={_durabilityLeft:0.#}");
        }
    }

    // ── 兜底拦截（ApplyDamageInfo 补丁入口） ────────────────

    internal bool TryAbsorb(Player victim, ref DamageInfo damage)
    {
        if (!IsActive || !Il2CppCompat.Same(victim, Raid.MainPlayer))
            return false;

        if (_durabilityLeft <= 0f || damage.Damage <= 0f)
            return false;

        if (!IsBlockable(damage.DamageType))
            return false;

        if (!SegmentHitsShield(damage, out var impactWorld))
            return false;

        float absorbed = damage.Damage;
        float loss = ComputeDurabilityLoss(absorbed, damage.PenetrationPower);
        _durabilityLeft -= loss;

        damage.Damage = 0f;
        damage.ArmorDamage = 0f;
        damage.PenetrationPower = 0f;
        damage.HeavyBleedingDelta = 0f;
        damage.LightBleedingDelta = 0f;
        damage.StaminaBurnRate = 0f;
        damage.DidBodyDamage = 0f;
        damage.DidArmorDamage = 0f;
        damage.BleedBlock = true;

        _visual.FlashAt(impactWorld);

        if (_durabilityLeft <= 0f)
        {
            _durabilityLeft = 0f;
            Plugin.Log.LogInfo($"[CAS] Shield broken (absorbed {absorbed:0.#})");
            EndNow();
        }
        else
        {
            Plugin.Dbg($"shield absorb {absorbed:0.#} dmg, drain {loss:0.#}, left {_durabilityLeft:0.#}");
        }

        return true;
    }

    private static float ComputeDurabilityLoss(float damage, float penetrationPower)
    {
        int armorClass = Mathf.Clamp(RzConfig.ShieldArmorClass.Value, 1, 6);
        float divisor = 12f + 5f * armorClass;
        float penFactor = Mathf.Clamp(penetrationPower / divisor, 0f, 1.15f);
        return damage * 0.12f + damage * 0.85f * penFactor;
    }

    private static bool IsBlockable(EDamageType type)
    {
        const EDamageType core = EDamageType.Bullet | EDamageType.Sniper | EDamageType.GrenadeFragment;
        if ((type & core) != 0)
            return true;

        if (RzConfig.ShieldBlockExplosions.Value)
        {
            const EDamageType boom = EDamageType.Explosion | EDamageType.ThermobaricExplosion
                | EDamageType.Landmine | EDamageType.Artillery | EDamageType.Btr;
            if ((type & boom) != 0)
                return true;
        }

        return false;
    }

    private bool SegmentHitsShield(DamageInfo damage, out Vector3 impactWorld)
    {
        impactWorld = damage.HitPoint;

        var origin = damage.MasterOrigin;
        var point = damage.HitPoint;

        if (origin.sqrMagnitude < 0.01f)
        {
            var dir = damage.Direction;
            if (dir.sqrMagnitude < 0.01f)
                return true;
            origin = point - dir * 50f;
        }

        return _visual.SegmentIntersectsWedge(origin, point, out impactWorld);
    }

    // ── 单向穿透判定（Shot.IsHitIgnored 补丁入口） ──────────

    internal bool IsShieldCollider(Collider? collider)
    {
        if (collider == null || !IsActive)
            return false;

        try
        {
            return _visual.MatchesCollider(collider);
        }
        catch
        {
            return false;
        }
    }

    internal bool IsOwnerShot(Shot? shot)
    {
        var main = Raid.MainPlayer;
        if (main == null || shot == null)
            return false;

        try
        {
            if (shot.PlayerRaidId != 0 && shot.PlayerRaidId == main.RaidId)
                return true;

            var mainBridge = ResolveMainBridge(main);
            if (mainBridge != null && shot.Player != null && Il2CppCompat.Same(shot.Player, mainBridge))
                return true;

            var history = shot.PositionHistory;
            if (history != null && history.Count > 0)
            {
                var head = GetHeadPosition(main);
                if ((history[0] - head).sqrMagnitude <= 2.25f)
                {
                    var direction = shot.Direction;
                    var forward = main.Transform.forward;
                    if (direction.sqrMagnitude > 0.01f &&
                        Vector3.Dot(direction.normalized, forward) > 0.6f)
                        return true;
                }
            }
        }
        catch
        {
        }

        return false;
    }

    private static Vector3 GetHeadPosition(Player player)
    {
        var bones = player.PlayerBones;
        return bones != null
            ? bones.Head.position
            : player.Transform.position + Vector3.up * 1.6f;
    }

    private IObserverToPlayerBridge? ResolveMainBridge(Player main)
    {
        if (!_bridgeResolved)
        {
            var world = Raid.World;
            if (world != null)
            {
                try
                {
                    _mainBridge = world.GetEverExistedBridgeByRaidID(main.RaidId);
                }
                catch
                {
                }

                _bridgeResolved = true;
            }
        }

        return _mainBridge;
    }

    internal bool IsOwnerShooter(IObserverToPlayerBridge? shooter)
    {
        var main = Raid.MainPlayer;
        if (main == null || shooter == null)
            return false;

        try
        {
            var mainBridge = ResolveMainBridge(main);
            return mainBridge != null && Il2CppCompat.Same(shooter, mainBridge);
        }
        catch
        {
            return false;
        }
    }
}
