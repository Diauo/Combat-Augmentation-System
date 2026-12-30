using System;
using System.Collections.Generic;
using EFT;
using CombatAugmentationSystem.Client.Core;
using CombatAugmentationSystem.Client.Inputs;
using CombatAugmentationSystem.Client.Skills;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace CombatAugmentationSystem.Client.Visuals;

/// <summary>
/// 塔科夫风格战术 HUD 覆盖层（原生 UGUI + TextMeshPro + Bender 字体 + 抗锯齿战术精灵）：
///  1. 底部 3 槽战术模块坞（模仿塔科夫快捷槽美学：图标、选中沙金边框与 [V] 键帽、实时护盾耐久/冷却/水分加速条）；
///  2. 塔科夫战术轮盘（按住技能键平滑展开：3 扇区 120° 磨砂暗灰环、悬停高亮、中心资源遥测 ⚡/💧 与模块说明）；
///  3. 战术扫描框与世界目标标牌（随 FOV 角度锁定的四角光学括号、锁定环形进度、阵营倒三角 + 距离 + [OCC] 遮挡标识）。
/// 显示门控：仅在【战局内 + 活着 + 可操作】时显示。
/// </summary>
public sealed partial class OverlayService : IDisposable
{
    private const int MaxMarkerPool = 24;
    private const float WheelRadius = 154f;

    private readonly RaidManager _raid;

    private TarkovHudAssets? _assets;
    private Canvas? _canvas;
    private RectTransform? _canvasRect;
    private RectTransform? _hudScaleRoot;
    private Camera? _cam;
    private bool? _hudShown;
    private bool _updateErrorLogged;

    // ── 1. 底部 3 槽战术模块坞 ───────────────────────────────
    private const float CardWidth = 114f;
    private const float CardGap = 6f;
    private readonly SkillBarVisibility _barVisibility = new();
    private SkillBarLayout? _appliedLayout;
    private RectTransform? _dockRoot;
    private RectTransform? _dockHeader;
    private TextMeshProUGUI? _dockHeaderLeft;
    private TextMeshProUGUI? _dockHeaderRight;
    private readonly SlotCard[] _slotCards = new SlotCard[3];

    private sealed class SlotCard
    {
        public RectTransform Root = null!;
        public Image Background = null!;
        public Image Border = null!;
        public Image Icon = null!;
        public GameObject KeycapObj = null!;
        public Image KeycapBorder = null!;
        public TextMeshProUGUI KeycapText = null!;
        public TextMeshProUGUI NameLabel = null!;
        public TextMeshProUGUI StatusLabel = null!;
        public Image BarTrack = null!;
        public Image BarFill = null!;
    }

    // ── 2. 塔科夫战术轮盘 ────────────────────────────────────
    private GameObject? _wheelRootObj;
    private RectTransform? _wheelRoot;
    private CanvasGroup? _wheelGroup;
    private readonly WheelSectorView[] _wheelSectors = new WheelSectorView[3];
    private TextMeshProUGUI? _hubTitle;
    private TextMeshProUGUI? _hubDesc;
    private TextMeshProUGUI? _hubHint;
    private TextMeshProUGUI? _hubTelemetry;

    private sealed class WheelSectorView
    {
        public Image SectorBg = null!;
        public Image OuterArc = null!;
        public Image Icon = null!;
        public TextMeshProUGUI Title = null!;
        public TextMeshProUGUI Status = null!;
    }

    // ── 3. 战术扫描框与世界目标标牌 ──────────────────────
    private GameObject? _scanBoxRoot;
    private RectTransform? _scanBoxRect;
    private TextMeshProUGUI? _scanBoxTagLeft;
    private TextMeshProUGUI? _scanBoxTagRight;
    private RectTransform? _markersRoot;
    private readonly List<TargetMarkerView> _markerPool = new();
    private readonly List<TextMeshProUGUI> _allLabels = new();
    private TMP_FontAsset? _appliedFont;

    private sealed class TargetMarkerView
    {
        public GameObject RootObj = null!;
        public RectTransform Root = null!;
        public Image Chevron = null!;
        public Image ProgressBg = null!;
        public Image ProgressRing = null!;
        public TextMeshProUGUI DistLabel = null!;
        public TextMeshProUGUI SubLabel = null!;
    }

    public OverlayService(RaidManager raid)
    {
        _raid = raid;
    }

    public void Update()
    {
        if (!Ensure())
            return;

        bool show = ShouldShow(out string reason);
        if (_hudShown != show)
        {
            _hudShown = show;
            Plugin.Log.LogInfo($"[CAS] HUD {(show ? "shown" : "hidden")} ({reason})");
            _canvas!.gameObject.SetActive(show);
        }

        if (!show)
            return;

        try
        {
            _assets!.EnsureLanguageFont();
            SyncLabelFontsIfNeeded();
            ApplyHudScale();
            _cam = CameraResolver.Resolve();

            UpdateDock(Time.unscaledTime);
            UpdateWheel();
            UpdateScanOverlay();
        }
        catch (Exception ex)
        {
            if (!_updateErrorLogged)
            {
                _updateErrorLogged = true;
                Plugin.Log.LogError($"[CAS] overlay update failed: {ex}");
            }
        }
    }

    // ── 显示门控：战局 + 活着 + 可操作 ──────────────────────

    private bool ShouldShow(out string reason)
    {
        reason = "in-raid";

        Player? owner;
        try
        {
            owner = GamePlayerOwner.MyPlayer;
        }
        catch
        {
            owner = null;
        }

        if (owner == null || !Il2CppCompat.Same(owner, _raid.MainPlayer))
        {
            reason = "not-operable";
            return false;
        }

        bool alive;
        try
        {
            alive = owner.HealthController != null && owner.HealthController.IsAlive;
        }
        catch
        {
            alive = false;
        }

        if (!alive)
        {
            reason = "dead";
            return false;
        }

        if (_raid.Wheel.IsOpen)
        {
            reason = "wheel";
            return true;
        }

        if (Cursor.lockState != CursorLockMode.Locked)
        {
            reason = "cursor-free";
            return false;
        }

        return true;
    }

    private void ApplyHudScale()
    {
        float scale = Mathf.Clamp(RzConfig.HudScale.Value, 0.75f, 1.4f);
        if (_dockRoot != null)
            _dockRoot.localScale = new Vector3(scale, scale, 1f);
        if (_wheelRoot != null && !_raid.Wheel.IsOpen)
            _wheelRoot.localScale = new Vector3(scale, scale, 1f);
    }

    // ── 1. 底部 3 槽战术模块坞更新 ───────────────────────────

