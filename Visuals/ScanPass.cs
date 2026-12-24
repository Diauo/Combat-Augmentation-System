using System;
using System.Collections.Generic;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace CombatAugmentationSystem.Client.Visuals;

internal readonly record struct ScanDraw(Renderer Renderer, int Submeshes, int Group, float TargetDepth);

/// <summary>One instance per camera. Only the last two alpha composites touch camera colour.</summary>
internal sealed class ScanPass : IDisposable
{
    private RenderTexture? _mask;
    private readonly int _edge = Shader.PropertyToID("_CAS_Outline");
    private readonly Material[] _kinds = new Material[3];
    private readonly Material _expand;
    private readonly OutlineLayer?[] _layers = new OutlineLayer?[ScanProjection.MaxRadius + 1];
    private readonly Material _erase;
    private readonly Material _eraseVisible;
    private readonly Material _stripes;
    private readonly Material _composite;
    private readonly Material _hatch;
    private readonly Mesh _bands = new() { name = "CAS diagonal bands", hideFlags = HideFlags.HideAndDontSave };
    private int _width, _height, _samples;

    internal ScanPass(Shader solid, Shader colored, Shader ui)
    {
        for (int i = 0; i < _kinds.Length; ++i)
            _kinds[i] = Make(solid);
        _expand = Make(ui);

        // Zero/Zero clears even when the source mesh has black or transparent vertex colours.
        _erase = Blend(colored, BlendMode.Zero, CompareFunction.Always);
        _eraseVisible = Blend(colored, BlendMode.Zero, CompareFunction.LessEqual);
        _eraseVisible.SetFloat("_ZBias", -0.5f);
        _stripes = Blend(colored, BlendMode.DstAlpha, CompareFunction.Always);
        _composite = Make(ui);
        _hatch = Make(ui);
        // Preserve camera alpha (used by post-processing).
        _composite.SetInt("_ColorMask", (int)(ColorWriteMask.Red | ColorWriteMask.Green | ColorWriteMask.Blue));
        _hatch.SetInt("_ColorMask", (int)(ColorWriteMask.Red | ColorWriteMask.Green | ColorWriteMask.Blue));
    }

    private static Material Make(Shader shader) => new(shader) { hideFlags = HideFlags.HideAndDontSave };

    private static Material Blend(Shader shader, BlendMode src, CompareFunction test)
    {
        var mat = Make(shader);
        mat.SetInt("_SrcBlend", (int)src);
        mat.SetInt("_DstBlend", (int)BlendMode.Zero);
        mat.SetInt("_Cull", (int)CullMode.Off);
        mat.SetInt("_ZWrite", 0);
        mat.SetInt("_ZTest", (int)test);
        return mat;
    }

    internal void Record(CommandBuffer cmd, Camera cam, IReadOnlyList<ScanDraw> draws,
        Color pmc, Color scav, Color boss, float maxWidth, float opacity)
    {
        cmd.Clear();
        int w = cam.scaledPixelWidth, h = cam.scaledPixelHeight;
        if (draws.Count == 0 || w <= 0 || h <= 0)
            return;

        // Both attachments of the visibility pass must have the same MSAA sample count.
        // Deferred cameras have single-sample scene depth even when the output RT uses MSAA.
        int samples = 1;
        if (cam.allowMSAA && QualitySettings.antiAliasing > 1 && cam.actualRenderingPath == RenderingPath.Forward)
            samples = cam.targetTexture != null ? cam.targetTexture.antiAliasing : QualitySettings.antiAliasing;
        var proj = cam.projectionMatrix;
        var projection = new ScanProjection(cam, maxWidth);
        foreach (var layer in _layers)
            layer?.Draws.Clear();
        for (int i = 0; i < draws.Count; ++i)
        {
            var draw = draws[i];
            int radius = projection.Radius(draw.TargetDepth);
            (_layers[radius] ??= new OutlineLayer(radius)).Draws.Add(draw);
        }

        bool anyVisible = false;
        foreach (var layer in _layers)
            if (layer != null && layer.Draws.Count > 0)
                anyVisible |= layer.Prepare(cam, w, h);
        if (!anyVisible)
            return;

        Resize(w, h, samples);
        _kinds[0].color = pmc;
        _kinds[1].color = scav;
        _kinds[2].color = boss;
        _hatch.color = new Color(1f, 1f, 1f, opacity);

        var camera = new RenderTargetIdentifier(BuiltinRenderTextureType.CameraTarget);
        var view = cam.worldToCameraMatrix;
        var mask = new RenderTargetIdentifier(_mask!);
        cmd.GetTemporaryRT(_edge, w, h, 0, FilterMode.Point, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Default, samples);
        cmd.SetRenderTarget(_edge);
        cmd.ClearRenderTarget(false, true, Color.clear);
        cmd.SetRenderTarget(mask);
        cmd.ClearRenderTarget(true, true, Color.clear);

        // Accumulate wide to narrow. A distant silhouette never enters a wider expansion.
        // Reuse the same colour/depth mask so overlapping targets still resolve by depth.
        for (int radius = ScanProjection.MaxRadius; radius >= 1; --radius)
        {
            var layer = _layers[radius];
            if (layer == null || layer.Draws.Count == 0)
                continue;

            cmd.SetRenderTarget(mask);
            Draw(cmd, layer.Draws, null);
            cmd.SetRenderTarget(_edge);
            cmd.SetViewProjectionMatrices(Matrix4x4.identity, Matrix4x4.identity);
            cmd.DrawMesh(layer.Kernel, Matrix4x4.identity, _expand, 0, 0);
            cmd.SetViewProjectionMatrices(view, proj);
        }
        // Remove the union of the silhouettes, including all visible equipment and weapons.
        Draw(cmd, draws, _erase);

        // Read the camera's *actual depth attachment*, never its colour. Erase a pixel if ANY
        // surface passes LEqual. Back faces and gear underneath armour cannot paint it back in.
        cmd.SetRenderTarget(mask, camera);
        Draw(cmd, draws, _eraseVisible);

        // Replace RGB with screen-aligned bands, multiplied by the remaining coverage.
        cmd.SetRenderTarget(mask);
        cmd.SetViewProjectionMatrices(Matrix4x4.identity, Matrix4x4.identity);
        cmd.DrawMesh(_bands, Matrix4x4.identity, _stripes, 0, 0);
        cmd.SetViewProjectionMatrices(view, proj);
        cmd.Blit(mask, camera, _hatch, 0);
        cmd.Blit(_edge, camera, _composite, 0);
        cmd.ReleaseTemporaryRT(_edge);
    }

