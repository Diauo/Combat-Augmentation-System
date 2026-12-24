using System;
using System.Collections.Generic;
using EFT.Ballistics;
using EFT.NetworkPackets;
using CombatAugmentationSystem.Client.Core;
using UnityEngine;
using UnityEngine.Rendering;

namespace CombatAugmentationSystem.Client.Visuals;

/// <summary>
/// 楔形一体化立场盾（严格按 1.80m × 1.50m 三视图设计）：
///  · 几何规格（以视线高度 Y_eye = 1.68m 为局部原点，1.80m 士兵参照）：
///      - 总宽 1.80m（中段 0.90m + 左右后掠 47° 侧翼各 0.45m，纵深收至 Z = 0.30m）
///      - 总高 1.50m（离地 0.40m ~ 1.90m，即视线 +0.22m ~ -1.28m，上下内收 28°）
///      - 12 顶点、9 块精确共面多面体折面（中上/中正/中下 3 矩形 + 左右各 1 梯形 2 三角形）
///  · 极简高质感科幻风格（无廉价蜂巢贴图）：
///      1. 通透洁净的淡青能量玻璃折面（视线穿过的上斜面自动更通透，侧翼与下折面略加深以突显立体折角）；
///      2. 20 条精确三维发光棱边结构线（外廓粗亮、内部折缝纤细锐利，任意视角不消失）；
///      3. 弹着点极简同心光环冲击波（严格贴合被命中的折面法线展开）；
///  · 14 三角形精确多面体 MeshCollider + Möller–Trumbore 线段求交兜底，零缝隙漏弹。
/// </summary>
internal sealed class ShieldVisual : IDisposable
{
    // 对齐正面垂直窗口中心（Y = 0.92m ~ 1.38m 的中上部 1.18m），让正面垂直区域正对玩家视线
    private const float SightlineY = 1.18f;
    private const float DeployDuration = 0.18f;
    private const int MaxRipples = 6;

    // 简洁科幻色相（对齐三视图淡冰青色调）
    private static readonly Color ColorHealthy = new(0.42f, 0.86f, 1.00f, 1f);
    private static readonly Color ColorHealthyEdge = new(0.68f, 0.94f, 1.00f, 1f);
    private static readonly Color ColorWarn = new(0.96f, 0.68f, 0.22f, 1f);
    private static readonly Color ColorCritical = new(1.00f, 0.28f, 0.24f, 1f);

    // 12 个精确三视图顶点（坐标相对视线高度 Y = 1.68m）
    private const int V_TL = 0, V_TR = 1, V_UL = 2, V_UR = 3, V_LL = 4, V_LR = 5;
    private const int V_BL = 6, V_BR = 7, V_WLT = 8, V_WLB = 9, V_WRT = 10, V_WRB = 11;

    private static readonly Vector3[] BaseVertices =
    {
        new(-0.45f, 1.90f - SightlineY, 0.50f), // 0: TL  (+0.72m)
        new(+0.45f, 1.90f - SightlineY, 0.50f), // 1: TR  (+0.72m)
        new(-0.45f, 1.38f - SightlineY, 0.78f), // 2: UL  (+0.20m，正面垂直区上沿)
        new(+0.45f, 1.38f - SightlineY, 0.78f), // 3: UR  (+0.20m)
        new(-0.45f, 0.92f - SightlineY, 0.78f), // 4: LL  (-0.26m，正面垂直区下沿)
        new(+0.45f, 0.92f - SightlineY, 0.78f), // 5: LR  (-0.26m)
        new(-0.45f, 0.40f - SightlineY, 0.50f), // 6: BL  (-0.78m)
        new(+0.45f, 0.40f - SightlineY, 0.50f), // 7: BR  (-0.78m)
        new(-0.90f, 1.68f - SightlineY, 0.30f), // 8: WLT (+0.50m)
        new(-0.90f, 0.62f - SightlineY, 0.30f), // 9: WLB (-0.56m)
        new(+0.90f, 1.68f - SightlineY, 0.30f), // 10: WRT (+0.50m)
        new(+0.90f, 0.62f - SightlineY, 0.30f), // 11: WRB (-0.56m)
    };

    private readonly struct FacetDef
    {
        public readonly int[] Indices;
        public readonly float AlphaMul;
        public readonly float BrightnessMul;

        public FacetDef(float alphaMul, float brightnessMul, params int[] indices)
        {
            AlphaMul = alphaMul;
            BrightnessMul = brightnessMul;
            Indices = indices;
        }
    }