    private void UpdateDock(float now)
    {
        var wheel = _raid.Wheel;
        var skills = wheel.Skills;
        if (skills.Count == 0 || _dockRoot == null)
            return;

        var layout = new SkillBarLayout(RzConfig.BarShowScan.Value, RzConfig.BarShowShield.Value,
            RzConfig.BarShowBoost.Value, RzConfig.BarShowHeader.Value, RzConfig.BarShowKeycap.Value,
            RzConfig.BarShowProgress.Value);
        var options = new SkillBarOptions(RzConfig.BarEnabled.Value, layout, RzConfig.BarAutoHide.Value,
            RzConfig.BarHideDelay.Value, RzConfig.BarHideForSubtitles.Value);

        ReadResources(out float energy, out _, out bool hasRes);
        bool lowEnergy = hasRes && RzConfig.EnergyCostEnabled.Value && energy <= RzConfig.EnergyLockout.Value;
        bool anyCooling = false;
        bool anyBurning = false;
        bool anyDehydrated = false;
        for (int i = 0; i < skills.Count; i++)
        {
            anyCooling |= skills[i].CooldownRemaining > 0f;
            anyBurning |= skills[i].IsBurning;
            anyDehydrated |= skills[i].IsDehydratedCooldown;
        }

        bool showShield = (layout.Shield || layout.Header) && _raid.Shield.IsActive;
        var state = new SkillBarState(wheel.SelectedIndex, (int)RzConfig.SkillKey.Value, lowEnergy,
            layout.Scan && _raid.Scan.IsActive ? _raid.Scan.MarkedCount : null,
            showShield ? _raid.Shield.DurabilityLeft : null, showShield ? _raid.Shield.DurabilityMax : null,
            layout.Boost && _raid.Boost.IsActive, anyCooling, wheel.SkillKeyHeld || wheel.IsOpen);
        bool visible = _barVisibility.ShouldShow(now, state, options, SubtitleVisibility.IsVisible);
        var root = _dockRoot.gameObject;
        if (root.activeSelf != visible)
            root.SetActive(visible);
        if (!visible)
            return;

        if (_appliedLayout != layout)
            ApplyDockLayout(layout);

        string keyText = FormatKeyShort(RzConfig.SkillKey.Value);
        float pulse = 0.5f + 0.5f * Mathf.Sin(now * 6.5f);

        for (int i = 0; i < _slotCards.Length && i < skills.Count; i++)
        {
            if (!layout.ShowsCard(i))
                continue;
            var skill = skills[i];
            var card = _slotCards[i];
            bool selected = wheel.SelectedIndex == i;

            card.KeycapObj.SetActive(selected && layout.Keycap);
            if (selected && layout.Keycap)
                SetText(card.KeycapText, keyText);

            SetText(card.NameLabel, skill.DisplayName);

            Color bgCol;
            Color borderCol;
            Color iconCol;
            Color statusCol;
            Color barCol;
            float fillAmount;
            string statusStr;

            if (lowEnergy)
            {
                bgCol = TarkovHudAssets.PanelBg;
                borderCol = selected ? TarkovHudAssets.AlertRed : TarkovHudAssets.BorderMuted;
                iconCol = new Color(0.55f, 0.30f, 0.28f, 0.85f);
                statusCol = TarkovHudAssets.AlertRed;
                barCol = TarkovHudAssets.AlertRed;
                fillAmount = 1f;
                statusStr = Loc.T("低能锁定", "LOCKED");
            }
            else if (skill.IsActive)
            {
                bgCol = TarkovHudAssets.PanelBgActive;
                borderCol = selected ? TarkovHudAssets.ActiveTeal : new Color(0.30f, 0.62f, 0.68f, 0.90f);
                iconCol = TarkovHudAssets.ActiveTeal;
                statusCol = TarkovHudAssets.ActiveTeal;

                if (skill == _raid.Shield)
                {
                    float ratio = _raid.Shield.DurabilityRatio;
                    fillAmount = ratio;
                    barCol = ratio > 0.5f
                        ? TarkovHudAssets.ActiveTeal
                        : ratio > 0.25f ? TarkovHudAssets.CooldownAmber : TarkovHudAssets.AlertRed;
                    statusCol = barCol;
                    statusStr = $"{Mathf.CeilToInt(ratio * 100f)}%";
                }
                else if (skill == _raid.Scan)
                {
                    fillAmount = 1f;
                    barCol = new Color(TarkovHudAssets.ActiveTeal.r, TarkovHudAssets.ActiveTeal.g, TarkovHudAssets.ActiveTeal.b, 0.65f + 0.35f * pulse);
                    int marked = state.MarkedCount ?? 0;
                    statusStr = marked > 0 ? $"{Loc.T("标记", "TGT")} {marked}" : Loc.T("扫描中", "SCAN");
                }
                else
                {
                    fillAmount = 1f;
                    barCol = new Color(TarkovHudAssets.CooldownAmber.r, TarkovHudAssets.CooldownAmber.g, TarkovHudAssets.CooldownAmber.b, 0.72f + 0.28f * pulse);
                    iconCol = TarkovHudAssets.CooldownAmber;
                    statusCol = TarkovHudAssets.CooldownAmber;
                    statusStr = Loc.T("超频中", "ACTIVE");
                }
            }
            else if (skill.CooldownRemaining > 0f)
            {
                bgCol = TarkovHudAssets.PanelBg;
                float cdTotal = Mathf.Max(0.01f, skill.CooldownTotal);
                fillAmount = 1f - Mathf.Clamp01(skill.CooldownRemaining / cdTotal);

                if (skill.IsBurning)
                {
                    borderCol = Color.Lerp(TarkovHudAssets.CoolantBlue, Color.white, pulse * 0.35f);
                    iconCol = TarkovHudAssets.CoolantBlue;
                    statusCol = TarkovHudAssets.CoolantBlue;
                    barCol = TarkovHudAssets.CoolantBlue;
                    statusStr = $"{skill.CooldownRemaining:0}s ×{RzConfig.BoostSpeedMult.Value:0.#}";
                }
                else if (skill.IsDehydratedCooldown)
                {
                    borderCol = selected ? TarkovHudAssets.AlertRed : TarkovHudAssets.BorderSubtle;
                    iconCol = TarkovHudAssets.Muted;
                    statusCol = TarkovHudAssets.AlertRed;
                    barCol = TarkovHudAssets.AlertRed;
                    statusStr = $"{skill.CooldownRemaining:0}s ×0.5";
                }
                else
                {
                    borderCol = selected ? TarkovHudAssets.BorderTan : TarkovHudAssets.BorderSubtle;
                    iconCol = TarkovHudAssets.Muted;
                    statusCol = TarkovHudAssets.CooldownAmber;
                    barCol = TarkovHudAssets.CooldownAmber;
                    statusStr = $"{skill.CooldownRemaining:0}s";
                }
            }
            else
            {
                bgCol = selected ? TarkovHudAssets.PanelBgHover : TarkovHudAssets.PanelBg;
                borderCol = selected ? TarkovHudAssets.BorderTan : TarkovHudAssets.BorderSubtle;
                iconCol = selected ? TarkovHudAssets.Ink : TarkovHudAssets.Muted;
                statusCol = selected ? TarkovHudAssets.ReadyGreen : TarkovHudAssets.Muted;
                barCol = selected ? TarkovHudAssets.ReadyGreen : TarkovHudAssets.BorderSubtle;
                fillAmount = 1f;
                statusStr = Loc.T("就绪", "READY");
            }

            card.Background.color = bgCol;
            card.Border.color = borderCol;
            card.Icon.color = iconCol;
            card.NameLabel.color = selected || skill.IsActive ? TarkovHudAssets.Ink : TarkovHudAssets.Muted;
            card.StatusLabel.color = statusCol;
            card.BarFill.color = barCol;
            card.BarFill.fillAmount = fillAmount;
            card.KeycapBorder.color = borderCol;
            card.KeycapText.color = TarkovHudAssets.Ink;
            SetText(card.StatusLabel, statusStr);
        }

        // 顶部单行战术遥测标题栏
        if (!layout.Header)
            return;

        SetText(_dockHeaderLeft!, "T-800 // AUG");

        string rightText;
        Color rightColor;
        if (lowEnergy)
        {
            rightText = Loc.T("能量过低 — 系统封锁", "LOW ENERGY LOCKOUT");
            rightColor = TarkovHudAssets.AlertRed;
        }
        else if (anyBurning)
        {
            rightText = Loc.T($"水冷加速 ×{RzConfig.BoostSpeedMult.Value:0.#}", $"COOLANT BOOST ×{RzConfig.BoostSpeedMult.Value:0.#}");
            rightColor = TarkovHudAssets.CoolantBlue;
        }
        else if (_raid.Shield.IsActive)
        {
            rightText = $"{Loc.T("护盾耐久", "SHIELD")} {_raid.Shield.DurabilityLeft:0}/{_raid.Shield.DurabilityMax:0}";
            rightColor = _raid.Shield.DurabilityRatio < 0.30f ? TarkovHudAssets.AlertRed : TarkovHudAssets.ActiveTeal;
        }
        else if (anyDehydrated)
        {
            rightText = Loc.T("缺水降频 ×0.5", "DEHYDRATED ×0.5");
            rightColor = TarkovHudAssets.CooldownAmber;
        }
        else
        {
            rightText = Loc.T($"[{keyText}] 激活 / 长按切换", $"[{keyText}] CAST / HOLD WHEEL");
            rightColor = TarkovHudAssets.Muted;
        }

        _dockHeaderRight!.color = rightColor;
        SetText(_dockHeaderRight, rightText);
    }

