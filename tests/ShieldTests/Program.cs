using CombatAugmentationSystem.Client.Core;
using CombatAugmentationSystem.Client.Visuals;
using EFT;
using EFT.Ballistics;
using UnityEngine;

int checks = 0;
void Check(bool condition, string name)
{
    if (!condition) throw new InvalidOperationException(name);
    ++checks;
}

// Inspect the exact array bound to MeshCollider, not the independently lit visual mesh.
var (vertices, indices) = ShieldVisual.CollisionGeometry();
Check(vertices.Length == 12 && indices.Length == 42, "original wedge topology");
for (int i = 0; i < indices.Length; i += 3)
{
    var a = vertices[indices[i]];
    var b = vertices[indices[i + 1]];
    var c = vertices[indices[i + 2]];
    var normal = Vector3.Cross(b - a, c - a);
    Check(normal.Z > 0 && Vector3.Dot(normal, a) > 0, $"face {i / 3} must face away from player");
}
Check(Math.Abs(vertices.Max(p => p.Z) + 0.48f - 1.2888f) < 0.0001f, "front clearance unchanged");

// One-sided segment query through the real wedge, in local coordinates.
bool Hits(Vector3 origin, Vector3 end)
{
    var direction = end - origin;
    for (int i = 0; i < indices.Length; i += 3)
    {
        var a = vertices[indices[i]];
        var ab = vertices[indices[i + 1]] - a;
        var ac = vertices[indices[i + 2]] - a;
        var h = Vector3.Cross(direction, ac);
        float det = Vector3.Dot(ab, h);
        if (det <= 1e-6f) continue;
        var from = origin - a;
        var q = Vector3.Cross(from, ab);
        float u = Vector3.Dot(from, h), v = Vector3.Dot(direction, q), t = Vector3.Dot(ac, q);
        if (u >= 0 && v >= 0 && u + v <= det && t >= 0 && t <= det) return true;
    }
    return false;
}
foreach (float scale in new[] { 0.6f, 1f, 2.2f })
foreach (float offset in new[] { 0f, 0.48f, 1.2f })
{
    var eye = new Vector3(0, 0, -offset);
    var target = new Vector3(0.015f, -0.032f, 20);
    foreach (float startZ in new[] { 0.2f, 0.45f, 0.75f, 1.1f })
        Check(!Hits((eye + new Vector3(0.02f, -0.06f, startZ)) / scale, target / scale), "outgoing muzzle ray");
    Check(Hits(target / scale, eye / scale), "front stops incoming ray");
    Check(!Hits(eye / scale, (eye + new Vector3(0.19f, -0.32f, 0.43f)) / scale), "throwing hand path");
}
Check(!Hits(new Vector3(1.2f, 0, 2), new Vector3(1.2f, 0, -1)), "outside wing remains open");

var world = new GameWorld();
var self = new Player { RaidId = 7, IsYourPlayer = true };
var enemy = new Player { RaidId = 9 };
bool Owned(Shot shot) => ShieldOwner.OwnsShot(world, self, shot);
Check(Owned(new Shot { PlayerRaidId = 7 }), "local shot");
Check(!Owned(new Shot { PlayerRaidId = 9 }), "remote shot");
Check(!Owned(new Shot()), "absent identity is not local");
var bridge = new IObserverToPlayerBridge(null);
Check(!Owned(new Shot { Player = bridge }), "no bridge yet");
world.Self = bridge;
Check(Owned(new Shot { Player = bridge }), "bridge became available after spawn");
world.Self = null;
Check(!Owned(new Shot { Player = bridge }), "no stale cached bridge");
Check(Owned(new Shot { Player = new(self) }), "direct local player link");
var held = new object();
self.HandsController = new Hands(held);
Check(Owned(new Shot { Weapon = held }), "missing shooter, exact weapon instance");
Check(!Owned(new Shot { Weapon = new object() }), "different instance of same weapon type");
Check(!Owned(new Shot { Weapon = held, PlayerRaidId = 9 }), "never override identified foreign shot");
Check(!Owned(new Shot { Weapon = held, Player = new(enemy) }), "foreign player link");
self.RaidId = 0;
Check(!Owned(new Shot()), "two zero IDs");
self.RaidId = -35;
Check(Owned(new Shot { PlayerRaidId = -35 }), "signed ID");
self.RaidId = 7;

var passes = new ShieldThrows();
var shield = new Collider { transform = new Transform { Offset = 0.48f, Scale = 1.5f } };
var body = new Rigidbody();
var capsule = new Collider { attachedRigidbody = body };
var secondary = new Collider { attachedRigidbody = body };
var preexisting = new Collider { attachedRigidbody = body };
body.Children = [capsule, secondary, preexisting, new Collider { attachedRigidbody = body, isTrigger = true },
    new Collider { attachedRigidbody = body, enabled = false }, new Collider { attachedRigidbody = new Rigidbody() }];
Physics.IgnoreCollision(preexisting, shield, true);
var grenade = new Grenade { PlayerRaidId = 7, Rigidbody = body };
void Spawn(bool planted = false) => passes.OnInit(world, self, shield, grenade, planted, 4f);
void Restored(string reason) => Check(Physics.Ignored.SetEquals([(preexisting, shield)]), reason);
Spawn(true);
Restored("planted grenade");
passes.OnInit(world, self, null, grenade, false, 4f);
Restored("shield absent");
grenade.PlayerRaidId = 0;
Spawn();
Restored("unidentified grenade");
grenade.Player = new(self);
Spawn();
Check(Physics.Ignored.SetEquals([(capsule, shield), (secondary, shield), (preexisting, shield)]), "only owner rigidbody contacts");
grenade.Player = null;
grenade.PlayerRaidId = 9;
Spawn();
Restored("pool reused by non-owner");
grenade.PlayerRaidId = 7;
Spawn();
capsule.bounds.center = secondary.bounds.center = new(0, 0, 1.69f);
passes.Tick(4.1f);
Check(Physics.GetIgnoreCollision(capsule, shield), "inside scaled wedge");
capsule.bounds.center = secondary.bounds.center = new(0, 0, 2f);
passes.Tick(4.2f);
Restored("beyond scaled wedge");
capsule.bounds.center = secondary.bounds.center = Vector3.Zero;
Spawn();
grenade.CollisionNumber = 1;
passes.Tick(4.1f);
Restored("bounced back");
grenade.CollisionNumber = 0;
Spawn();
passes.Tick(5.1f);
Restored("timeout");
Spawn();
grenade._isDestroyed = true;
passes.Tick(4.1f);
Restored("despawn");
grenade._isDestroyed = false;
Spawn();
var otherBody = new Rigidbody();
var otherCollider = new Collider { attachedRigidbody = otherBody };
otherBody.Children = [otherCollider];
var other = new Grenade { PlayerRaidId = 7, Rigidbody = otherBody };
passes.OnInit(world, self, shield, other, false, 4.3f);
passes.Tick(5.1f);
Check(Physics.Ignored.SetEquals([(preexisting, shield), (otherCollider, shield)]), "independent grenades");
passes.Clear();
passes.Clear();
Restored("shield off / raid cleanup");
Console.WriteLine($"PASS: {checks} shield checks");
