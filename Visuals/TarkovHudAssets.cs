using System;
using EFT.UI;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using CombatAugmentationSystem.Client.Core;
using TMPro;
using UnityEngine;

namespace CombatAugmentationSystem.Client.Visuals;

/// <summary>
/// 塔科夫原生配色体系 + 字体解析（复用游戏 Bender TMP 字体 + 自动 CJK 回退）+ 抗锯齿战术图标与 9-slice 边框精灵。
/// 全部程序生成，无需外部 AssetBundle，销毁时彻底释放自有纹理与字体图集。
/// </summary>
internal sealed class TarkovHudAssets : IDisposable
{
    // ── 塔科夫战术调色板（对齐原生 BattleUIScreen / InventoryScreen 质感） ──
    internal static readonly Color PanelBg = new Color32(14, 17, 15, 218);
    internal static readonly Color PanelBgDeep = new Color32(10, 12, 11, 234);
    internal static readonly Color PanelBgHover = new Color32(34, 38, 33, 236);
    internal static readonly Color PanelBgActive = new Color32(20, 34, 36, 228);

    internal static readonly Color BorderSubtle = new Color32(74, 77, 72, 220);
    internal static readonly Color BorderMuted = new Color32(52, 55, 50, 185);
    internal static readonly Color BorderTan = new Color32(189, 180, 147, 245);

    internal static readonly Color Ink = new Color32(214, 211, 197, 255);
    internal static readonly Color Muted = new Color32(148, 145, 134, 235);
    internal static readonly Color ReadyGreen = new Color32(114, 172, 108, 255);
    internal static readonly Color ActiveTeal = new Color32(94, 194, 212, 255);
    internal static readonly Color CooldownAmber = new Color32(217, 155, 56, 255);
    internal static readonly Color CoolantBlue = new Color32(92, 202, 236, 255);
    internal static readonly Color AlertRed = new Color32(206, 62, 56, 255);

    internal TMP_FontAsset? FontAsset { get; private set; }
    internal Sprite? FrameSprite { get; private set; }
    internal Sprite? WhiteSprite { get; private set; }
    internal Sprite? KeycapSprite { get; private set; }
    internal Sprite? RingSprite { get; private set; }
    internal Sprite? CircleHubSprite { get; private set; }
    internal Sprite? WheelSectorSprite { get; private set; }
    internal Sprite? WheelOuterArcSprite { get; private set; }
    internal Sprite? IconScan { get; private set; }
    internal Sprite? IconShield { get; private set; }
    internal Sprite? IconOverdrive { get; private set; }
    internal Sprite? IconChevron { get; private set; }

    private readonly System.Collections.Generic.List<Texture2D> _ownedTextures = new();
    private readonly System.Collections.Generic.List<Sprite> _ownedSprites = new();
    private TMP_FontAsset? _ownedCjkFont;
    private Font? _ownedOsFont;
    private bool _builtForChinese;

    internal TarkovHudAssets()
    {
        ResolveFonts();
        BuildSprites();
    }

    internal void EnsureLanguageFont()
    {
        bool zh = Loc.IsChinese;
        if (zh == _builtForChinese && FontAsset != null)
            return;

        DisposeOwnedFont();
        ResolveFonts();
    }

    private void ResolveFonts()
    {
        _builtForChinese = Loc.IsChinese;
        TMP_FontAsset? nativeFont = FindNativeTarkovFont();

        if (_builtForChinese && (nativeFont == null || !HasCjkGlyph(nativeFont)))
        {
            try
            {
                _ownedOsFont = Font.CreateDynamicFontFromOSFont(
                    new Il2CppStringArray(new[] { "Microsoft YaHei", "Microsoft YaHei UI", "SimHei", "SimSun" }),
                    22);
                if (_ownedOsFont != null && _ownedOsFont.dynamic)
                {
                    _ownedCjkFont = TMP_FontAsset.CreateFontAsset(_ownedOsFont);
                    if (_ownedCjkFont != null)
                    {
                        if (nativeFont != null)
                        {
                            var fallbacks = new Il2CppSystem.Collections.Generic.List<TMP_FontAsset>();
                            fallbacks.Add(nativeFont);
                            _ownedCjkFont.fallbackFontAssetTable = fallbacks;
                        }

                        FontAsset = _ownedCjkFont;
                        return;
                    }
                }
            }
            catch (Exception ex)
            {
                Plugin.Dbg($"CJK TMP font creation failed, using native fallback: {ex.Message}");
                DisposeOwnedFont();
            }
        }

        FontAsset = nativeFont;
    }