    private void ApplyDockLayout(SkillBarLayout layout)
    {
        int count = layout.CardCount;
        float step = CardWidth + CardGap;
        float x = (_slotCards.Length - count) * step * 0.5f;
        for (int i = 0; i < _slotCards.Length; i++)
        {
            var card = _slotCards[i];
            bool show = layout.ShowsCard(i);
            card.Root.gameObject.SetActive(show);
            if (!show)
                continue;

            card.Root.anchoredPosition = new Vector2(x, 0f);
            card.BarTrack.gameObject.SetActive(layout.Progress);
            x += step;
        }

        // 标题保留整行宽度。只留提示文字时，把它下移到技能栏底部。
        _dockHeader!.gameObject.SetActive(layout.Header);
        _dockHeader.anchoredPosition = count == 0
            ? new Vector2(0f, _dockHeader.sizeDelta.y - _dockRoot!.sizeDelta.y)
            : Vector2.zero;
        _appliedLayout = layout;
    }

    // ── 2. 塔科夫战术轮盘更新 ────────────────────────────────

    private void UpdateWheel()
    {
        var wheel = _raid.Wheel;
        if (_wheelRootObj == null || _wheelGroup == null || _wheelRoot == null)
            return;

        if (!wheel.IsOpen)
        {
            if (_wheelRootObj.activeSelf)
                _wheelRootObj.SetActive(false);
            return;
        }

        if (!_wheelRootObj.activeSelf)
            _wheelRootObj.SetActive(true);

        // 平滑 90ms 展开动效
        float openT = Mathf.Clamp01(wheel.OpenElapsed / 0.09f);
        float ease = 1f - (1f - openT) * (1f - openT);
        float hudScale = Mathf.Clamp(RzConfig.HudScale.Value, 0.75f, 1.4f);
        _wheelGroup.alpha = ease;
        _wheelRoot.localScale = Vector3.one * (hudScale * Mathf.Lerp(0.90f, 1f, ease));

        var skills = wheel.Skills;
        for (int i = 0; i < _wheelSectors.Length && i < skills.Count; i++)
        {
            var skill = skills[i];
            var view = _wheelSectors[i];
            bool hot = wheel.HighlightedIndex == i;
            bool selected = wheel.SelectedIndex == i;

            Color sectorCol = hot
                ? new Color32(48, 54, 46, 240)
                : skill.IsActive
                    ? TarkovHudAssets.PanelBgActive
                    : TarkovHudAssets.PanelBgDeep;

            view.SectorBg.color = sectorCol;

            if (hot)
            {
                view.OuterArc.enabled = true;
                view.OuterArc.color = TarkovHudAssets.BorderTan;
            }
            else if (selected)
            {
                view.OuterArc.enabled = true;
                view.OuterArc.color = new Color(TarkovHudAssets.BorderTan.r, TarkovHudAssets.BorderTan.g, TarkovHudAssets.BorderTan.b, 0.55f);
            }
            else if (skill.IsActive)
            {
                view.OuterArc.enabled = true;
                view.OuterArc.color = TarkovHudAssets.ActiveTeal;
            }
            else
            {
                view.OuterArc.enabled = false;
            }

            view.Icon.color = hot ? TarkovHudAssets.BorderTan
                : skill.IsActive ? TarkovHudAssets.ActiveTeal
                : skill.Ready ? TarkovHudAssets.Ink : TarkovHudAssets.Muted;

            view.Title.color = hot || selected ? TarkovHudAssets.Ink : TarkovHudAssets.Muted;
            view.Status.color = skill.IsActive ? TarkovHudAssets.ActiveTeal
                : skill.CooldownRemaining > 0f ? (skill.IsBurning ? TarkovHudAssets.CoolantBlue : TarkovHudAssets.CooldownAmber)
                : TarkovHudAssets.ReadyGreen;

            SetText(view.Title, skill.DisplayName);
            SetText(view.Status, skill.StatusText);
        }

        // 中心战术轮毂信息
        int focusIdx = wheel.HighlightedIndex >= 0 ? wheel.HighlightedIndex : wheel.SelectedIndex;
        if (focusIdx >= 0 && focusIdx < skills.Count)
        {
            var focused = skills[focusIdx];
            string title = focused == _raid.Shield && !Loc.IsChinese
                ? focused.DisplayName
                : $"{focused.Code} // {focused.DisplayName}";
            SetText(_hubTitle!, title);
            SetText(_hubDesc!, focused.Description);
        }

        SetText(_hubHint!, wheel.HighlightedIndex >= 0
            ? Loc.T("松开或左键确认选择", "RELEASE / LMB TO SELECT")
            : Loc.T("移动准星选择模块", "MOVE TO SELECT MODULE"));

        ReadResources(out float energy, out float hydration, out bool hasRes);
        if (hasRes)
        {
            SetText(_hubTelemetry!, $"{Loc.T("能量", "ENG")} {energy:0}   |   {Loc.T("水分", "HYD")} {hydration:0}");
            _hubTelemetry!.color = energy <= RzConfig.EnergyLockout.Value
                ? TarkovHudAssets.AlertRed
                : hydration <= RzConfig.WaterThreshold.Value
                    ? TarkovHudAssets.CooldownAmber
                    : TarkovHudAssets.Muted;
        }
        else
        {
            SetText(_hubTelemetry!, string.Empty);
        }
    }