    // 9 块精确共面折面（逆时针面向外侧 +Z）
    private static readonly FacetDef[] Facets =
    {
        // 中段上内收面
        new(0.75f, 0.96f, V_TL, V_TR, V_UR, V_UL),
        // 中段正面竖直装甲窗（正对视线：最通透，确保举枪瞄准零遮挡感）
        new(0.32f, 0.96f, V_UL, V_UR, V_LR, V_LL),
        // 中段下内收面
        new(0.85f, 0.92f, V_LL, V_LR, V_BR, V_BL),
        // 左侧翼上三角
        new(0.75f, 1.05f, V_TL, V_UL, V_WLT),
        // 左侧翼中梯形（47° 后掠竖直面）
        new(0.95f, 1.08f, V_UL, V_LL, V_WLB, V_WLT),
        // 左侧翼下三角
        new(0.90f, 0.96f, V_LL, V_BL, V_WLB),
        // 右侧翼上三角
        new(0.75f, 1.05f, V_TR, V_WRT, V_UR),
        // 右侧翼中梯形（47° 后掠竖直面）
        new(0.95f, 1.08f, V_UR, V_WRT, V_WRB, V_LR),
        // 右侧翼下三角
        new(0.90f, 0.96f, V_LR, V_WRB, V_BR),
    };

    // 20 条结构棱边（true = 外轮廓加粗棱边，false = 内部折缝细棱边）
    private static readonly (int A, int B, bool Outer)[] Edges =
    {
        // 外廓 8 边
        (V_TL, V_TR, true),
        (V_TR, V_WRT, true),
        (V_WRT, V_WRB, true),
        (V_WRB, V_BR, true),
        (V_BR, V_BL, true),
        (V_BL, V_WLB, true),
        (V_WLB, V_WLT, true),
        (V_WLT, V_TL, true),
        // 内部折缝 12 边
        (V_UL, V_UR, false),
        (V_LL, V_LR, false),
        (V_TL, V_UL, false),
        (V_UL, V_LL, false),
        (V_LL, V_BL, false),
        (V_TR, V_UR, false),
        (V_UR, V_LR, false),
        (V_LR, V_BR, false),
        (V_UL, V_WLT, false),
        (V_LL, V_WLB, false),
        (V_UR, V_WRT, false),
        (V_LR, V_WRB, false),
    };

    private sealed class ImpactRipple
    {
        public GameObject Go = null!;
        public Transform Transform = null!;
        public Material Material = null!;
        public float Age;
        public float Duration;
        public bool Active;
    }

    private GameObject? _root;
    private Transform? _transform;

    private MeshFilter? _fieldFilter;
    private MeshRenderer? _fieldRenderer;
    private MeshFilter? _frameFilter;
    private MeshRenderer? _frameRenderer;
    private MeshCollider? _meshCollider;
    private BallisticCollider? _ballistic;

    private Mesh? _fieldMesh;
    private Mesh? _frameMesh;
    private Mesh? _colliderMesh;
    private Mesh? _rippleRingMesh;

    private Material? _fieldMat;
    private Material? _frameMat;

    private readonly ImpactRipple[] _ripples = new ImpactRipple[MaxRipples];
    private int _nextRippleIdx;

    // 预构建碰撞三角形（略外扩以防边缘擦弹）
    private readonly List<(Vector3 A, Vector3 B, Vector3 C, Vector3 Normal)> _colliderTris = new();

    private float _scale = 1f;
    private float _durabilityRatio = 1f;
    private float _flash;
    private float _deployProgress = 1f;