    private static TMP_FontAsset? FindNativeTarkovFont()
    {
        try
        {
            var battle = CommonUI.Instance?.EftBattleUIScreen;
            if (battle != null)
            {
                var tmp = battle.GetComponentInChildren<TextMeshProUGUI>(true);
                if (tmp != null && tmp.font != null)
                    return tmp.font;
            }
        }
        catch
        {
        }

        try
        {
            var template = ItemUiContext.Instance?._gridWindowTemplate;
            if (template != null && template.Caption != null && template.Caption.font != null)
                return template.Caption.font;
        }
        catch
        {
        }

        try
        {
            var all = Resources.FindObjectsOfTypeAll<TMP_FontAsset>();
            if (all != null)
            {
                TMP_FontAsset? first = null;
                for (int i = 0; i < all.Length; i++)
                {
                    var f = all[i];
                    if (f == null)
                        continue;
                    first ??= f;
                    if (f.name != null && f.name.IndexOf("Bender", StringComparison.OrdinalIgnoreCase) >= 0)
                        return f;
                }

                return first;
            }
        }
        catch
        {
        }

        return null;
    }

    private static bool HasCjkGlyph(TMP_FontAsset font)
    {
        try
        {
            return font.HasCharacter('扫', true, false) && font.HasCharacter('盾', true, false);
        }
        catch
        {
            return false;
        }
    }

    // ── 精灵构建（2x 抗锯齿 SDF 光栅化） ─────────────────────

    private void BuildSprites()
    {
        WhiteSprite = MakeSprite("CAS_White", CreateTex("CAS_WhiteTex", 4, 4, new Color32[]
        {
            new(255,255,255,255), new(255,255,255,255), new(255,255,255,255), new(255,255,255,255),
            new(255,255,255,255), new(255,255,255,255), new(255,255,255,255), new(255,255,255,255),
            new(255,255,255,255), new(255,255,255,255), new(255,255,255,255), new(255,255,255,255),
            new(255,255,255,255), new(255,255,255,255), new(255,255,255,255), new(255,255,255,255),
        }));
        FrameSprite = MakeSlicedSprite("CAS_Frame", BuildFrameTexture(32, borderPx: 1, cornerCut: 0), new Vector4(4, 4, 4, 4));
        KeycapSprite = MakeSlicedSprite("CAS_Keycap", BuildFrameTexture(24, borderPx: 1, cornerCut: 2), new Vector4(4, 4, 4, 4));
        RingSprite = MakeSprite("CAS_Ring", BuildRingTexture(128, innerR: 0.72f, outerR: 0.94f));
        CircleHubSprite = MakeSprite("CAS_Hub", BuildHubCircleTexture(160));
        WheelSectorSprite = MakeSprite("CAS_Sector120", BuildAnnularSectorTexture(256, halfSpanDeg: 57.5f, innerR: 0.48f, outerR: 0.92f, borderOnly: false));
        WheelOuterArcSprite = MakeSprite("CAS_OuterArc120", BuildAnnularSectorTexture(256, halfSpanDeg: 57.5f, innerR: 0.945f, outerR: 0.992f, borderOnly: true));

        IconScan = MakeSprite("CAS_IconScan", BuildScanIcon(64));
        IconShield = MakeSprite("CAS_IconShield", BuildShieldIcon(64));
        IconOverdrive = MakeSprite("CAS_IconOverdrive", BuildOverdriveIcon(64));
        IconChevron = MakeSprite("CAS_IconChevron", BuildChevronMarkerIcon(32));
    }

    private Sprite MakeSprite(string name, Texture2D tex)
    {
        _ownedTextures.Add(tex);
        var sp = Sprite.Create(tex, new Rect(0, 0, tex.width, tex.height), new Vector2(0.5f, 0.5f), 100f);
        sp.name = name;
        sp.hideFlags = HideFlags.HideAndDontSave;
        _ownedSprites.Add(sp);
        return sp;
    }

    private Sprite MakeSlicedSprite(string name, Texture2D tex, Vector4 border)
    {
        _ownedTextures.Add(tex);
        var sp = Sprite.Create(tex, new Rect(0, 0, tex.width, tex.height), new Vector2(0.5f, 0.5f), 100f, 0u, SpriteMeshType.FullRect, border);
        sp.name = name;
        sp.hideFlags = HideFlags.HideAndDontSave;
        _ownedSprites.Add(sp);
        return sp;
    }