    // ── 3. 战术扫描框与敌方标牌更新 ──────────────────────

    private void UpdateScanOverlay()
    {
        var scan = _raid.Scan;
        bool active = scan.IsActive && _cam != null && _canvasRect != null;

        if (_scanBoxRoot != null && _scanBoxRoot.activeSelf != active)
            _scanBoxRoot.SetActive(active);

        if (!active)
        {
            HideAllMarkers();
            HideLootFrom(0);
            HideLootProgress();
            return;
        }

        _lootLayout.Clear();
        UpdateScanBoxRect(scan, _cam!);
        UpdateTargetMarkers(scan, _cam!);
        UpdateLootMarkers(scan, _cam!);
        UpdateLootProgress(scan, _cam!);
    }

    private void UpdateScanBoxRect(ScanSkill scan, Camera cam)
    {
        if (_scanBoxRect == null || _canvasRect == null)
            return;

        float fovTan = Mathf.Tan(Mathf.Clamp(cam.fieldOfView, 5f, 140f) * 0.5f * Mathf.Deg2Rad);
        if (fovTan < 0.001f)
            return;

        var canvas = _canvasRect.rect;
        float halfH = canvas.height * 0.5f * scan.BoxTanHalfY / fovTan;
        float halfW = canvas.height * 0.5f * scan.BoxTanHalfX / fovTan;
        _scanBoxRect.sizeDelta = new Vector2(
            Mathf.Clamp(halfW * 2f, 80f, canvas.width * 0.96f),
            Mathf.Clamp(halfH * 2f, 60f, canvas.height * 0.96f));

        SetText(_scanBoxTagLeft!, Loc.T("T-800 战术扫描仪", "T-800 TACTICAL SCANNER"));
        int marked = scan.MarkedCount;
        int scanning = scan.ScanningCount;
        SetText(_scanBoxTagRight!, Loc.T($"已锁定 {marked}  |  成像中 {scanning}", $"LOCKED {marked}  |  TRACK {scanning}"));
    }

    private void UpdateTargetMarkers(ScanSkill scan, Camera cam)
    {
        if (_canvasRect == null)
            return;

        var targets = scan.Targets;
        var canvas = _canvasRect.rect;
        var projection = new ScanProjection(cam, RzConfig.OutlineWidthPx.Value);
        int used = 0;

        for (int i = 0; i < targets.Count && used < MaxMarkerPool; i++)
        {
            var t = targets[i];
            if (Il2CppCompat.IsNull(t.Player) || !t.IsAlive)
                continue;

            bool showMarked = t.Marked;
            bool showProgress = !t.Marked && t.Progress > 0.001f;
            if (!showMarked && !showProgress)
                continue;

            if (!TryGetHeadCanvasPos(t, cam, canvas, projection, out var pos, out float dist))
                continue;

            var marker = GetOrCreateMarker(used++);
            if (!marker.RootObj.activeSelf)
                marker.RootObj.SetActive(true);

            pos.x = Mathf.Clamp(pos.x, canvas.xMin + 46f, canvas.xMax - 46f);
            // Do not push the chevron down over a head close to the top of the screen.
            pos.y = showMarked ? Mathf.Max(pos.y, canvas.yMin + 24f)
                               : Mathf.Clamp(pos.y, canvas.yMin + 24f, canvas.yMax - 32f);
            marker.Root.anchoredPosition = pos;

            if (scan.LootMarks.Count != 0 || scan.LootProgress.HasValue)
            {
                var feet = cam.WorldToViewportPoint(t.Position);
                float x = canvas.xMin + feet.x * canvas.width;
                float y = canvas.yMin + feet.y * canvas.height;
                _lootLayout.ReserveTarget(pos.x, pos.y, x, y);
            }

            Color factionCol = GetFactionColor(t.Kind);

            if (showMarked)
            {
                marker.Chevron.enabled = true;
                marker.Chevron.color = t.Occluded
                    ? new Color(factionCol.r, factionCol.g, factionCol.b, 0.78f)
                    : factionCol;
                marker.ProgressBg.enabled = false;
                marker.ProgressRing.enabled = false;

                if (RzConfig.ScanShowDistance.Value)
                {
                    marker.DistLabel.enabled = true;
                    marker.DistLabel.color = TarkovHudAssets.Ink;
                    SetText(marker.DistLabel, $"{dist:0}m");
                }
                else
                {
                    marker.DistLabel.enabled = false;
                }

                if (t.Occluded)
                {
                    marker.SubLabel.enabled = true;
                    marker.SubLabel.color = new Color(factionCol.r, factionCol.g, factionCol.b, 0.85f);
                    SetText(marker.SubLabel, Loc.T("遮挡", "OCC"));
                }
                else
                {
                    marker.SubLabel.enabled = false;
                }
            }
            else
            {
                // 扫描成像中：抗锯齿 360° 环形进度条（通畅=光学青，遮挡=战术琥珀）
                float ratio = Mathf.Clamp01(t.Progress / Mathf.Max(0.01f, t.Required));
                Color ringCol = t.Occluded ? TarkovHudAssets.CooldownAmber : TarkovHudAssets.ActiveTeal;
                ShowProgress(marker, ratio, ringCol, t.Occluded ? Loc.T("遮挡", "OCC") : null);
            }
        }

        for (int i = used; i < _markerPool.Count; i++)
        {
            if (_markerPool[i].RootObj.activeSelf)
                _markerPool[i].RootObj.SetActive(false);
        }
    }

    private static void ShowProgress(TargetMarkerView marker, float ratio, Color color, string? caption)
    {
        marker.Chevron.enabled = false;
        marker.ProgressBg.enabled = true;
        marker.ProgressRing.enabled = true;
        marker.ProgressRing.color = color;
        marker.ProgressRing.fillAmount = ratio;
        marker.DistLabel.enabled = true;
        marker.DistLabel.color = color;
        SetText(marker.DistLabel, $"{Mathf.RoundToInt(ratio * 100f)}%");
        marker.SubLabel.enabled = caption != null;
        if (caption != null)
        {
            marker.SubLabel.color = color;
            SetText(marker.SubLabel, caption);
        }
    }

    private void HideAllMarkers()
    {
        for (int i = 0; i < _markerPool.Count; i++)
        {
            if (_markerPool[i].RootObj.activeSelf)
                _markerPool[i].RootObj.SetActive(false);
        }
    }

    private static Color GetFactionColor(TargetKind kind) => kind switch
    {
        TargetKind.Pmc => RzConfig.PmcChamColor.Value,
        TargetKind.Boss => RzConfig.BossChamColor.Value,
        _ => RzConfig.ScavChamColor.Value,
    };