    internal void Ensure()
    {
        if (_root != null)
            return;

        int layer = ShieldLayers.Layer >= 0 ? ShieldLayers.Layer : 0;

        _root = new GameObject("CombatAugmentationSystem WedgeShield")
        {
            layer = layer,
        };
        _transform = _root.transform;

        _fieldMat = BuildColoredMaterial("CAS_WedgeFieldMat", renderQueue: 3000);
        _frameMat = BuildColoredMaterial("CAS_WedgeFrameMat", renderQueue: 3001);

        _fieldMesh = BuildFacetGlassMesh();
        _frameMesh = BuildWireframeEdgesMesh();
        _colliderMesh = BuildColliderMesh(_colliderTris);
        _rippleRingMesh = BuildCleanRingMesh(segments: 28, innerR: 0.38f, outerR: 0.50f);

        // Layer 1: 洁净能量玻璃折面 + 弹道实体碰撞体
        var fieldGo = new GameObject("Wedge_GlassFacets") { layer = layer };
        fieldGo.transform.SetParent(_transform, false);

        _fieldFilter = fieldGo.AddComponent<MeshFilter>();
        _fieldFilter.sharedMesh = _fieldMesh;

        _fieldRenderer = fieldGo.AddComponent<MeshRenderer>();
        _fieldRenderer.shadowCastingMode = ShadowCastingMode.Off;
        _fieldRenderer.receiveShadows = false;
        _fieldRenderer.sharedMaterial = _fieldMat;

        _meshCollider = fieldGo.AddComponent<MeshCollider>();
        _meshCollider.sharedMesh = _colliderMesh;
        _meshCollider.convex = false;

        _ballistic = fieldGo.AddComponent<BallisticCollider>();
        _ballistic.TypeOfMaterial = MaterialType.MetalThick;
        _ballistic.HitType = EHitType.Default;
        _ballistic.PenetrationLevel = 99999f;
        _ballistic.PenetrationChance = 0f;
        _ballistic.RicochetChance = 0f;
        _ballistic.FragmentationChance = 0f;
        _ballistic.TrajectoryDeviationChance = 0f;
        _ballistic.TrajectoryDeviation = 0f;
        _ballistic.Associate(MaterialType.MetalThick);

        // Layer 2: 20 条三维发光结构棱边
        var frameGo = new GameObject("Wedge_GlowingEdges") { layer = layer };
        frameGo.transform.SetParent(_transform, false);

        _frameFilter = frameGo.AddComponent<MeshFilter>();
        _frameFilter.sharedMesh = _frameMesh;

        _frameRenderer = frameGo.AddComponent<MeshRenderer>();
        _frameRenderer.shadowCastingMode = ShadowCastingMode.Off;
        _frameRenderer.receiveShadows = false;
        _frameRenderer.sharedMaterial = _frameMat;

        // Layer 3: 极简受击扩散光环池
        InitRipplePool(layer);
    }

    internal void SetShieldScale(float scale)
    {
        _scale = Mathf.Clamp(scale, 0.6f, 2.2f);
        ApplyTransformScale();
    }

    internal void TriggerDeploy()
    {
        _deployProgress = 0.10f;
        ApplyTransformScale();
    }

    internal void SetVisible(bool visible)
    {
        if (_root != null && _root.activeSelf != visible)
            _root.SetActive(visible);

        if (!visible)
            ClearRipples();
    }

    internal void SnapTo(Vector3 eyePosition, Quaternion headingRotation)
    {
        if (_transform != null)
            _transform.SetPositionAndRotation(eyePosition, headingRotation);
    }

    internal void SetDurabilityRatio(float ratio) => _durabilityRatio = Mathf.Clamp01(ratio);

    internal void Flash() => _flash = 1f;

    /// <summary>在弹着点最近折面上生成极简扩散光环 + 短促能量闪烁。</summary>
    internal void FlashAt(Vector3 worldHitPoint)
    {
        _flash = 1f;

        if (_transform == null || _root == null || !_root.activeSelf)
            return;

        try
        {
            var local = _transform.InverseTransformPoint(worldHitPoint);
            FindClosestFacetPlane(local, out var snappedPos, out var normal);
            SpawnRipple(snappedPos + normal * 0.006f, Quaternion.LookRotation(normal, Vector3.up));
        }
        catch
        {
        }
    }

    internal bool MatchesCollider(Collider collider) =>
        _meshCollider != null && Il2CppCompat.Same(collider, _meshCollider);

    internal bool MatchesBallistic(BallisticCollider ballistic) =>
        _ballistic != null && Il2CppCompat.Same(ballistic, _ballistic);

    /// <summary>
    /// 精确线段与 9 折面（14 三角形）楔形盾求交（ApplyDamageInfo 兜底拦截）。
    /// </summary>
    internal bool SegmentIntersectsWedge(Vector3 worldOrigin, Vector3 worldEnd, out Vector3 worldImpact)
    {
        worldImpact = worldEnd;
        if (_transform == null || _colliderTris.Count == 0)
            return false;

        var a = _transform.InverseTransformPoint(worldOrigin);
        var b = _transform.InverseTransformPoint(worldEnd);
        var dir = b - a;
        float len = dir.magnitude;
        if (len < 1e-5f)
            return false;

        var rayDir = dir / len;
        float bestT = float.MaxValue;
        bool hitAny = false;

        for (int i = 0; i < _colliderTris.Count; i++)
        {
            var tri = _colliderTris[i];
            if (RayIntersectsTriangle(a, rayDir, len, tri.A, tri.B, tri.C, out float t) && t < bestT)
            {
                bestT = t;
                hitAny = true;
            }
        }

        if (hitAny)
        {
            worldImpact = _transform.TransformPoint(a + rayDir * bestT);
            return true;
        }

        return false;
    }

