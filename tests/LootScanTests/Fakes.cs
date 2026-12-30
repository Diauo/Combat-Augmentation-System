// Narrow stand-ins for IL2CPP properties. All discovery, filtering, scheduling and layout are production code.
using EFT.Interactive;
using EFT.InventoryLogic;
using UnityEngine;

namespace UnityEngine
{
    internal readonly record struct Vector3(float x, float y, float z)
    {
        public static Vector3 operator -(Vector3 a, Vector3 b) => new(a.x - b.x, a.y - b.y, a.z - b.z);
        public float sqrMagnitude => x * x + y * y + z * z;
        public float magnitude => MathF.Sqrt(sqrMagnitude);
    }
    internal static class Mathf
    {
        public static float Abs(float x) => Math.Abs(x);
        public static float Min(float a, float b) => Math.Min(a, b);
    }
    internal sealed class Transform
    {
        public Vector3 position { get; set; }
        public Vector3 InverseTransformPoint(Vector3 p) => p - position;
    }
    internal sealed class Camera { public Transform transform { get; } = new(); }
}

namespace EFT
{
    internal interface IPlayer { string? GroupId { get; } }
    internal sealed class Player : IPlayer
    {
        public string? GroupId { get; set; }
        public string? TeamId { get; set; }
        public Profile? Profile { get; set; }
        public Ai? AIData { get; set; }
    }
    internal record Profile(string Id);
    internal record Ai(Bot? BotOwner);
    internal sealed class Bot
    {
        public Group? BotsGroup { get; set; }
        public Memory? Memory { get; set; }
        public Follower? BotFollower { get; set; }
        public Follow? PlayerFollowData { get; set; }
    }
    internal record Group(bool Ally, bool Enemy)
    {
        public bool IsAlly(IPlayer _) => Ally;
        public bool IsEnemy(IPlayer _) => Enemy;
    }
    internal record Memory(Enemy GoalEnemy);
    internal record Enemy(IPlayer Person);
    internal record Follower(Leader BossToFollow);
    internal record Leader(IPlayer Target) { public IPlayer Player() => Target; }
    internal record Follow(IPlayer Target) { public bool IsFollower(IPlayer player) => player == Target; }
    internal static class Localization
    {
        public static Dictionary<string, string> Strings { get; } = new();
        public static string Localized(this string key) => Strings.GetValueOrDefault(key, key);
    }
    internal sealed class GameWorld
    {
        public LootCollection LootItems { get; } = new();
        public List<InteractableObject> LootList { get; } = new();
    }
    internal sealed class LootCollection : List<LootItem>
    {
        public int Reads { get; private set; }
        public LootItem GetByIndex(int index) { Reads++; return this[index]; }
    }
}

namespace VisitAPI.Client
{
    internal static class EscortRaid
    {
        public static bool IsEscortProfile(string id) => id == "companion";
    }
}

namespace EFT.UI
{
    internal sealed class ItemUiContext
    {
        public static ItemUiContext? Instance { get; set; }
        public Handbook Handbook { get; } = new();
    }
    internal sealed class Handbook { public Dictionary<string, Node> AllNodes { get; } = new(); }
    internal record Node(string Id, Data? Data = null, Node? Parent = null);
    internal record Data(string ParentId);
}

namespace EFT.InventoryLogic
{
    internal record ItemTemplate(string StringId, string _name, ItemTemplate? Parent = null,
        bool CanSellOnRagfair = true, bool Unlootable = false);
    internal class Item(ItemTemplate template, int count = 1)
    {
        public string Id { get; } = Guid.NewGuid().ToString();
        public ItemTemplate Template => template;
        public string StringTemplateId => template.StringId;
        public bool QuestItem { get; init; }
        public int StackObjectsCount { get; set; } = count;
        public string LocalizedShortName() => template._name;
    }
    internal sealed class Grid { public List<Item> Items { get; } = new(); }
    internal sealed class CompoundItem() : Item(new ItemTemplate("box", "Box"))
    {
        public Grid[] Grids { get; } = [new()];
    }
}

namespace EFT.Interactive
{
    internal class InteractableObject
    {
        private static int _next;
        public IntPtr Pointer { get; } = ++_next;
        public Transform transform { get; } = new() { position = new(0, 0, 10) };
        public InteractableObject gameObject => this;
        public bool activeInHierarchy { get; set; } = true;
    }
    internal class LootItem(Item item) : InteractableObject { public Item Item => item; }
    internal sealed class Corpse(Item item) : LootItem(item);
    internal sealed class LootableContainer : InteractableObject
    {
        public LootableContainer ItemOwner => this;
        public CompoundItem RootItem { get; } = new();
    }
}

namespace SPTushonka.Common.Http
{
    internal static class RequestHandler
    {
        public static readonly List<string> Calls = new();
        public static Task<string> PostJsonAsync(string path, string body)
        {
            Calls.Add(path + " " + body);
            return Task.FromResult("{\"err\":0,\"data\":{\"min\":1,\"avg\":2500,\"max\":9999}}");
        }
    }
}

namespace CombatAugmentationSystem.Client.Core
{
    internal static class Il2CppCompat
    {
        public static bool Same(object? a, object? b) => ReferenceEquals(a, b);
        public static T? TryCast<T>(object? obj) where T : class => obj as T;
        public static List<Item> Enumerate(List<Item> items) => items;
    }
    internal static class CameraResolver { public static Camera Resolve() => new(); }
    internal class Plugin
    {
        public static Plugin Log { get; } = new();
        public static void Dbg(string message) => throw new Exception(message);
        public void LogWarning(string message) => throw new Exception(message);
    }
    internal static class RzConfig
    {
        internal sealed class Entry<T>(T value) { public T Value = value; }
        public static readonly Entry<bool> LootEnabled = new(true), LootContainers = new(false);
        public static readonly Entry<float> LootRange = new(30), LootScanTime = new(0.4f), ScanOccludedTimePenalty = new(25);
        public static readonly Entry<float> ScanMarkDuration = new(15);
        public static readonly Entry<bool> ScanExcludeFriendlyAI = new(true);
        public static readonly Entry<string> LootInclude = new(""), LootExclude = new("");
        public static readonly Entry<int> LootMinValue = new(10000), LootMaxValue = new(0);
    }
}