    private static bool TryGetHeadCanvasPos(ScannedTarget target, Camera cam, Rect canvas,
        ScanProjection projection, out Vector2 local, out float distance)
    {
        local = default;
        distance = 0f;

        try
        {
            var player = target.Player;
            var bones = player.PlayerBones;
            var head = bones?.Head?.position ?? player.Transform.position + Vector3.up * 1.6f;
            distance = Vector3.Distance(cam.transform.position, head);

            var vp = cam.WorldToViewportPoint(target.Marked ? head : head + Vector3.up * 0.34f);
            if (vp.z <= cam.nearClipPlane + 0.01f || !float.IsFinite(vp.x) || !float.IsFinite(vp.y))
                return false;

            local.x = canvas.xMin + vp.x * canvas.width;
            local.y = canvas.yMin + vp.y * canvas.height;
            if (target.Marked)
            {
                var chest = bones?.Ribcage;
                var hips = bones?.Pelvis;
                local.y = projection.MarkerY(canvas, vp,
                    chest != null ? cam.WorldToViewportPoint(chest.position) : default,
                    hips != null ? cam.WorldToViewportPoint(hips.position) : default);
            }
            return float.IsFinite(local.y);
        }
        catch
        {
            return false;
        }
    }

    private void ReadResources(out float energy, out float hydration, out bool valid)
    {
        energy = 0f;
        hydration = 0f;
        valid = false;
        try
        {
            var hc = _raid.MainPlayer?.ActiveHealthController;
            if (hc == null)
                return;
            energy = hc.Energy.Current;
            hydration = hc.Hydration.Current;
            valid = true;
        }
        catch
        {
        }
    }

    // ── UGUI 树构建 ──────────────────────────────────────────

    private bool Ensure()
    {
        if (_canvas != null && _dockRoot != null && _wheelRoot != null)
            return true;

        _markerPool.Clear();
        _lootPool.Clear();
        _lootProgress = null;
        _allLabels.Clear();
        _appliedFont = null;
        _hudShown = null;

        try
        {
            _assets?.Dispose();
            _assets = new TarkovHudAssets();

            var canvasGo = new GameObject("CombatAugmentationSystem TarkovHUD");
            _canvas = canvasGo.AddComponent<Canvas>();
            _canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            _canvas.sortingOrder = 32000;

            var scaler = canvasGo.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
            scaler.matchWidthOrHeight = 0.5f;

            _canvasRect = canvasGo.GetComponent<RectTransform>();

            _hudScaleRoot = CreateRect("HUD_Root", _canvasRect);
            FillRect(_hudScaleRoot);

            // Loot is always below the frame, player markers, skill bar and wheel.
            _lootRoot = CreateRect("LootMarkers", _hudScaleRoot);
            FillRect(_lootRoot);
            BuildScanBoxUi(_hudScaleRoot);
            _markersRoot = CreateRect("TargetMarkers", _hudScaleRoot);
            FillRect(_markersRoot);

            BuildDockUi(_hudScaleRoot);
            BuildWheelUi(_hudScaleRoot);

            Plugin.Log.LogInfo("[CAS] Tarkov-style tactical HUD created");
            return true;
        }
        catch (Exception ex)
        {
            Plugin.Log.LogError($"[CAS] HUD init failed: {ex}");
            return false;
        }
    }

    private void BuildDockUi(RectTransform parent)
    {
        const float cardH = 48f;
        float totalW = CardWidth * _slotCards.Length + CardGap * (_slotCards.Length - 1);
        _appliedLayout = null;

        _dockRoot = CreateRect("TacticalDock", parent);
        _dockRoot.anchorMin = new Vector2(0.5f, 0f);
        _dockRoot.anchorMax = new Vector2(0.5f, 0f);
        _dockRoot.pivot = new Vector2(0.5f, 0f);
        _dockRoot.anchoredPosition = new Vector2(0f, 82f);
        _dockRoot.sizeDelta = new Vector2(totalW, cardH + 20f);

        // 顶部单行微距遥测条
        var headerBar = CreateRect("HeaderBar", _dockRoot);
        _dockHeader = headerBar;
        headerBar.anchorMin = new Vector2(0f, 1f);
        headerBar.anchorMax = new Vector2(1f, 1f);
        headerBar.pivot = new Vector2(0.5f, 1f);
        headerBar.anchoredPosition = Vector2.zero;
        headerBar.sizeDelta = new Vector2(0f, 16f);

        _dockHeaderLeft = CreateText(headerBar, "T-800 // AUG", 11f, TarkovHudAssets.Muted, TextAlignmentOptions.MidlineLeft);
        FillRect(_dockHeaderLeft.rectTransform, left: 2f, right: 120f);

        _dockHeaderRight = CreateText(headerBar, string.Empty, 11f, TarkovHudAssets.Muted, TextAlignmentOptions.MidlineRight);
        FillRect(_dockHeaderRight.rectTransform, left: 100f, right: 2f);

        Sprite?[] icons = { _assets!.IconScan, _assets.IconShield, _assets.IconOverdrive };

        for (int i = 0; i < _slotCards.Length; i++)
        {
            var cardRect = CreateRect($"Slot_{i}", _dockRoot);
            cardRect.anchorMin = new Vector2(0f, 0f);
            cardRect.anchorMax = new Vector2(0f, 0f);
            cardRect.pivot = new Vector2(0f, 0f);
            cardRect.sizeDelta = new Vector2(CardWidth, cardH);

            var bg = AddImage(cardRect, TarkovHudAssets.PanelBg, null);

            var borderRect = CreateRect("Border", cardRect);
            FillRect(borderRect);
            var border = AddImage(borderRect, TarkovHudAssets.BorderSubtle, _assets.FrameSprite, sliced: true);

            // 左侧图标
            var iconRect = CreateRect("Icon", cardRect);
            iconRect.anchorMin = new Vector2(0f, 0.5f);
            iconRect.anchorMax = new Vector2(0f, 0.5f);
            iconRect.pivot = new Vector2(0f, 0.5f);
            iconRect.anchoredPosition = new Vector2(9f, 2f);
            iconRect.sizeDelta = new Vector2(24f, 24f);
            var iconImg = AddImage(iconRect, TarkovHudAssets.Ink, icons[i]);

            // 左上角塔科夫键帽 [V]（仅当前选中槽位显示）
            var keycapRect = CreateRect("Keycap", cardRect);
            keycapRect.anchorMin = new Vector2(0f, 1f);
            keycapRect.anchorMax = new Vector2(0f, 1f);
            keycapRect.pivot = new Vector2(0f, 1f);
            keycapRect.anchoredPosition = new Vector2(-1f, 1f);
            keycapRect.sizeDelta = new Vector2(18f, 16f);
            AddImage(keycapRect, TarkovHudAssets.PanelBgDeep, null);
            var kcBorderRect = CreateRect("KeycapBorder", keycapRect);
            FillRect(kcBorderRect);
            var kcBorder = AddImage(kcBorderRect, TarkovHudAssets.BorderTan, _assets.KeycapSprite, sliced: true);
            var kcText = CreateText(keycapRect, "V", 10f, TarkovHudAssets.Ink, TextAlignmentOptions.Center);
            kcText.fontStyle = FontStyles.Bold;
            FillRect(kcText.rectTransform);

            // 右侧标题 + 状态
            var nameLbl = CreateText(cardRect, string.Empty, 12.5f, TarkovHudAssets.Ink, TextAlignmentOptions.MidlineLeft);
            nameLbl.fontStyle = FontStyles.Bold;
            nameLbl.rectTransform.anchorMin = new Vector2(0f, 0.5f);
            nameLbl.rectTransform.anchorMax = new Vector2(1f, 1f);
            nameLbl.rectTransform.offsetMin = new Vector2(39f, -1f);
            nameLbl.rectTransform.offsetMax = new Vector2(-6f, -3f);

            var statusLbl = CreateText(cardRect, string.Empty, 11f, TarkovHudAssets.Muted, TextAlignmentOptions.MidlineLeft);
            statusLbl.rectTransform.anchorMin = new Vector2(0f, 0f);
            statusLbl.rectTransform.anchorMax = new Vector2(1f, 0.5f);
            statusLbl.rectTransform.offsetMin = new Vector2(39f, 6f);
            statusLbl.rectTransform.offsetMax = new Vector2(-6f, 0f);

            // 底部 3px 实时进度条
            var trackRect = CreateRect("BarTrack", cardRect);
            trackRect.anchorMin = new Vector2(0f, 0f);
            trackRect.anchorMax = new Vector2(1f, 0f);
            trackRect.pivot = new Vector2(0.5f, 0f);
            trackRect.offsetMin = new Vector2(2f, 2f);
            trackRect.offsetMax = new Vector2(-2f, 5f);
            var trackImg = AddImage(trackRect, new Color32(28, 31, 29, 220), null);

            var fillRect = CreateRect("BarFill", trackRect);
            FillRect(fillRect);
            var fillImg = AddImage(fillRect, TarkovHudAssets.ReadyGreen, _assets.WhiteSprite);
            fillImg.type = Image.Type.Filled;
            fillImg.fillMethod = Image.FillMethod.Horizontal;
            fillImg.fillOrigin = 0;

            _slotCards[i] = new SlotCard
            {
                Root = cardRect,
                Background = bg,
                Border = border,
                Icon = iconImg,
                KeycapObj = keycapRect.gameObject,
                KeycapBorder = kcBorder,
                KeycapText = kcText,
                NameLabel = nameLbl,
                StatusLabel = statusLbl,
                BarTrack = trackImg,
                BarFill = fillImg,
            };
        }
    }