    private static bool RayIntersectsTriangle(
        Vector3 orig, Vector3 dir, float maxDist,
        Vector3 v0, Vector3 v1, Vector3 v2, out float t)
    {
        t = 0f;
        const float eps = 1e-6f;
        var e1 = v1 - v0;
        var e2 = v2 - v0;
        var h = Vector3.Cross(dir, e2);
        float a = Vector3.Dot(e1, h);
        if (a > -eps && a < eps)
            return false;

        float f = 1f / a;
        var s = orig - v0;
        float u = f * Vector3.Dot(s, h);
        if (u < 0f || u > 1f)
            return false;

        var q = Vector3.Cross(s, e1);
        float v = f * Vector3.Dot(dir, q);
        if (v < 0f || u + v > 1f)
            return false;

        float dist = f * Vector3.Dot(e2, q);
        if (dist >= 0f && dist <= maxDist)
        {
            t = dist;
            return true;
        }

        return false;
    }

    private void FindClosestFacetPlane(Vector3 localPos, out Vector3 closestPoint, out Vector3 normal)
    {
        closestPoint = new Vector3(0f, -0.53f, 0.78f);
        normal = Vector3.forward;
        float bestDistSq = float.MaxValue;

        for (int i = 0; i < _colliderTris.Count; i++)
        {
            var tri = _colliderTris[i];
            var center = (tri.A + tri.B + tri.C) * (1f / 3f);
            float d = Vector3.Dot(localPos - tri.A, tri.Normal);
            var proj = localPos - tri.Normal * d;
            float score = (proj - center).sqrMagnitude + d * d;
            if (score < bestDistSq)
            {
                bestDistSq = score;
                closestPoint = proj;
                normal = tri.Normal;
            }
        }
    }

    internal void Tick(float deltaTime)
    {
        if (_root == null || !_root.activeSelf)
            return;

        if (_deployProgress < 1f)
        {
            _deployProgress = Mathf.Min(1f, _deployProgress + deltaTime / DeployDuration);
            ApplyTransformScale();
        }

        _flash = Mathf.Max(0f, _flash - deltaTime * 4.2f);

        Color fillBase = _durabilityRatio > 0.5f
            ? Color.Lerp(ColorWarn, ColorHealthy, (_durabilityRatio - 0.5f) * 2f)
            : Color.Lerp(ColorCritical, ColorWarn, _durabilityRatio * 2f);

        Color edgeBase = _durabilityRatio > 0.5f
            ? Color.Lerp(ColorWarn, ColorHealthyEdge, (_durabilityRatio - 0.5f) * 2f)
            : Color.Lerp(ColorCritical, ColorWarn, _durabilityRatio * 2f);

        float pulse = 0.94f + 0.06f * Mathf.Sin(Time.unscaledTime * 3.8f);
        float critFlicker = _durabilityRatio < 0.30f
            ? (0.70f + 0.30f * Mathf.Sin(Time.unscaledTime * 24f))
            : 1f;

        float cfgOpacity = Mathf.Clamp(RzConfig.ShieldOpacity.Value, 0.03f, 0.65f);

        if (_fieldMat != null)
        {
            var fc = Color.Lerp(fillBase, Color.white, _flash * 0.45f);
            fc.a = Mathf.Clamp01(cfgOpacity * pulse * critFlicker + _flash * 0.16f);
            _fieldMat.SetColor("_Color", fc);
        }

        if (_frameMat != null)
        {
            var ec = Color.Lerp(edgeBase, Color.white, 0.18f + _flash * 0.72f);
            ec.a = Mathf.Clamp01((0.52f + cfgOpacity * 1.4f) * pulse * critFlicker + _flash * 0.32f);
            _frameMat.SetColor("_Color", ec);
        }

        TickRipples(deltaTime, edgeBase);
    }

