using CombatAugmentationSystem.Client.Core;
using CombatAugmentationSystem.Client.Skills;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace CombatAugmentationSystem.Client.Visuals;

public sealed partial class OverlayService
{
    private readonly LootLayout _lootLayout = new();
    private readonly LootCategory _categories = new();
    private readonly List<LootView> _lootPool = new();
    private RectTransform? _lootRoot;
    private TargetMarkerView? _lootProgress;

    private readonly record struct LootText(string Category, string Name, int Count, long Value, int Metres, bool Box, bool Chinese);
    private sealed record LootView(RectTransform Anchor, RectTransform Panel, Image Background, TextMeshProUGUI Title,
        TextMeshProUGUI Price, TextMeshProUGUI Distance)
    {
        public LootText LastText;
        public Color LastTint;
    }

    private void UpdateLootMarkers(ScanSkill scan, Camera cam)
    {
        var marks = scan.LootMarks;
        int used = 0;
        if (marks.Count > 0 && !_raid.Wheel.IsOpen)
        {
            var canvas = _canvasRect!.rect;
            string language = Loc.Language;
            bool zh = language.Equals("ch", StringComparison.OrdinalIgnoreCase);
            for (int i = 0; i < marks.Count && used < RzConfig.LootMaxLabels.Value; i++)
            {
                var mark = marks[i];
                var vp = cam.WorldToViewportPoint(mark.Position);
                if (vp.z <= cam.nearClipPlane) continue;
                float x = (vp.x - 0.5f) * canvas.width;
                float y = (vp.y - 0.5f) * canvas.height;
                // Completed marks can leave the scan frame. Keep the diamond anchored on screen.
                if (!_lootLayout.TryPlace(x, y, canvas.width / 2, canvas.height / 2, out float offset)) continue;

                if (used == _lootPool.Count) _lootPool.Add(CreateLootView());
                var view = _lootPool[used++];
                view.Anchor.anchoredPosition = new Vector2(x, y);
                view.Panel.anchoredPosition = new Vector2(offset, 0);
                if (!view.Anchor.gameObject.activeSelf) view.Anchor.gameObject.SetActive(true);

                // Live colour edits must update even if the pooled label's text is unchanged.
                var tint = BackgroundFor(mark.Value);
                if (view.LastTint != tint)
                {
                    view.Background.color = tint;
                    view.LastTint = tint;
                }
                // Project every frame, but avoid formatting and crossing IL2CPP for unchanged labels.
                int metres = RzConfig.ScanShowDistance.Value ? Mathf.RoundToInt(mark.Distance) : -1;
                string category = _categories.Resolve(mark.TemplateId, language);
                var text = new LootText(category, mark.Name, mark.Count, mark.Value, metres, mark.InContainer, zh);
                if (view.LastText == text) continue;
                SetText(view.Title, LootCategory.Title(category, mark.Name, mark.Count));
                string box = mark.InContainer ? (zh ? "箱内  " : "BOX  ") : "";
                SetText(view.Price, FormattableString.Invariant($"{box}{mark.Value:N0} RUB"));
                SetText(view.Distance, metres >= 0 ? $"{metres}m" : "");
                view.LastText = text;
            }
        }
        HideLootFrom(used);
    }

    private void UpdateLootProgress(ScanSkill scan, Camera cam)
    {
        if (_raid.Wheel.IsOpen || scan.LootProgress is not { } progress)
        {
            HideLootProgress();
            return;
        }

        var vp = cam.WorldToViewportPoint(progress.Position);
        var canvas = _canvasRect!.rect;
        var frame = _scanBoxRect!.sizeDelta * 0.5f;
        if (vp.z <= cam.nearClipPlane || !_lootLayout.TryProgress(
                (vp.x - 0.5f) * canvas.width, (vp.y - 0.5f) * canvas.height, frame.x, frame.y,
                out float x, out float y, out bool docked))
        {
            HideLootProgress();
            return;
        }

        var marker = _lootProgress ??= CreateMarkerView("LootProgress", _lootRoot!);
        marker.Root.anchoredPosition = new Vector2(x, y + RingOffset);
        string? caption = progress.Occluded ? Loc.T("遮挡", "OCC") : null;
        if (docked) caption = progress.Occluded ? Loc.T("物资 · 遮挡", "LOOT · OCC") : Loc.T("物资", "LOOT");
        ShowProgress(marker, progress.Ratio, RzConfig.LootProgressColor.Value, caption);
        if (!marker.RootObj.activeSelf) marker.RootObj.SetActive(true);
    }

    private void HideLootProgress()
    {
        if (_lootProgress != null && _lootProgress.RootObj.activeSelf)
            _lootProgress.RootObj.SetActive(false);
    }

    private static Color BackgroundFor(long value)
    {
        var tint = LootRules.Tier(value, RzConfig.LootTier2.Value, RzConfig.LootTier3.Value, RzConfig.LootTier4.Value) switch
        {
            4 => RzConfig.LootColor4.Value,
            3 => RzConfig.LootColor3.Value,
            2 => RzConfig.LootColor2.Value,
            _ => RzConfig.LootColor1.Value,
        };
        tint.a *= RzConfig.LootOpacity.Value;
        return tint;
    }

    private void HideLootFrom(int first)
    {
        for (int i = first; i < _lootPool.Count; i++)
        {
            var go = _lootPool[i].Anchor.gameObject;
            if (go.activeSelf) go.SetActive(false);
        }
    }

    private LootView CreateLootView()
    {
        var anchor = CreateRect($"Loot_{_lootPool.Count}", _lootRoot!);
        anchor.sizeDelta = Vector2.zero;
        var diamond = CreateRect("Diamond", anchor);
        diamond.sizeDelta = new Vector2(10, 10);
        diamond.localEulerAngles = new Vector3(0, 0, 45);
        AddImage(diamond, TarkovHudAssets.CoolantBlue, null);
        var inset = CreateRect("Inset", diamond);
        FillRect(inset, 2, 2, 2, 2);
        AddImage(inset, TarkovHudAssets.PanelBgDeep, null);

        var panel = CreateRect("FleaQuote", anchor);
        panel.sizeDelta = new Vector2(LootLayout.Width, LootLayout.Height);
        var background = AddImage(panel, Color.clear, null);
        var title = CreateText(panel, "", 12f, TarkovHudAssets.CoolantBlue, TextAlignmentOptions.MidlineLeft);
        title.fontStyle = FontStyles.Bold;
        title.enableAutoSizing = true;
        title.fontSizeMin = 10f;
        title.fontSizeMax = 12f;
        title.overflowMode = TextOverflowModes.Ellipsis;
        FillRect(title.rectTransform, 7, 2, 6, 17);
        var price = CreateText(panel, "", 12f, TarkovHudAssets.Ink, TextAlignmentOptions.MidlineLeft);
        price.overflowMode = TextOverflowModes.Ellipsis;
        FillRect(price.rectTransform, 7, 18, 42, 2);
        var distance = CreateText(panel, "", 11f, TarkovHudAssets.Ink, TextAlignmentOptions.MidlineRight);
        FillRect(distance.rectTransform, LootLayout.Width - 40, 18, 6, 2);
        return new LootView(anchor, panel, background, title, price, distance);
    }
}