    private void BuildWheelUi(RectTransform parent)
    {
        _wheelRoot = CreateRect("TacticalWheel", parent);
        _wheelRootObj = _wheelRoot.gameObject;
        _wheelRoot.anchorMin = new Vector2(0.5f, 0.5f);
        _wheelRoot.anchorMax = new Vector2(0.5f, 0.5f);
        _wheelRoot.pivot = new Vector2(0.5f, 0.5f);
        _wheelRoot.anchoredPosition = Vector2.zero;
        _wheelRoot.sizeDelta = new Vector2(WheelRadius * 2.4f, WheelRadius * 2.4f);
        _wheelGroup = _wheelRootObj.AddComponent<CanvasGroup>();
        _wheelGroup.blocksRaycasts = false;
        _wheelGroup.interactable = false;

        Sprite?[] icons = { _assets!.IconScan, _assets.IconShield, _assets.IconOverdrive };
        // 0 = 正上 (0°), 1 = 右下 (-120°), 2 = 左下 (-240°) — 与 WheelInputController 完全一致
        float[] zRotations = { 0f, -120f, -240f };
        float[] labelDeg = { 90f, -30f, 210f };

        float wheelDiameter = WheelRadius * 2.25f;

        for (int i = 0; i < 3; i++)
        {
            var secRect = CreateRect($"Sector_{i}", _wheelRoot);
            secRect.anchorMin = secRect.anchorMax = new Vector2(0.5f, 0.5f);
            secRect.sizeDelta = new Vector2(wheelDiameter, wheelDiameter);
            secRect.localEulerAngles = new Vector3(0f, 0f, zRotations[i]);
            var secImg = AddImage(secRect, TarkovHudAssets.PanelBgDeep, _assets.WheelSectorSprite);

            var arcRect = CreateRect($"OuterArc_{i}", _wheelRoot);
            arcRect.anchorMin = arcRect.anchorMax = new Vector2(0.5f, 0.5f);
            arcRect.sizeDelta = new Vector2(wheelDiameter, wheelDiameter);
            arcRect.localEulerAngles = new Vector3(0f, 0f, zRotations[i]);
            var arcImg = AddImage(arcRect, TarkovHudAssets.BorderTan, _assets.WheelOuterArcSprite);
            arcImg.enabled = false;

            float rad = labelDeg[i] * Mathf.Deg2Rad;
            var contentPos = new Vector2(Mathf.Cos(rad), Mathf.Sin(rad)) * (wheelDiameter * 0.355f);
            var contentRect = CreateRect($"SectorContent_{i}", _wheelRoot);
            contentRect.anchorMin = contentRect.anchorMax = new Vector2(0.5f, 0.5f);
            contentRect.anchoredPosition = contentPos;
            contentRect.sizeDelta = new Vector2(128f, 76f);

            var iconRect = CreateRect("Icon", contentRect);
            iconRect.anchorMin = iconRect.anchorMax = new Vector2(0.5f, 1f);
            iconRect.pivot = new Vector2(0.5f, 1f);
            iconRect.anchoredPosition = new Vector2(0f, -4f);
            iconRect.sizeDelta = new Vector2(28f, 28f);
            var iconImg = AddImage(iconRect, TarkovHudAssets.Ink, icons[i]);

            var titleLbl = CreateText(contentRect, string.Empty, 14f, TarkovHudAssets.Ink, TextAlignmentOptions.Center);
            titleLbl.fontStyle = FontStyles.Bold;
            titleLbl.rectTransform.anchorMin = new Vector2(0f, 0.5f);
            titleLbl.rectTransform.anchorMax = new Vector2(1f, 0.5f);
            titleLbl.rectTransform.anchoredPosition = new Vector2(0f, -8f);
            titleLbl.rectTransform.sizeDelta = new Vector2(0f, 20f);

            var statusLbl = CreateText(contentRect, string.Empty, 11.5f, TarkovHudAssets.ReadyGreen, TextAlignmentOptions.Center);
            statusLbl.rectTransform.anchorMin = new Vector2(0f, 0f);
            statusLbl.rectTransform.anchorMax = new Vector2(1f, 0f);
            statusLbl.rectTransform.pivot = new Vector2(0.5f, 0f);
            statusLbl.rectTransform.anchoredPosition = new Vector2(0f, 6f);
            statusLbl.rectTransform.sizeDelta = new Vector2(0f, 18f);

            _wheelSectors[i] = new WheelSectorView
            {
                SectorBg = secImg,
                OuterArc = arcImg,
                Icon = iconImg,
                Title = titleLbl,
                Status = statusLbl,
            };
        }

        // 中心轮毂圆盘
        float hubDiameter = wheelDiameter * 0.44f;
        var hubRect = CreateRect("WheelHub", _wheelRoot);
        hubRect.anchorMin = hubRect.anchorMax = new Vector2(0.5f, 0.5f);
        hubRect.sizeDelta = new Vector2(hubDiameter, hubDiameter);
        AddImage(hubRect, new Color32(195, 190, 175, 240), _assets.CircleHubSprite);

        _hubTitle = CreateText(hubRect, string.Empty, 12.5f, TarkovHudAssets.BorderTan, TextAlignmentOptions.Center);
        _hubTitle.fontStyle = FontStyles.Bold;
        _hubTitle.rectTransform.anchorMin = new Vector2(0.08f, 0.68f);
        _hubTitle.rectTransform.anchorMax = new Vector2(0.92f, 0.86f);
        _hubTitle.rectTransform.offsetMin = _hubTitle.rectTransform.offsetMax = Vector2.zero;

        _hubDesc = CreateText(hubRect, string.Empty, 10.5f, TarkovHudAssets.Ink, TextAlignmentOptions.Center);
        _hubDesc.textWrappingMode = TextWrappingModes.Normal;
        _hubDesc.rectTransform.anchorMin = new Vector2(0.10f, 0.36f);
        _hubDesc.rectTransform.anchorMax = new Vector2(0.90f, 0.67f);
        _hubDesc.rectTransform.offsetMin = _hubDesc.rectTransform.offsetMax = Vector2.zero;

        _hubHint = CreateText(hubRect, string.Empty, 10f, TarkovHudAssets.Muted, TextAlignmentOptions.Center);
        _hubHint.rectTransform.anchorMin = new Vector2(0.10f, 0.22f);
        _hubHint.rectTransform.anchorMax = new Vector2(0.90f, 0.36f);
        _hubHint.rectTransform.offsetMin = _hubHint.rectTransform.offsetMax = Vector2.zero;

        _hubTelemetry = CreateText(hubRect, string.Empty, 10.5f, TarkovHudAssets.Muted, TextAlignmentOptions.Center);
        _hubTelemetry.rectTransform.anchorMin = new Vector2(0.10f, 0.08f);
        _hubTelemetry.rectTransform.anchorMax = new Vector2(0.90f, 0.22f);
        _hubTelemetry.rectTransform.offsetMin = _hubTelemetry.rectTransform.offsetMax = Vector2.zero;

        _wheelRootObj.SetActive(false);
    }