    private void ApplyTransformScale()
    {
        if (_transform == null)
            return;

        float ease = 1f - (1f - _deployProgress) * (1f - _deployProgress) * (1f - _deployProgress);
        float sy = _scale * Mathf.Lerp(0.15f, 1f, ease);
        float sxz = _scale * Mathf.Lerp(0.70f, 1f, ease);
        _transform.localScale = new Vector3(sxz, sy, sxz);
    }

    // ── 局部受击光环池（极简圆环，无花哨杂纹） ────────────────

    private void InitRipplePool(int layer)
    {
        for (int i = 0; i < MaxRipples; i++)
        {
            var go = new GameObject($"Wedge_Ripple_{i}") { layer = layer };
            go.transform.SetParent(_transform, false);
            go.SetActive(false);

            var mf = go.AddComponent<MeshFilter>();
            mf.sharedMesh = _rippleRingMesh;

            var mr = go.AddComponent<MeshRenderer>();
            mr.shadowCastingMode = ShadowCastingMode.Off;
            mr.receiveShadows = false;

            var mat = BuildColoredMaterial($"CAS_WedgeRipple_{i}", renderQueue: 3002);
            mr.sharedMaterial = mat;

            _ripples[i] = new ImpactRipple
            {
                Go = go,
                Transform = go.transform,
                Material = mat,
            };
        }
    }

    private void SpawnRipple(Vector3 localPos, Quaternion localRot)
    {
        var r = _ripples[_nextRippleIdx];
        _nextRippleIdx = (_nextRippleIdx + 1) % MaxRipples;
        if (r == null || r.Go == null)
            return;

        r.Transform.localPosition = localPos;
        r.Transform.localRotation = localRot;
        r.Transform.localScale = Vector3.one * 0.06f;
        r.Age = 0f;
        r.Duration = 0.30f;
        r.Active = true;
        r.Go.SetActive(true);
    }

    private void TickRipples(float deltaTime, Color edgeColor)
    {
        for (int i = 0; i < MaxRipples; i++)
        {
            var r = _ripples[i];
            if (r == null || !r.Active)
                continue;

            r.Age += deltaTime;
            if (r.Age >= r.Duration)
            {
                r.Active = false;
                r.Go.SetActive(false);
                continue;
            }

            float t = r.Age / r.Duration;
            float easeOut = 1f - (1f - t) * (1f - t);
            float diameter = Mathf.Lerp(0.06f, 0.34f, easeOut);
            r.Transform.localScale = new Vector3(diameter, diameter, 1f);

            var c = Color.Lerp(Color.white, edgeColor, t * 0.65f);
            c.a = (1f - t) * (1f - t) * 0.85f;
            r.Material.SetColor("_Color", c);
        }
    }

    private void ClearRipples()
    {
        for (int i = 0; i < MaxRipples; i++)
        {
            var r = _ripples[i];
            if (r != null && r.Active)
            {
                r.Active = false;
                if (r.Go != null)
                    r.Go.SetActive(false);
            }
        }
    }

    // ── 网格生成：9 块洁净折面 + 20 条三维发光棱边 + 碰撞体 ──

    private static Mesh BuildFacetGlassMesh()
    {
        var verts = new List<Vector3>(48);
        var colors = new List<Color>(48);
        var tris = new List<int>(64);

        for (int f = 0; f < Facets.Length; f++)
        {
            var facet = Facets[f];
            var idxs = facet.Indices;

            // 计算折面中心，加入柔和的中心通透→边缘微提亮渐变，增强玻璃折面立体感
            Vector3 center = Vector3.zero;
            for (int k = 0; k < idxs.Length; k++)
                center += BaseVertices[idxs[k]];
            center /= idxs.Length;

            int cIdx = verts.Count;
            verts.Add(center);
            colors.Add(new Color(facet.BrightnessMul * 0.90f, facet.BrightnessMul * 0.96f, facet.BrightnessMul, facet.AlphaMul * 0.68f));

            int ringBase = verts.Count;
            for (int k = 0; k < idxs.Length; k++)
            {
                verts.Add(BaseVertices[idxs[k]]);
                colors.Add(new Color(facet.BrightnessMul, facet.BrightnessMul, facet.BrightnessMul, facet.AlphaMul));
            }

            for (int k = 0; k < idxs.Length; k++)
            {
                int next = (k + 1) % idxs.Length;
                tris.Add(cIdx);
                tris.Add(ringBase + k);
                tris.Add(ringBase + next);
            }
        }

        var mesh = new Mesh
        {
            name = "CAS_WedgeShieldGlassMesh",
            hideFlags = HideFlags.HideAndDontSave,
        };
        mesh.vertices = verts.ToArray();
        mesh.colors = colors.ToArray();
        mesh.triangles = tris.ToArray();
        mesh.RecalculateNormals();
        mesh.RecalculateBounds();
        return mesh;
    }

