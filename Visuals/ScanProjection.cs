using UnityEngine;

namespace CombatAugmentationSystem.Client.Visuals;

/// <summary>Convert a single camera's projection into mask pixels and HUD canvas units.</summary>
internal readonly struct ScanProjection
{
    internal const int MaxRadius = 5;
    internal const float ChevronSize = 15f;
    private const float ChevronGap = 4f;
    private readonly float _height;
    private readonly float _focalPixels;
    private readonly float _maxWidth;

    internal ScanProjection(Camera camera, float maxWidth)
    {
        _height = Mathf.Max(1, camera.scaledPixelHeight);
        _focalPixels = Mathf.Abs(camera.projectionMatrix.m11) * _height * 0.5f;
        _maxWidth = Mathf.Clamp(maxWidth, 1f, MaxRadius);
    }

    internal int Radius(float depth)
    {
        // Use a standing reference so crouching, changing gear or losing a leg behind cover
        // never changes the width. At 9 m, 847p and 90° vertical FOV it projects to ~84 px.
        float pixels = 1.8f * _focalPixels / Mathf.Max(depth, 0.01f);
        return Mathf.Max(1, Mathf.RoundToInt(_maxWidth * Mathf.Clamp01(pixels / 84f)));
    }

    // WorldToViewportPoint returns normalized xy and camera-space depth in metres.
    // Allow for headgear, and for the torso rising above the head when leaning or prone.
    internal float MarkerY(Rect canvas, Vector3 head, Vector3 chest, Vector3 hips)
    {
        float top = UpperEdge(head, 0.25f);
        if (chest.z > 0f) top = Mathf.Max(top, UpperEdge(chest, 0.32f));
        if (hips.z > 0f) top = Mathf.Max(top, UpperEdge(hips, 0.30f));

        // Keep the entire fixed-size icon above the rim, even with low internal resolution.
        float rim = (Mathf.Ceil(_maxWidth) + 1f) * canvas.height / _height;
        return canvas.yMin + top * canvas.height + rim + ChevronSize * 0.5f + ChevronGap;
    }

    private float UpperEdge(Vector3 point, float allowance) =>
        point.y + allowance * _focalPixels / (_height * Mathf.Max(point.z, 0.01f));
}
