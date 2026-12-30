global using Vector3 = System.Numerics.Vector3;
using UnityEngine;

namespace UnityEngine
{
    public sealed class Rigidbody
    {
        public Collider[] Children = [];
        public T[] GetComponentsInChildren<T>() => Children.OfType<T>().ToArray();
    }

    public sealed class Collider
    {
        public bool enabled = true;
        public bool isTrigger;
        public Rigidbody? attachedRigidbody;
        public Transform transform = new();
        public Bounds bounds = new();
    }

    public sealed class Bounds { public Vector3 center; }
    public sealed class Transform
    {
        public float Offset, Scale = 1;
        public (float x, float y, float z) InverseTransformPoint(Vector3 p) => (p.X, p.Y, (p.Z - Offset) / Scale);
    }

    public static class Physics
    {
        public static readonly HashSet<(Collider, Collider)> Ignored = [];
        public static bool GetIgnoreCollision(Collider a, Collider b) => Ignored.Contains((a, b));
        public static void IgnoreCollision(Collider a, Collider b, bool ignore)
        {
            if (ignore) Ignored.Add((a, b));
            else Ignored.Remove((a, b));
        }
    }
}

namespace EFT
{
    public sealed class Player
    {
        public int RaidId;
        public bool IsYourPlayer;
        public Hands? HandsController;
    }
    public sealed record Hands(object Item);
    public sealed record IObserverToPlayerBridge(Player? iPlayer);
    public sealed class GameWorld
    {
        public IObserverToPlayerBridge? Self;
        public IObserverToPlayerBridge? GetEverExistedBridgeByRaidID(int id) => Self;
    }
    public sealed class Grenade
    {
        public int Id, PlayerRaidId, CollisionNumber;
        public bool _isDestroyed;
        public IObserverToPlayerBridge? Player;
        public Rigidbody? Rigidbody;
    }
}

namespace EFT.Ballistics
{
    public sealed class Shot
    {
        public int PlayerRaidId;
        public IObserverToPlayerBridge? Player;
        public object? Weapon;
    }
}

namespace CombatAugmentationSystem.Client.Core
{
    internal static class Il2CppCompat { public static bool Same(object? a, object? b) => ReferenceEquals(a, b); }
    internal static class Plugin { public static void Dbg(string message) { } }
}