    private void Draw(CommandBuffer cmd, IReadOnlyList<ScanDraw> draws, Material? material)
    {
        for (int i = 0; i < draws.Count; i++)
        {
            var draw = draws[i];
            var mat = material ?? _kinds[draw.Group];
            for (int s = 0; s < draw.Submeshes; s++)
                cmd.DrawRenderer(draw.Renderer, mat, s, 0);
        }
    }

    // Only shade the marked region for the multi-tap expansion. Use a conservative world AABB
    // and abandon the optimisation when it crosses the near plane.
    private static Rect ScreenBounds(Camera cam, IReadOnlyList<ScanDraw> draws, int w, int h, float radius)
    {
        var bounds = draws[0].Renderer.bounds;
        for (int i = 1; i < draws.Count; ++i)
            bounds.Encapsulate(draws[i].Renderer.bounds);

        var lo = bounds.min;
        var hi = bounds.max;
        float left = w, right = 0, bottom = h, top = 0, pad = radius + 2;
        float near = cam.nearClipPlane;
        for (int i = 0; i < 8; ++i)
        {
            var p = cam.WorldToViewportPoint(new Vector3(
                (i & 1) == 0 ? lo.x : hi.x, (i & 2) == 0 ? lo.y : hi.y, (i & 4) == 0 ? lo.z : hi.z));
            if (p.z < near)
                return new Rect(0, 0, w, h);
            left = Mathf.Min(left, Mathf.Floor(p.x * w - pad));
            right = Mathf.Max(right, Mathf.Ceil(p.x * w + pad));
            bottom = Mathf.Min(bottom, Mathf.Floor(p.y * h - pad));
            top = Mathf.Max(top, Mathf.Ceil(p.y * h + pad));
        }

        // Snap outwards to avoid rebuilding the mesh as the camera moves a few pixels.
        const int tile = 64;
        return Rect.MinMaxRect(
            Mathf.Max(0, Mathf.Floor(left / tile) * tile), Mathf.Max(0, Mathf.Floor(bottom / tile) * tile),
            Mathf.Min(w, Mathf.Ceil(right / tile) * tile), Mathf.Min(h, Mathf.Ceil(top / tile) * tile));
    }

    private void Resize(int w, int h, int samples)
    {
        if (_mask != null && _mask.IsCreated() && _width == w && _height == h && _samples == samples)
            return;
        if (_mask != null) Object.Destroy(_mask);
        _mask = new RenderTexture(w, h, 24, RenderTextureFormat.ARGB32)
        {
            name = "CAS silhouette",
            antiAliasing = samples,
            hideFlags = HideFlags.HideAndDontSave,
            filterMode = FilterMode.Point,
            wrapMode = TextureWrapMode.Clamp,
        };
        if (!_mask.Create())
            throw new InvalidOperationException($"Cannot create scan mask ({w}x{h}, MSAA {samples})");
        _expand.mainTexture = _mask;
        BuildBands(w, h);
        _samples = samples;
        _width = w;
        _height = h;
    }