    private static Texture2D CreateTex(string name, int w, int h, Color32[] pixels)
    {
        var tex = new Texture2D(w, h, TextureFormat.RGBA32, false)
        {
            name = name,
            filterMode = FilterMode.Bilinear,
            wrapMode = TextureWrapMode.Clamp,
            hideFlags = HideFlags.HideAndDontSave,
        };
        tex.SetPixels32(pixels);
        tex.Apply(false, false);
        return tex;
    }

    /// <summary>9-slice 纯白/高对比度边框精灵（外 1px 亮边 + 内部透明，用于叠加着色框）。</summary>
    private static Texture2D BuildFrameTexture(int size, int borderPx, int cornerCut)
    {
        var pixels = new Color32[size * size];
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                int dx = Mathf.Min(x, size - 1 - x);
                int dy = Mathf.Min(y, size - 1 - y);
                if (cornerCut > 0 && dx + dy < cornerCut)
                {
                    pixels[y * size + x] = new Color32(255, 255, 255, 0);
                    continue;
                }

                bool isBorder = dx < borderPx || dy < borderPx || (cornerCut > 0 && dx + dy == cornerCut);
                pixels[y * size + x] = isBorder
                    ? new Color32(255, 255, 255, 255)
                    : new Color32(255, 255, 255, 0);
            }
        }

        return CreateTex("CAS_FrameTex", size, size, pixels);
    }

    private static Texture2D BuildRingTexture(int size, float innerR, float outerR)
    {
        float half = (size - 1) * 0.5f;
        float aa = 1.6f / half;
        var pixels = new Color32[size * size];

        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float dx = (x - half) / half;
                float dy = (y - half) / half;
                float r = Mathf.Sqrt(dx * dx + dy * dy);

                float aIn = SmoothStep(innerR - aa, innerR + aa, r);
                float aOut = 1f - SmoothStep(outerR - aa, outerR + aa, r);
                byte a = ToByte(aIn * aOut);
                pixels[y * size + x] = new Color32(255, 255, 255, a);
            }
        }

        return CreateTex("CAS_RingTex", size, size, pixels);
    }

    private static Texture2D BuildHubCircleTexture(int size)
    {
        float half = (size - 1) * 0.5f;
        float aa = 1.6f / half;
        var pixels = new Color32[size * size];

        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float dx = (x - half) / half;
                float dy = (y - half) / half;
                float r = Mathf.Sqrt(dx * dx + dy * dy);

                float fill = 1f - SmoothStep(0.95f - aa, 0.95f + aa, r);
                float rim = SmoothStep(0.91f - aa, 0.91f + aa, r) * (1f - SmoothStep(0.96f - aa, 0.96f + aa, r));

                // 内部微弱准星刻度
                float tick = 0f;
                if (r > 0.78f && r < 0.88f)
                {
                    if (Mathf.Abs(dx) < 0.018f || Mathf.Abs(dy) < 0.018f)
                        tick = 0.25f;
                }

                // 背景呈暗灰，边环呈亮白（乘以 Image.color）
                float lum = Mathf.Clamp01(0.18f + rim * 0.82f + tick * 0.45f);
                float alpha = Mathf.Clamp01(fill * 0.92f + rim * 0.98f);
                byte rgb = ToByte(lum);
                pixels[y * size + x] = new Color32(rgb, rgb, rgb, ToByte(alpha));
            }
        }

        return CreateTex("CAS_HubTex", size, size, pixels);
    }

    /// <summary>
    /// 120° 居中朝上（90°）的环形战术扇区精灵（带细间隙与 1px 清晰轮廓边框），
    /// 旋转 0° / -120° / -240° 即可拼出完整 3 槽塔科夫风格轮盘。
    /// </summary>
    private static Texture2D BuildAnnularSectorTexture(int size, float halfSpanDeg, float innerR, float outerR, bool borderOnly)
    {
        float half = (size - 1) * 0.5f;
        float aa = 1.6f / half;
        float halfSpanRad = halfSpanDeg * Mathf.Deg2Rad;
        var pixels = new Color32[size * size];

        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float dx = (x - half) / half;
                float dy = (y - half) / half;
                float r = Mathf.Sqrt(dx * dx + dy * dy);
                if (r < innerR - aa * 2f || r > outerR + aa * 2f)
                {
                    pixels[y * size + x] = new Color32(255, 255, 255, 0);
                    continue;
                }

                // 与正上方 (+Y) 的夹角
                float angFromTop = Mathf.Abs(Mathf.Atan2(dx, dy));
                float arcDist = (halfSpanRad - angFromTop) * r; // 弧长距离（单位化到半径空间）

                float maskR = SmoothStep(innerR - aa, innerR + aa, r) * (1f - SmoothStep(outerR - aa, outerR + aa, r));
                float maskA = SmoothStep(-aa, aa, arcDist);
                float mask = maskR * maskA;
                if (mask <= 0.001f)
                {
                    pixels[y * size + x] = new Color32(255, 255, 255, 0);
                    continue;
                }

                if (borderOnly)
                {
                    pixels[y * size + x] = new Color32(255, 255, 255, ToByte(mask));
                    continue;
                }

                // 扇区边缘轻微提亮（1.5px 战术内描边）
                float distToEdge = Mathf.Min(Mathf.Min(r - innerR, outerR - r), arcDist);
                float edgeLine = 1f - SmoothStep(0.010f, 0.024f, distToEdge);
                float grad = Mathf.Lerp(0.84f, 1.0f, (r - innerR) / Mathf.Max(0.01f, outerR - innerR));
                float lum = Mathf.Clamp01(grad * 0.78f + edgeLine * 0.35f);
                byte rgb = ToByte(lum);
                pixels[y * size + x] = new Color32(rgb, rgb, rgb, ToByte(mask));
            }
        }

        return CreateTex(borderOnly ? "CAS_OuterArcTex" : "CAS_SectorTex", size, size, pixels);
    }

    // ── 战术图标（64×64 抗锯齿矢量光栅化） ───────────────────

    /// <summary>扫描仪图标：光学取景四角括号 + 中心瞄准环 + 锁定十字点。</summary>
    private static Texture2D BuildScanIcon(int size)
    {
        float half = (size - 1) * 0.5f;
        var pixels = new Color32[size * size];

        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float px = (x - half) / half;
                float py = (y - half) / half;
                float ax = Mathf.Abs(px);
                float ay = Mathf.Abs(py);
                float r = Mathf.Sqrt(px * px + py * py);

                // 外框四角战术括号
                bool cornerH = ay >= 0.66f && ay <= 0.78f && ax >= 0.34f && ax <= 0.78f;
                bool cornerV = ax >= 0.66f && ax <= 0.78f && ay >= 0.34f && ay <= 0.78f;
                float corner = (cornerH || cornerV) ? 1f : 0f;

                // 内光学瞄准环
                float ring = SmoothStep(0.32f, 0.37f, r) * (1f - SmoothStep(0.45f, 0.50f, r));

                // 十字短刻度
                float cross = ((ax < 0.055f && ay > 0.16f && ay < 0.58f) || (ay < 0.055f && ax > 0.16f && ax < 0.58f)) ? 0.92f : 0f;

                // 中心锁定点
                float dot = 1f - SmoothStep(0.08f, 0.14f, r);

                float a = Mathf.Clamp01(Mathf.Max(Mathf.Max(corner, ring), Mathf.Max(cross, dot)));
                pixels[y * size + x] = new Color32(255, 255, 255, ToByte(a));
            }
        }

        return CreateTex("CAS_IconScanTex", size, size, pixels);
    }

    /// <summary>立场盾图标：科幻削角盾徽外框 + 内部能量六角核心。</summary>
    private static Texture2D BuildShieldIcon(int size)
    {
        float half = (size - 1) * 0.5f;
        var pixels = new Color32[size * size];

        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float px = (x - half) / half;
                float py = (y - half) / half;
                float ax = Mathf.Abs(px);

                // 科幻盾牌有向距离近似：上方微拱，下方尖收
                float topLimit = 0.74f - ax * ax * 0.24f;
                float sideLimit = py >= -0.05f ? 0.64f : Mathf.Lerp(0.64f, 0.0f, (-0.05f - py) / 0.78f);
                float dTop = topLimit - py;
                float dSide = sideLimit - ax;
                float d = Mathf.Min(dTop, dSide);

                float outer = SmoothStep(-0.03f, 0.03f, d);
                float border = outer * (1f - SmoothStep(0.09f, 0.15f, d));

                // 内部六角核心纹章
                float hy = py - 0.08f;
                float hexR = Mathf.Max(ax, ax * 0.5f + Mathf.Abs(hy) * 0.8660254f);
                float innerHex = SmoothStep(0.20f, 0.24f, hexR) * (1f - SmoothStep(0.30f, 0.34f, hexR));
                float innerFill = outer * 0.18f;

                float a = Mathf.Clamp01(Mathf.Max(border, Mathf.Max(innerHex * 0.9f, innerFill)));
                pixels[y * size + x] = new Color32(255, 255, 255, ToByte(a));
            }
        }

        return CreateTex("CAS_IconShieldTex", size, size, pixels);
    }

    /// <summary>超频图标：双层向上战术推进箭头 + 中心生化电脉冲。</summary>
    private static Texture2D BuildOverdriveIcon(int size)
    {
        float half = (size - 1) * 0.5f;
        var pixels = new Color32[size * size];

        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float px = (x - half) / half;
                float py = (y - half) / half;
                float ax = Mathf.Abs(px);

                // 两个向上战术 V 形脉冲箭标
                float chev1 = Mathf.Abs((py - 0.36f) + ax * 0.82f);
                float chev2 = Mathf.Abs((py + 0.02f) + ax * 0.82f);
                float chev3 = Mathf.Abs((py + 0.40f) + ax * 0.82f);

                float span1 = ax <= 0.62f ? (1f - SmoothStep(0.07f, 0.13f, chev1)) : 0f;
                float span2 = ax <= 0.54f ? (1f - SmoothStep(0.07f, 0.13f, chev2)) : 0f;
                float span3 = ax <= 0.44f ? (1f - SmoothStep(0.06f, 0.12f, chev3)) * 0.72f : 0f;

                // 两侧细竖向约束栏
                float rail = (ax >= 0.72f && ax <= 0.80f && Mathf.Abs(py) <= 0.52f) ? 0.55f : 0f;

                float a = Mathf.Clamp01(Mathf.Max(Mathf.Max(span1, span2), Mathf.Max(span3, rail)));
                pixels[y * size + x] = new Color32(255, 255, 255, ToByte(a));
            }
        }

        return CreateTex("CAS_IconOverdriveTex", size, size, pixels);
    }

    /// <summary>32×32 清晰战术倒三角目标指示符（带细暗边提高各种背景可读性）。</summary>
    private static Texture2D BuildChevronMarkerIcon(int size)
    {
        float half = (size - 1) * 0.5f;
        var pixels = new Color32[size * size];

        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float px = (x - half) / half;
                float py = (y - half) / half;
                float ax = Mathf.Abs(px);

                // 倒置实心战术三角（尖端朝下）
                float dTop = 0.45f - py;
                float dSlope = (py + 0.60f) * 0.78f - ax;
                float d = Mathf.Min(dTop, dSlope);

                float fill = SmoothStep(-0.08f, 0.06f, d);
                // 顶边微凹（战术翼标效果）
                float notch = (py > 0.20f && ax < 0.25f) ? SmoothStep(0.20f, 0.35f, py) * (1f - SmoothStep(0.15f, 0.28f, ax)) : 0f;
                float a = Mathf.Clamp01(fill * (1f - notch * 0.65f));
                pixels[y * size + x] = new Color32(255, 255, 255, ToByte(a));
            }
        }

        return CreateTex("CAS_ChevronTex", size, size, pixels);
    }

    private static float SmoothStep(float e0, float e1, float x)
    {
        float t = Mathf.Clamp01((x - e0) / Mathf.Max(0.0001f, e1 - e0));
        return t * t * (3f - 2f * t);
    }

    private static byte ToByte(float v) => (byte)Mathf.Clamp(Mathf.RoundToInt(v * 255f), 0, 255);

    private void DisposeOwnedFont()
    {
        if (_ownedCjkFont != null)
        {
            try
            {
                var textures = _ownedCjkFont.atlasTextures;
                if (textures != null)
                {
                    for (int i = 0; i < textures.Length; i++)
                        if (textures[i] != null)
                            UnityEngine.Object.Destroy(textures[i]);
                }

                if (_ownedCjkFont.material != null)
                    UnityEngine.Object.Destroy(_ownedCjkFont.material);

                UnityEngine.Object.Destroy(_ownedCjkFont);
            }
            catch
            {
            }

            _ownedCjkFont = null;
        }

        if (_ownedOsFont != null)
        {
            try
            {
                UnityEngine.Object.Destroy(_ownedOsFont);
            }
            catch
            {
            }

            _ownedOsFont = null;
        }
    }

    public void Dispose()
    {
        DisposeOwnedFont();

        for (int i = 0; i < _ownedSprites.Count; i++)
        {
            if (_ownedSprites[i] != null)
                UnityEngine.Object.Destroy(_ownedSprites[i]);
        }

        _ownedSprites.Clear();

        for (int i = 0; i < _ownedTextures.Count; i++)
        {
            if (_ownedTextures[i] != null)
                UnityEngine.Object.Destroy(_ownedTextures[i]);
        }

        _ownedTextures.Clear();
    }
}