    /// <summary>
    /// 用 4 面体细棱柱绘制全部 20 条蓝图结构棱边（任意视角均清晰锐利，无扁平丝带消失现象）。
    /// </summary>
    private static Mesh BuildWireframeEdgesMesh()
    {
        var verts = new List<Vector3>(Edges.Length * 12);
        var colors = new List<Color>(Edges.Length * 12);
        var tris = new List<int>(Edges.Length * 24);

        for (int i = 0; i < Edges.Length; i++)
        {
            var (idxA, idxB, isOuter) = Edges[i];
            var a = BaseVertices[idxA];
            var b = BaseVertices[idxB];

            float radius = isOuter ? 0.0065f : 0.0038f;
            Color col = isOuter
                ? new Color(1.00f, 1.00f, 1.00f, 0.96f)
                : new Color(0.88f, 0.97f, 1.00f, 0.72f);

            AddPrismBeam(verts, colors, tris, a, b, radius, col);
        }

        var mesh = new Mesh
        {
            name = "CAS_WedgeShieldEdgesMesh",
            hideFlags = HideFlags.HideAndDontSave,
        };
        mesh.vertices = verts.ToArray();
        mesh.colors = colors.ToArray();
        mesh.triangles = tris.ToArray();
        mesh.RecalculateNormals();
        mesh.RecalculateBounds();
        return mesh;
    }

    private static void AddPrismBeam(
        List<Vector3> verts, List<Color> colors, List<int> tris,
        Vector3 a, Vector3 b, float r, Color col)
    {
        var axis = b - a;
        float len = axis.magnitude;
        if (len < 1e-5f)
            return;
        axis /= len;

        var refUp = Mathf.Abs(Vector3.Dot(axis, Vector3.up)) > 0.95f ? Vector3.right : Vector3.up;
        var u = Vector3.Cross(axis, refUp).normalized * r;
        var v = Vector3.Cross(axis, u).normalized * r;

        // 稍微沿轴两端延展半个半径，使各顶点交汇处无缝闭合
        var aExt = a - axis * (r * 0.7f);
        var bExt = b + axis * (r * 0.7f);

        int bIdx = verts.Count;
        Vector3[] offsets = { u, v, -u, -v };

        for (int k = 0; k < 4; k++)
        {
            verts.Add(aExt + offsets[k]);
            colors.Add(col);
        }

        for (int k = 0; k < 4; k++)
        {
            verts.Add(bExt + offsets[k]);
            colors.Add(col);
        }

        for (int k = 0; k < 4; k++)
        {
            int next = (k + 1) % 4;
            int a0 = bIdx + k;
            int a1 = bIdx + next;
            int b0 = bIdx + 4 + k;
            int b1 = bIdx + 4 + next;

            tris.Add(a0); tris.Add(b0); tris.Add(a1);
            tris.Add(a1); tris.Add(b0); tris.Add(b1);
        }
    }

    /// <summary>构建略微外扩（+6%）的 9 折面 14 三角形精确弹道碰撞体。</summary>
    private static Mesh BuildColliderMesh(List<(Vector3 A, Vector3 B, Vector3 C, Vector3 Normal)> outTris)
    {
        outTris.Clear();
        var pivot = new Vector3(0f, -0.03f, 0.30f);
        var expanded = new Vector3[BaseVertices.Length];
        for (int i = 0; i < BaseVertices.Length; i++)
            expanded[i] = pivot + (BaseVertices[i] - pivot) * 1.06f;

        var tris = new List<int>(42);
        for (int f = 0; f < Facets.Length; f++)
        {
            var idxs = Facets[f].Indices;
            for (int k = 1; k < idxs.Length - 1; k++)
            {
                int i0 = idxs[0];
                int i1 = idxs[k];
                int i2 = idxs[k + 1];
                tris.Add(i0);
                tris.Add(i1);
                tris.Add(i2);

                var a = expanded[i0];
                var b = expanded[i1];
                var c = expanded[i2];
                var n = Vector3.Cross(b - a, c - a);
                if (n.sqrMagnitude > 1e-8f)
                    n.Normalize();
                else
                    n = Vector3.forward;

                // 确保法线朝外（背离玩家身体中心）
                var center = (a + b + c) * (1f / 3f);
                if (Vector3.Dot(n, center - new Vector3(0f, center.y, 0f)) < 0f)
                    n = -n;

                outTris.Add((a, b, c, n));
            }
        }

        var mesh = new Mesh
        {
            name = "CAS_WedgeShieldColliderMesh",
            hideFlags = HideFlags.HideAndDontSave,
        };
        mesh.vertices = expanded;
        mesh.triangles = tris.ToArray();
        mesh.RecalculateNormals();
        mesh.RecalculateBounds();
        return mesh;
    }