    // A separate cached mesh is needed for each active radius. Command buffers keep a reference
    // to the mesh until the camera renders, so updating one shared mesh would change every draw.
    private sealed class OutlineLayer
    {
        internal readonly List<ScanDraw> Draws = new();
        internal readonly Mesh Kernel = new() { name = "CAS outline taps", hideFlags = HideFlags.HideAndDontSave };
        private readonly int _radius;
        private readonly Il2CppStructArray<Vector3> _vertices;
        private readonly Il2CppStructArray<Vector2> _uv;
        private int _width, _height;
        private Rect _region;

        internal OutlineLayer(int radius)
        {
            _radius = radius;
            int count = radius >= 3 ? 16 : 8;
            _vertices = new Il2CppStructArray<Vector3>(count * 4);
            _uv = new Il2CppStructArray<Vector2>(count * 4);
        }

        internal bool Prepare(Camera cam, int w, int h)
        {
            int radius = _radius;
            var region = ScreenBounds(cam, Draws, w, h, radius);
            if (region.width <= 0 || region.height <= 0)
            {
                Draws.Clear();
                return false;
            }
            if (_width == w && _height == h && _region == region)
                return true;

            // Offset actual geometry. Blit can override _MainTex_ST, making texture offsets ineffective.
            int count = _vertices.Length / 4;
            float u0 = region.xMin / w, v0 = region.yMin / h;
            float u1 = region.xMax / w, v1 = region.yMax / h;
            for (int i = 0; i < count; i++)
            {
                float angle = i * Mathf.PI / 4f;
                float r = i < 8 ? radius : radius * 0.5f;
                float x = 2f * Mathf.Round(Mathf.Cos(angle) * r) / w - 1f;
                float y = 2f * Mathf.Round(Mathf.Sin(angle) * r) / h - 1f;
                int v = i * 4;
                _vertices[v] = new Vector3(x + 2 * u0, y + 2 * v0, 0);
                _vertices[v + 1] = new Vector3(x + 2 * u1, y + 2 * v0, 0);
                _vertices[v + 2] = new Vector3(x + 2 * u1, y + 2 * v1, 0);
                _vertices[v + 3] = new Vector3(x + 2 * u0, y + 2 * v1, 0);
                _uv[v] = new Vector2(u0, v0);
                _uv[v + 1] = new Vector2(u1, v0);
                _uv[v + 2] = new Vector2(u1, v1);
                _uv[v + 3] = new Vector2(u0, v1);
            }
            Kernel.vertices = _vertices;
            Kernel.uv = _uv;
            if (_width == 0)
                Kernel.triangles = QuadTriangles(count);
            _width = w;
            _height = h;
            _region = region;
            return true;
        }
    }

    private static int[] QuadTriangles(int count)
    {
        var triangles = new int[count * 6];
        for (int i = 0; i < count; ++i)
        {
            int v = i * 4, t = i * 6;
            triangles[t] = v;
            triangles[t + 1] = triangles[t + 3] = v + 1;
            triangles[t + 2] = triangles[t + 5] = v + 3;
            triangles[t + 4] = v + 2;
        }
        return triangles;
    }

    // A single cached mesh covers the viewport. Each pair of adjacent quads is a 45° stripe
    // and a grey gap. No dependence on model UVs, frame rate, or the camera's aspect ratio.
    private void BuildBands(int w, int h)
    {
        const int step = 10;
        int count = (w + h) / step + 2;
        var vertices = new Vector3[count * 8];
        var colors = new Color[vertices.Length];
        for (int i = 0; i < count * 2; ++i)
        {
            int v = i * 4;
            bool light = i % 2 == 0;
            float start = i / 2 * step - h + 0.5f;
            float x0 = (start + (light ? 0 : 3)) * 2f / w - 1f;
            float x1 = (start + (light ? 3 : step)) * 2f / w - 1f;
            float skew = 2f * h / w;
            vertices[v] = new Vector3(x0, -1, 0);
            vertices[v + 1] = new Vector3(x1, -1, 0);
            vertices[v + 2] = new Vector3(x1 + skew, 1, 0);
            vertices[v + 3] = new Vector3(x0 + skew, 1, 0);
            for (int k = 0; k < 4; k++)
                colors[v + k] = light ? Color.white : new Color(0.37f, 0.37f, 0.37f);
        }
        _bands.Clear();
        _bands.vertices = vertices;
        _bands.colors = colors;
        _bands.triangles = QuadTriangles(count * 2);
    }

    public void Dispose()
    {
        foreach (var mat in _kinds) Object.Destroy(mat);
        foreach (var layer in _layers)
            if (layer != null) Object.Destroy(layer.Kernel);
        Object.Destroy(_expand);
        if (_mask != null) Object.Destroy(_mask);
        Object.Destroy(_erase);
        Object.Destroy(_eraseVisible);
        Object.Destroy(_stripes);
        Object.Destroy(_composite);
        Object.Destroy(_hatch);
        Object.Destroy(_bands);
    }
}