    private void BuildScanBoxUi(RectTransform parent)
    {
        _scanBoxRect = CreateRect("TacticalScanFrame", parent);
        _scanBoxRoot = _scanBoxRect.gameObject;
        _scanBoxRect.anchorMin = _scanBoxRect.anchorMax = new Vector2(0.5f, 0.5f);
        _scanBoxRect.sizeDelta = new Vector2(640f, 360f);

        // 极细外框线（低透明度不遮挡视野）
        var hairlineRect = CreateRect("Hairline", _scanBoxRect);
        FillRect(hairlineRect);
        AddImage(hairlineRect, new Color(TarkovHudAssets.BorderTan.r, TarkovHudAssets.BorderTan.g, TarkovHudAssets.BorderTan.b, 0.24f), _assets!.FrameSprite, sliced: true);

        // 四角 L 形光学取景括号 + 四边中点短刻度
        Color bracketCol = new Color(TarkovHudAssets.BorderTan.r, TarkovHudAssets.BorderTan.g, TarkovHudAssets.BorderTan.b, 0.85f);
        const float len = 24f;
        const float thick = 2.5f;

        AddCornerBracket(_scanBoxRect, new Vector2(0f, 1f), new Vector2(0f, 1f), len, thick, bracketCol);
        AddCornerBracket(_scanBoxRect, new Vector2(1f, 1f), new Vector2(1f, 1f), len, thick, bracketCol);
        AddCornerBracket(_scanBoxRect, new Vector2(0f, 0f), new Vector2(0f, 0f), len, thick, bracketCol);
        AddCornerBracket(_scanBoxRect, new Vector2(1f, 0f), new Vector2(1f, 0f), len, thick, bracketCol);

        // 四边中点测距刻线
        Color tickCol = new Color(TarkovHudAssets.ActiveTeal.r, TarkovHudAssets.ActiveTeal.g, TarkovHudAssets.ActiveTeal.b, 0.55f);
        AddEdgeTick(_scanBoxRect, new Vector2(0.5f, 1f), new Vector2(1.5f, 8f), new Vector2(0f, -4f), tickCol);
        AddEdgeTick(_scanBoxRect, new Vector2(0.5f, 0f), new Vector2(1.5f, 8f), new Vector2(0f, 4f), tickCol);
        AddEdgeTick(_scanBoxRect, new Vector2(0f, 0.5f), new Vector2(8f, 1.5f), new Vector2(4f, 0f), tickCol);
        AddEdgeTick(_scanBoxRect, new Vector2(1f, 0.5f), new Vector2(8f, 1.5f), new Vector2(-4f, 0f), tickCol);

        // 左上/右上扫描状态文字
        _scanBoxTagLeft = CreateText(_scanBoxRect, string.Empty, 11f, new Color(TarkovHudAssets.BorderTan.r, TarkovHudAssets.BorderTan.g, TarkovHudAssets.BorderTan.b, 0.78f), TextAlignmentOptions.BottomLeft);
        _scanBoxTagLeft.rectTransform.anchorMin = new Vector2(0f, 1f);
        _scanBoxTagLeft.rectTransform.anchorMax = new Vector2(0.5f, 1f);
        _scanBoxTagLeft.rectTransform.pivot = new Vector2(0f, 0f);
        _scanBoxTagLeft.rectTransform.anchoredPosition = new Vector2(2f, 4f);
        _scanBoxTagLeft.rectTransform.sizeDelta = new Vector2(0f, 16f);

        _scanBoxTagRight = CreateText(_scanBoxRect, string.Empty, 11f, new Color(TarkovHudAssets.ActiveTeal.r, TarkovHudAssets.ActiveTeal.g, TarkovHudAssets.ActiveTeal.b, 0.85f), TextAlignmentOptions.BottomRight);
        _scanBoxTagRight.rectTransform.anchorMin = new Vector2(0.5f, 1f);
        _scanBoxTagRight.rectTransform.anchorMax = new Vector2(1f, 1f);
        _scanBoxTagRight.rectTransform.pivot = new Vector2(1f, 0f);
        _scanBoxTagRight.rectTransform.anchoredPosition = new Vector2(-2f, 4f);
        _scanBoxTagRight.rectTransform.sizeDelta = new Vector2(0f, 16f);

        _scanBoxRoot.SetActive(false);
    }

    private static void AddCornerBracket(RectTransform parent, Vector2 anchor, Vector2 pivot, float len, float thick, Color col)
    {
        var h = CreateRect("BracketH", parent);
        h.anchorMin = h.anchorMax = anchor;
        h.pivot = pivot;
        h.anchoredPosition = Vector2.zero;
        h.sizeDelta = new Vector2(len, thick);
        AddImage(h, col, null);

        var v = CreateRect("BracketV", parent);
        v.anchorMin = v.anchorMax = anchor;
        v.pivot = pivot;
        v.anchoredPosition = Vector2.zero;
        v.sizeDelta = new Vector2(thick, len);
        AddImage(v, col, null);
    }

    private static void AddEdgeTick(RectTransform parent, Vector2 anchor, Vector2 size, Vector2 offset, Color col)
    {
        var t = CreateRect("Tick", parent);
        t.anchorMin = t.anchorMax = anchor;
        t.pivot = new Vector2(0.5f, 0.5f);
        t.anchoredPosition = offset;
        t.sizeDelta = size;
        AddImage(t, col, null);
    }

