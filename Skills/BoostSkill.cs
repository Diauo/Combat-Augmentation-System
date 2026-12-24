using System;
using System.Collections.Generic;
using EFT;
using EFT.HealthSystem;
using CombatAugmentationSystem.Client.Core;
using UnityEngine;

namespace CombatAugmentationSystem.Client.Skills;

/// <summary>
/// 「超频 | COMBAT OVERDRIVE」绝境最后一搏（能量驱动的战斗针剂，SPT 5.0 IL2CPP 版）：
///  · 激活不耗能量；生效期每秒消耗能量（默认 1/s），能量见底自动关闭；再按技能键手动关闭；触发冷却。
///  · 增益包：生命回复、独立止痛、耐力恢复+上限加成、减伤、负重上限加成、防眩晕、技能临时强化。
///  · 所有副作用在手动关闭 / 断能 / 战局结束时精确还原。
/// </summary>
public sealed class BoostSkill : SkillBase
{
    private static readonly EBodyPart[] HealParts =
    {
        EBodyPart.Head, EBodyPart.Chest, EBodyPart.Stomach,
        EBodyPart.LeftArm, EBodyPart.RightArm, EBodyPart.LeftLeg, EBodyPart.RightLeg,
    };

    private static readonly float[] MissingBuffer = new float[HealParts.Length];

    private const float PainkillerRefresh = 40f;
    private const float PurgeInterval = 0.25f;

    private readonly List<(Skill Skill, int Amount)> _buffedSkills = new();

    private float _nextPainkiller;
    private float _nextPurge;

    private bool _staminaApplied;
    private float _origRestoreRateBuff;
    private float _origCapacityBuff;
    private bool _damageApplied;
    private float _damageFactor = 1f;
    private bool _weightApplied;
    private float _origWeightRelative;

    private ActiveHealthController.PainKiller? _ourPainkiller;

    public BoostSkill(RaidManager raid)
        : base(
            raid,
            "boost",
            "OVR",
            "战斗超频",
            "OVERDRIVE",
            "强化生命回复、止痛、防震荡、减伤、耐力与全战斗技能",
            "Boost HP regen, analgesia, damage reduction, stamina & combat skills")
    {
    }

    protected override float EnergyCostValue => 0f;

    public override float CooldownTotal => RzConfig.BoostCooldown.Value;

    protected override float ActiveDuration => 99999f;

    public override string StatusText =>
        IsActive ? Loc.T("超频中", "ACTIVE")
        : CooldownRemaining > 0f ? $"{Loc.T("冷却", "CD")} {CooldownRemaining:0}s"
        : Loc.T("就绪", "READY");