    private static Mesh BuildCleanRingMesh(int segments, float innerR, float outerR)
    {
        var verts = new Vector3[segments * 2];
        var cols = new Color[segments * 2];
        var tris = new int[segments * 6];

        for (int i = 0; i < segments; i++)
        {
            float rad = i * Mathf.PI * 2f / segments;
            float cx = Mathf.Cos(rad);
            float sy = Mathf.Sin(rad);

            verts[i * 2] = new Vector3(cx * innerR, sy * innerR, 0f);
            cols[i * 2] = new Color(1f, 1f, 1f, 0.25f);
            verts[i * 2 + 1] = new Vector3(cx * outerR, sy * outerR, 0f);
            cols[i * 2 + 1] = new Color(1f, 1f, 1f, 1.0f);

            int next = (i + 1) % segments;
            int t = i * 6;
            tris[t] = i * 2;
            tris[t + 1] = i * 2 + 1;
            tris[t + 2] = next * 2;
            tris[t + 3] = next * 2;
            tris[t + 4] = i * 2 + 1;
            tris[t + 5] = next * 2 + 1;
        }

        var mesh = new Mesh
        {
            name = "CAS_WedgeRippleRing",
            hideFlags = HideFlags.HideAndDontSave,
        };
        mesh.vertices = verts;
        mesh.colors = cols;
        mesh.triangles = tris;
        mesh.RecalculateNormals();
        mesh.RecalculateBounds();
        return mesh;
    }

    private static Material BuildColoredMaterial(string name, int renderQueue)
    {
        var shader = Shader.Find("Hidden/Internal-Colored") ?? Shader.Find("UI/Default");
        var mat = new Material(shader!)
        {
            name = name,
            hideFlags = HideFlags.HideAndDontSave,
            renderQueue = renderQueue,
        };
        if (mat.HasProperty("_SrcBlend"))
            mat.SetInt("_SrcBlend", (int)BlendMode.SrcAlpha);
        if (mat.HasProperty("_DstBlend"))
            mat.SetInt("_DstBlend", (int)BlendMode.OneMinusSrcAlpha);
        if (mat.HasProperty("_Cull"))
            mat.SetInt("_Cull", (int)CullMode.Off);
        if (mat.HasProperty("_ZWrite"))
            mat.SetInt("_ZWrite", 0);
        if (mat.HasProperty("_ZTest"))
            mat.SetInt("_ZTest", (int)CompareFunction.LessEqual);
        mat.SetColor("_Color", ColorHealthy);
        return mat;
    }

    public void Dispose()
    {
        for (int i = 0; i < MaxRipples; i++)
        {
            if (_ripples[i] != null)
            {
                if (_ripples[i].Material != null)
                    UnityEngine.Object.Destroy(_ripples[i].Material);
                _ripples[i] = null!;
            }
        }

        if (_root != null)
        {
            UnityEngine.Object.Destroy(_root);
            _root = null;
            _transform = null;
        }

        DestroySafe(ref _fieldMat);
        DestroySafe(ref _frameMat);
        DestroySafe(ref _fieldMesh);
        DestroySafe(ref _frameMesh);
        DestroySafe(ref _colliderMesh);
        DestroySafe(ref _rippleRingMesh);

        _colliderTris.Clear();
        _fieldFilter = null;
        _fieldRenderer = null;
        _frameFilter = null;
        _frameRenderer = null;
        _meshCollider = null;
        _ballistic = null;
    }

    private static void DestroySafe<T>(ref T? obj) where T : UnityEngine.Object
    {
        if (obj != null)
        {
            UnityEngine.Object.Destroy(obj);
            obj = null;
        }
    }
}
