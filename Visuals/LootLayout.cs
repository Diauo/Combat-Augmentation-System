namespace CombatAugmentationSystem.Client.Visuals;

/// <summary>Centered canvas coordinates. The anchor never shifts away from the actual item.</summary>
internal sealed class LootLayout
{
    internal const float Width = 184, Height = 36;
    private const float Gap = 12, Padding = 3;
    private readonly List<Area> _reserved = new();
    private readonly record struct Area(float Left, float Bottom, float Right, float Top)
    {
        internal bool Intersects(Area other) => Left < other.Right && Right > other.Left &&
                                               Bottom < other.Top && Top > other.Bottom;
    }

    internal void Clear() => _reserved.Clear();

    internal void ReserveTarget(float headX, float markerY, float feetX, float feetY)
    {
        // Include the distance/OCC lines, progress ring, and projected silhouette below the marker.
        float margin = Math.Max(46, Math.Abs(markerY - feetY) * 0.3f);
        _reserved.Add(new Area(Math.Min(headX, feetX) - margin, Math.Min(markerY - 28, feetY - 10),
            Math.Max(headX, feetX) + margin, Math.Max(markerY + 38, feetY + 10)));
    }

    private bool Occupied(Area bounds)
    {
        foreach (var taken in _reserved)
            if (bounds.Intersects(taken)) return true;
        return false;
    }

    // Draw progress last. Keep the ring on the item whenever possible; when crowded, move only
    // the indicator to a free frame corner, never a completed item's diamond or a human marker.
    internal bool TryProgress(float x, float y, float halfWidth, float halfHeight,
        out float ringX, out float ringY, out bool docked)
    {
        ringX = x;
        ringY = y;
        docked = false;
        if (!float.IsFinite(x) || !float.IsFinite(y) || Math.Abs(x) > halfWidth || Math.Abs(y) > halfHeight)
            return false;

        // The 24 px ring is centered on (x,y), with the percentage and caption above it.
        if (Math.Abs(x) + 22 <= halfWidth && y - 15 >= -halfHeight && y + 48 <= halfHeight &&
            !Occupied(new Area(x - 22, y - 15, x + 22, y + 48))) return true;

        docked = true;
        for (int i = 0; i < 4; i++)
        {
            ringX = (i % 2 == 0 ? 1 : -1) * (halfWidth - 40);
            ringY = i < 2 ? -halfHeight + 22 : halfHeight - 52;
            if (!Occupied(new Area(ringX - 36, ringY - 15, ringX + 36, ringY + 48))) return true;
        }
        return false;
    }

    internal bool TryPlace(float x, float y, float halfWidth, float halfHeight, out float panelOffset)
    {
        panelOffset = 0;
        if (!float.IsFinite(x) || !float.IsFinite(y) || Math.Abs(y) + Height / 2 + Padding > halfHeight)
            return false;
        // Prefer the side away from the crosshair. Flip at the screen edge or beside another label.
        float direction = x < 0 ? -1 : 1;
        for (int attempt = 0; attempt < 2; attempt++, direction = -direction)
        {
            float offset = direction * (Gap + Width / 2);
            float left = Math.Min(x - 8, x + offset - Width / 2) - Padding;
            float right = Math.Max(x + 8, x + offset + Width / 2) + Padding;
            if (left < -halfWidth || right > halfWidth) continue;
            var bounds = new Area(left, y - Height / 2 - Padding, right, y + Height / 2 + Padding);
            if (Occupied(bounds)) continue;
            panelOffset = offset;
            _reserved.Add(bounds);
            return true;
        }
        return false;
    }
}