    private TargetMarkerView GetOrCreateMarker(int index)
    {
        while (_markerPool.Count <= index)
            _markerPool.Add(CreateMarkerView($"TargetMarker_{_markerPool.Count}", _markersRoot!));
        return _markerPool[index];
    }

    private const float RingOffset = 12f;

    private TargetMarkerView CreateMarkerView(string name, RectTransform parent)
    {
        var root = CreateRect(name, parent);
        root.anchorMin = root.anchorMax = new Vector2(0.5f, 0.5f);
        root.sizeDelta = new Vector2(80f, 52f);

        var chevRect = CreateRect("Chevron", root);
        chevRect.anchorMin = chevRect.anchorMax = new Vector2(0.5f, 0.5f);
        chevRect.anchoredPosition = Vector2.zero;
        chevRect.sizeDelta = Vector2.one * ScanProjection.ChevronSize;
        var chev = AddImage(chevRect, TarkovHudAssets.AlertRed, _assets!.IconChevron);

        Image Ring(string part, Color tint)
        {
            var rect = CreateRect(part, root);
            rect.anchorMin = rect.anchorMax = new Vector2(0.5f, 0.5f);
            rect.anchoredPosition = new Vector2(0f, -RingOffset);
            rect.sizeDelta = new Vector2(24f, 24f);
            return AddImage(rect, tint, _assets.RingSprite);
        }
        var ringBg = Ring("ProgressBg", new Color32(14, 17, 15, 170));
        var ringFill = Ring("ProgressFill", TarkovHudAssets.ActiveTeal);
        ringFill.type = Image.Type.Filled;
        ringFill.fillMethod = Image.FillMethod.Radial360;
        ringFill.fillOrigin = (int)Image.Origin360.Top;
        ringFill.fillClockwise = true;

        var distLbl = CreateText(root, string.Empty, 12f, TarkovHudAssets.Ink, TextAlignmentOptions.Center);
        distLbl.fontStyle = FontStyles.Bold;
        distLbl.rectTransform.anchorMin = distLbl.rectTransform.anchorMax = new Vector2(0.5f, 0.5f);
        distLbl.rectTransform.anchoredPosition = new Vector2(0f, 14f);
        distLbl.rectTransform.sizeDelta = new Vector2(72f, 16f);

        var subLbl = CreateText(root, string.Empty, 9.5f, TarkovHudAssets.CooldownAmber, TextAlignmentOptions.Center);
        subLbl.fontStyle = FontStyles.Bold;
        subLbl.rectTransform.anchorMin = subLbl.rectTransform.anchorMax = new Vector2(0.5f, 0.5f);
        subLbl.rectTransform.anchoredPosition = new Vector2(0f, 26f);
        subLbl.rectTransform.sizeDelta = new Vector2(68f, 14f);

        root.gameObject.SetActive(false);
        return new TargetMarkerView
        {
            RootObj = root.gameObject,
            Root = root,
            Chevron = chev,
            ProgressBg = ringBg,
            ProgressRing = ringFill,
            DistLabel = distLbl,
            SubLabel = subLbl,
        };
    }

    // ── UGUI 辅助构造 ────────────────────────────────────────

    private static RectTransform CreateRect(string name, Transform parent)
    {
        var go = new GameObject(name);
        var rt = go.AddComponent<RectTransform>();
        rt.SetParent(parent, false);
        return rt;
    }

    private static void FillRect(RectTransform rt, float left = 0f, float top = 0f, float right = 0f, float bottom = 0f)
    {
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.one;
        rt.pivot = new Vector2(0.5f, 0.5f);
        rt.offsetMin = new Vector2(left, bottom);
        rt.offsetMax = new Vector2(-right, -top);
    }

    private static Image AddImage(RectTransform rt, Color color, Sprite? sprite, bool sliced = false)
    {
        var img = rt.gameObject.AddComponent<Image>();
        img.sprite = sprite;
        img.color = color;
        img.type = sliced && sprite != null ? Image.Type.Sliced : Image.Type.Simple;
        img.raycastTarget = false;
        return img;
    }

    private TextMeshProUGUI CreateText(Transform parent, string text, float size, Color color, TextAlignmentOptions align)
    {
        var rt = CreateRect("TMP", parent);
        var tmp = rt.gameObject.AddComponent<TextMeshProUGUI>();
        if (_assets?.FontAsset != null)
            tmp.font = _assets.FontAsset;
        tmp.fontSize = size;
        tmp.color = color;
        tmp.text = text;
        tmp.alignment = align;
        tmp.richText = false;
        tmp.textWrappingMode = TextWrappingModes.NoWrap;
        tmp.overflowMode = TextOverflowModes.Overflow;
        tmp.raycastTarget = false;

        // 微妙暗影描边保证任意战场背景（雪地/室内/夜视）均清晰可读
        try
        {
            tmp.outlineWidth = 0.09f;
            tmp.outlineColor = new Color32(8, 10, 9, 230);
        }
        catch
        {
        }

        _allLabels.Add(tmp);
        return tmp;
    }

    private void SyncLabelFontsIfNeeded()
    {
        var desired = _assets?.FontAsset;
        if (desired == null || Il2CppCompat.Same(desired, _appliedFont))
            return;

        _appliedFont = desired;
        for (int i = 0; i < _allLabels.Count; i++)
        {
            var lbl = _allLabels[i];
            if (lbl != null)
                lbl.font = desired;
        }
    }

    private static void SetText(TextMeshProUGUI label, string text)
    {
        if (label != null && label.text != text)
            label.text = text;
    }

    private static string FormatKeyShort(KeyCode key) => key switch
    {
        KeyCode.CapsLock => "CAP",
        KeyCode.LeftShift or KeyCode.RightShift => "SHF",
        KeyCode.LeftControl or KeyCode.RightControl => "CTL",
        KeyCode.LeftAlt or KeyCode.RightAlt => "ALT",
        KeyCode.Mouse3 => "M4",
        KeyCode.Mouse4 => "M5",
        KeyCode.Space => "SPC",
        _ => key.ToString().Length > 3 ? key.ToString().Substring(0, 3).ToUpperInvariant() : key.ToString().ToUpperInvariant(),
    };

    public void Dispose()
    {
        try
        {
            if (_canvas != null)
                UnityEngine.Object.Destroy(_canvas.gameObject);
        }
        catch (Exception ex)
        {
            Plugin.Log.LogWarning($"[CAS] overlay dispose failed: {ex.Message}");
        }

        _assets?.Dispose();
        _assets = null;
        _canvas = null;
        _canvasRect = null;
        _hudScaleRoot = null;
        _dockRoot = null;
        _dockHeader = null;
        _wheelRoot = null;
        _wheelRootObj = null;
        _scanBoxRoot = null;
        _scanBoxRect = null;
        _markersRoot = null;
        _markerPool.Clear();
        _lootRoot = null;
        _lootPool.Clear();
        _lootProgress = null;
        _allLabels.Clear();
        _appliedFont = null;
    }
}