    public override bool TryActivate()
    {
        if (IsActive)
        {
            Plugin.Log.LogInfo("[CAS] Boost deactivated (manual)");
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
            float min = RzConfig.BoostMinEnergy.Value;
            try
            {
                if (hc.Energy.Current < min)
                {
                    Plugin.Log.LogInfo($"[CAS] boost refused: energy {hc.Energy.Current:0.#} < {min:0.#}");
                    return false;
                }
            }
            catch
            {
            }
        }

        ResetSnapshots();

        ApplyPainkiller(hc);
        ApplyStamina(player);
        ApplyDamageReduction(hc);
        ApplyWeight(player);
        ApplySkillBuffs(player);

        _nextPainkiller = Time.unscaledTime + PainkillerRefresh;
        _nextPurge = Time.unscaledTime + PurgeInterval;

        Plugin.Log.LogInfo(
            $"[CAS] Boost activated: drain={RzConfig.BoostEnergyDrain.Value:0.#}/s, " +
            $"regen={RzConfig.BoostHealthRegen.Value:0.#}/s, dmg-={RzConfig.BoostDamageReduction.Value:0}%");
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
                hc.ChangeEnergy(-RzConfig.BoostEnergyDrain.Value * deltaTime, null!);
                if (hc.Energy.Current <= 0f)
                {
                    Plugin.Log.LogInfo("[CAS] Boost ended: energy depleted");
                    EndNow();
                    return;
                }
            }
            catch
            {
            }
        }

        HealDamagedParts(hc, RzConfig.BoostHealthRegen.Value * deltaTime);

        AssertStamina(player);
        AssertWeight(player);

        if (now >= _nextPainkiller)
        {
            _nextPainkiller = now + PainkillerRefresh;
            RefreshPainkiller(hc);
        }

        if (now >= _nextPurge)
        {
            _nextPurge = now + PurgeInterval;
            PurgeContusions(hc);
        }
    }

    protected override void OnEndActive()
    {
        RevertAll();
        Plugin.Log.LogInfo("[CAS] Boost ended — cooldown started");
    }

    public override void Dispose()
    {
        base.Dispose();
        RevertAll();
    }

    // ── 生命回复 ────────────────────────────────────────────

    private static void HealDamagedParts(ActiveHealthController hc, float budget)
    {
        if (budget <= 0f)
            return;

        float totalMissing = 0f;

        for (int i = 0; i < HealParts.Length; i++)
        {
            MissingBuffer[i] = 0f;

            try
            {
                if (hc.IsBodyPartDestroyed(HealParts[i]))
                    continue;

                var health = hc.GetBodyPartHealth(HealParts[i], false);
                float miss = health.Maximum - health.Current;
                if (miss <= 0.01f)
                    continue;

                MissingBuffer[i] = miss;
                totalMissing += miss;
            }
            catch
            {
            }
        }

        if (totalMissing <= 0f)
            return;

        for (int i = 0; i < HealParts.Length; i++)
        {
            if (MissingBuffer[i] <= 0f)
                continue;

            float amount = budget * (MissingBuffer[i] / totalMissing);
            try
            {
                hc.ChangeHealth(HealParts[i], amount, default);
            }
            catch
            {
            }
        }
    }

    // ── 止痛（只管理我们自己那一针） ────────────────────────

    private void ApplyPainkiller(ActiveHealthController hc)
    {
        try
        {
            var emptyFloat = new Il2CppSystem.Nullable<float>();
            _ourPainkiller = hc.AddEffect<ActiveHealthController.PainKiller>(
                EBodyPart.Head, emptyFloat, emptyFloat, emptyFloat, emptyFloat, null!);
        }
        catch (Exception ex)
        {
            Plugin.Dbg($"boost painkiller failed: {ex.Message}");
        }
    }

    private void RefreshPainkiller(ActiveHealthController hc)
    {
        try
        {
            if (_ourPainkiller != null && ContainsEffect(hc, _ourPainkiller))
                return;

            var emptyFloat = new Il2CppSystem.Nullable<float>();
            _ourPainkiller = hc.AddEffect<ActiveHealthController.PainKiller>(
                EBodyPart.Head, emptyFloat, emptyFloat, emptyFloat, emptyFloat, null!);
        }
        catch (Exception ex)
        {
            Plugin.Dbg($"boost painkiller refresh failed: {ex.Message}");
        }
    }

    private void RemoveOurPainkiller(ActiveHealthController? hc)
    {
        if (_ourPainkiller == null)
            return;

        try
        {
            if (hc != null && ContainsEffect(hc, _ourPainkiller))
                _ourPainkiller.ForceResidue();
        }
        catch (Exception ex)
        {
            Plugin.Dbg($"boost painkiller cleanup failed: {ex.Message}");
        }

        _ourPainkiller = null;
    }

    private static bool ContainsEffect(ActiveHealthController hc, ActiveHealthController.Effect effect)
    {
        try
        {
            var effects = hc.Effects;
            if (effects == null)
                return false;

            var list = Il2CppCompat.Enumerate(effects);
            for (int i = 0; i < list.Count; i++)
            {
                if (Il2CppCompat.Same(list[i], effect))
                    return true;
            }
        }
        catch
        {
        }

        return false;
    }

    // ── 防眩晕 ──────────────────────────────────────────────

    private static void PurgeContusions(ActiveHealthController hc)
    {
        try
        {
            var effects = hc.Effects;
            if (effects == null)
                return;

            var list = Il2CppCompat.Enumerate(effects);
            for (int i = list.Count - 1; i >= 0; i--)
            {
                var contusion = Il2CppCompat.TryCast<ActiveHealthController.Contusion>(list[i]);
                if (contusion != null)
                {
                    try
                    {
                        contusion.ForceResidue();
                    }
                    catch
                    {
                    }
                }
            }
        }
        catch (Exception ex)
        {
            Plugin.Dbg($"boost contusion purge failed: {ex.Message}");
        }
    }

    // ── 耐力 ────────────────────────────────────────────────

    private void ApplyStamina(Player player)
    {
        try
        {
            var physical = player.Physical;
            if (physical == null)
                return;

            _origRestoreRateBuff = physical.RestoreRateBuff;
            _origCapacityBuff = physical.CapacityBuff;
            _staminaApplied = true;

            AssertStamina(player);
        }
        catch (Exception ex)
        {
            Plugin.Dbg($"boost stamina failed: {ex.Message}");
        }
    }

    private void AssertStamina(Player player)
    {
        if (!_staminaApplied)
            return;

        try
        {
            var physical = player.Physical;
            if (physical == null)
                return;

            physical.RestoreRateBuff = _origRestoreRateBuff + RzConfig.BoostStaminaRestore.Value;
            physical.CapacityBuff = _origCapacityBuff + RzConfig.BoostStaminaCapacity.Value;
        }
        catch
        {
        }
    }

    // ── 减伤 ────────────────────────────────────────────────

    private void ApplyDamageReduction(ActiveHealthController hc)
    {
        try
        {
            float percent = Mathf.Clamp(RzConfig.BoostDamageReduction.Value, 0f, 80f);
            if (percent <= 0f)
                return;

            _damageFactor = 1f - percent / 100f;
            hc.AddDamageMultiplier(_damageFactor);
            _damageApplied = true;
        }
        catch (Exception ex)
        {
            Plugin.Dbg($"boost damage reduction failed: {ex.Message}");
        }
    }

    // ── 负重 ────────────────────────────────────────────────

    private void ApplyWeight(Player player)
    {
        try
        {
            float bonusPercent = Mathf.Clamp(RzConfig.BoostWeightBonus.Value, 0f, 60f);
            if (bonusPercent <= 0f)
                return;

            var hc = player.ActiveHealthController;
            if (hc == null)
                return;

            _origWeightRelative = hc.CarryingWeightRelativeModifier;
            hc.CarryingWeightRelativeModifier = _origWeightRelative * (1f + bonusPercent / 100f);
            _weightApplied = true;
            RefreshWeight(player);
        }
        catch (Exception ex)
        {
            Plugin.Dbg($"boost weight failed: {ex.Message}");
            _weightApplied = false;
        }
    }

    private void AssertWeight(Player player)
    {
        if (!_weightApplied)
            return;

        try
        {
            var hc = player.ActiveHealthController;
            if (hc == null)
                return;

            float want = _origWeightRelative *
                         (1f + Mathf.Clamp(RzConfig.BoostWeightBonus.Value, 0f, 60f) / 100f);
            if (Mathf.Abs(hc.CarryingWeightRelativeModifier - want) > 0.0005f)
            {
                hc.CarryingWeightRelativeModifier = want;
                RefreshWeight(player);
            }
        }
        catch
        {
        }
    }

    private static void RefreshWeight(Player player)
    {
        try
        {
            var physical = player.Physical;
            physical?.UpdateWeightLimits();
            physical?.OnWeightUpdated();
        }
        catch
        {
        }
    }

    // ── 技能强化（力量额外加成 = 原版移动速度通道） ─────────

    private void ApplySkillBuffs(Player player)
    {
        try
        {
            int baseAmount = Mathf.Clamp(RzConfig.BoostSkillBonus.Value, 0, 30);
            int strengthExtra = Mathf.Clamp(RzConfig.BoostStrengthExtra.Value, 0, 40);

            var manager = player.Skills;
            if (manager == null)
                return;

            foreach (var rawName in RzConfig.BoostSkillList.Value.Split(','))
            {
                var name = rawName.Trim();
                if (name.Length == 0)
                    continue;

                if (!Enum.TryParse<ESkillId>(name, true, out var id))
                {
                    Plugin.Dbg($"boost skill: unknown '{name}'");
                    continue;
                }

                int amount = baseAmount;
                if (id == ESkillId.Strength)
                    amount += strengthExtra;

                if (amount <= 0)
                    continue;

                Skill? skill = null;
                try
                {
                    skill = manager.GetSkill(id);
                }
                catch
                {
                }

                if (skill == null)
                {
                    Plugin.Dbg($"boost skill: '{name}' unavailable");
                    continue;
                }

                skill.Buff += amount;
                _buffedSkills.Add((skill, amount));
            }

            Plugin.Log.LogInfo(
                $"[CAS] Boost skill buffs +{baseAmount} (strength +{baseAmount + strengthExtra}) x {_buffedSkills.Count} skill(s)");
        }
        catch (Exception ex)
        {
            Plugin.Dbg($"boost skills failed: {ex.Message}");
        }
    }

    // ── 还原 ────────────────────────────────────────────────

    private void RevertAll()
    {
        RemoveOurPainkiller(Raid.MainPlayer?.ActiveHealthController);

        for (int i = 0; i < _buffedSkills.Count; i++)
        {
            var (skill, amount) = _buffedSkills[i];
            try
            {
                if (skill != null)
                    skill.Buff -= amount;
            }
            catch
            {
            }
        }

        _buffedSkills.Clear();

        if (_staminaApplied)
        {
            try
            {
                var physical = Raid.MainPlayer?.Physical;
                if (physical != null)
                {
                    physical.RestoreRateBuff = _origRestoreRateBuff;
                    physical.CapacityBuff = _origCapacityBuff;
                }
            }
            catch
            {
            }

            _staminaApplied = false;
        }

        if (_weightApplied)
        {
            try
            {
                var player = Raid.MainPlayer;
                var hc = player?.ActiveHealthController;
                if (player != null && hc != null)
                {
                    hc.CarryingWeightRelativeModifier = _origWeightRelative;
                    RefreshWeight(player);
                }
            }
            catch
            {
            }

            _weightApplied = false;
        }

        if (_damageApplied)
        {
            try
            {
                Raid.MainPlayer?.ActiveHealthController?.AddDamageMultiplier(1f / _damageFactor);
            }
            catch
            {
            }

            _damageApplied = false;
        }
    }

    private void ResetSnapshots()
    {
        _staminaApplied = false;
        _damageApplied = false;
        _weightApplied = false;
        _ourPainkiller = null;
        _buffedSkills.Clear();
    }
}
