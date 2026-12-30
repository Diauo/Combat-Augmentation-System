using CombatAugmentationSystem.Client.Core;
using CombatAugmentationSystem.Client.Visuals;
using EFT;
using EFT.Interactive;
using EFT.InventoryLogic;
using EFT.UI;
using SPTushonka.Common.Http;

int checks = 0;
void Check(bool ok, string scenario)
{
    if (!ok) throw new InvalidOperationException(scenario);
    checks++;
}

var rules = new LootRules(" key， ELECTRONICS ; exact ", "keycard, banned");
Check(rules.Matches("x", ["MechanicalKey", "Key"]), "parent matches");
Check(!rules.Matches("x", ["Keycard", "Key"]), "excluded child");
Check(!rules.Matches("banned", ["Electronics"]), "excluded template");
Check(rules.Matches("exact", []), "template matches without a type");
Check(!rules.Matches("x", ["Meds"]), "unlisted type");
Check(new LootRules("", "").Matches("x", []), "empty include allows all");
Check(LootRules.TryValue(2500, 4, 10000, 10000, out var total) && total == 10000, "inclusive stack bounds");
Check(LootRules.TryValue(1.5, 3, 0, 0, out total) && total == 5, "round only after multiplying");
Check(LootRules.TryValue(100000, 50000, 0, 0, out total) && total == 5000000000L, "no int overflow");
foreach (var unit in new[] { 0, -1, double.NaN, double.PositiveInfinity, double.MaxValue })
    Check(!LootRules.TryValue(unit, 3, 0, 0, out _), "invalid price");
Check(!LootRules.TryValue(1000, 0, 0, 0, out _), "empty stack");
Check(!LootRules.TryValue(1, 1, 2, 1, out _), "inverted bounds do not broaden the search");

var replies = new List<TaskCompletionSource<string>>();
int warnings = 0;
var prices = new FleaPriceCache((_, _) => { replies.Add(new()); return replies[^1].Task; }, _ => warnings++);
Check(!prices.TryGet("a", 0, out _) && replies.Count == 1, "no blocking on first request");
Check(!prices.TryGet("b", 0.1f, out _) && replies.Count == 1, "rate limit");
Check(!prices.TryGet("a", 0.5f, out _) && replies.Count == 1, "deduplicate pending");
prices.TryGet("b", 0.5f, out _);
prices.TryGet("c", 1, out _);
Check(replies.Count == 2, "in-flight cap");
replies[1].SetResult("{\"avg\":-1}");
replies[0].SetResult("{\"err\":0,\"data\":{\"avg\":13000}}");
prices.Poll(2);
Check(prices.TryGet("a", 59, out var value) && value == 13000, "cache valid quote");
Check(!prices.TryGet("b", 59, out _) && replies.Count == 2, "negative quote is hidden and cached");
Check(!prices.TryGet("a", 60, out _) && replies.Count == 3, "expired price not displayed");
replies[2].SetResult("{\"err\":212,\"data\":{\"avg\":70000}}");
prices.Poll(61);
Check(!prices.TryGet("a", 62, out _) && warnings == 1, "reject server error despite avg");
Check(!prices.TryGet("c", 63, out _) && replies.Count == 3, "back off on outage");
prices.TryGet("a", 77, out _);
replies[3].SetResult("{\"avg\":25000}");
prices.Poll(78);
Check(prices.TryGet("a", 78, out value) && value == 25000, "recover with updated quote");
prices.TryGet("c", 79, out _);
replies[4].SetException(new IOException());
prices.Poll(80);
Check(!prices.TryGet("c", 81, out _) && warnings == 1, "failed transport, no log spam");

Check(LootRules.Tier(29999, 30000, 80000, 200000) == 1, "base tint");
Check(LootRules.Tier(30000, 30000, 80000, 200000) == 2, "inclusive second tint");
Check(LootRules.Tier(80000, 30000, 80000, 200000) == 3, "inclusive third tint");
Check(LootRules.Tier(200000, 30000, 80000, 200000) == 4, "inclusive fourth tint");
Check(LootRules.Tier(50000, 80000, 200000, 50000) == 2, "reordered live thresholds");

var lane = new LootScanLane();
void Step(float elapsed, float slowdown = 1) => lane.Step(0, 0, 0.4f, elapsed, slowdown, 15);
var low = new LootKey(1, "low");
var high = new LootKey(2, "high");
var near = new LootKey(3, "near");
lane.Samples.Add(new(low, 10000, 1, 1));
Step(5f);
Check(lane.Active == low && lane.Completed.Count == 0, "no time credited before selection");
lane.Samples.Add(new(high, 8000, 10, 28));
Step(0.2f);
Check(lane.Active == high && lane.Completed.Count == 0, "new higher stack preempts; no early mark");
Step(0.4f, 1.25f);
Check(lane.Active == high && lane.Completed.Count == 0, "occlusion extends scan time");
Step(0.1f, 1.25f);
Check(lane.Completed.Single().Key == high && lane.Active == low, "expensive first, even with cover");
Step(0.2f);
Check(lane.Completed.Count == 2 && lane.Active == null, "resume saved lower priority progress");
lane.Samples.Add(new(near, 80000, 1, 4));
Step(20);
Check(lane.Active == near && lane.Completed.Count == 2, "do not mark late arrivals during idle");
Step(0.4f);
Check(lane.Completed[0].Key == near, "distance breaks value ties");
lane.Samples[0] = lane.Samples[0] with { InBox = false };
Step(10, 1.25f);
Check(lane.Completed.Count == 3 && lane.NextExpiry == 5, "cover does not prolong off-frame marks");
lane.Samples[1] = lane.Samples[1] with { InBox = false };
Step(5);
Check(lane.Completed.Count == 2 && lane.MarkedItemId(low.Source) == null && lane.NextExpiry == 10,
    "the first off-frame stack expires independently");
lane.Samples[0] = lane.Samples[0] with { InBox = true };
Step(0.15f);
Check(lane.Active == low && lane.Remaining == 0.4f, "expired stack requires a fresh scan");
lane.Samples[0] = lane.Samples[0] with { InBox = false };
Step(0.5f);
Check(lane.Active == null && lane.Completed.Count == 2, "unfinished work cannot finish outside the frame");
lane.Samples.Clear();
Step(0);
lane.Samples.Add(new(near, 80000, 1, 4));
Step(0.4f);
Check(lane.Completed.Count == 0, "a stack removed from the world loses its mark");

var world = new GameWorld();
int mainThread = Environment.CurrentManagedThreadId;
int rays = 0;
bool covered = false;
var scanner = new LootScanner((_, _) =>
{
    if (Environment.CurrentManagedThreadId != mainThread) throw new Exception("off-thread raycast");
    rays++;
    return covered;
});
float now = 0;
void Tick(float delta)
{
    now += delta;
    scanner.Tick(world, now, delta, 0.5f, 0.3f);
    // Only the test clock waits for a job. The plugin instead polls on subsequent frames.
    if (scanner.Pending is { } job)
    {
        if (!job.Wait(3000)) throw new TimeoutException("loot worker");
        scanner.Tick(world, now, 0, 0.5f, 0.3f);
    }
}
var ammo = new ItemTemplate("round", "AP", new ItemTemplate("ammoId", "Ammo"));
var loose = new LootItem(new Item(ammo, 4));
world.LootItems.AddRange([new Corpse(new Item(ammo, 10)), new LootItem(new Item(ammo, 10) { QuestItem = true }),
    new LootItem(new Item(ammo with { CanSellOnRagfair = false, StringId = "restricted" }, 10)),
    new LootItem(new Item(ammo, 10)) { transform = { position = new(0, 0, -5) } },
    new LootItem(new Item(ammo, 10)) { transform = { position = new(8, 0, 10) } }, loose]);
var box = new LootableContainer();
box.RootItem.Grids[0].Items.AddRange([new Item(ammo, 5), new Item(ammo, 9)]);
world.LootList.Add(box);
Tick(0);
Check(RequestHandler.Calls.Single() == "/client/ragfair/itemMarketPrice {\"templateId\":\"round\"}", "SPT price contract");
Check(scanner.Progress == null, "no fictitious progress while awaiting a quote");
Tick(0.15f);
Check(scanner.Marks.Count == 0 && rays == 1, "quote starts independent scan, no immediate label");
Check(scanner.Progress is { Ratio: 0, Occluded: false } start && start.Position == loose.transform.position,
    "ring starts on the selected stack");
Tick(0.04f);
Check(scanner.Progress is { Ratio: > 0.099f and < 0.101f }, "smooth HUD between 120 ms samples");
now += 0.16f;
scanner.Tick(world, now, 0.16f, 0.5f, 0.3f);
Check(scanner.Progress is { Ratio: > 0.499f and < 0.501f }, "no rewind during worker handoff");
Check(scanner.Pending?.Wait(3000) == true, "sample job finished");
Tick(0);
Check(scanner.Progress is { Ratio: > 0.499f and < 0.501f }, "no double counting when the sample arrives");
Tick(0.19f);
Check(scanner.Marks.Count == 0, "no visible mark before the 0.4 second timer");
Tick(0.01f);
Check(scanner.Progress == null, "completed label replaces the progress ring");
Check(scanner.Marks.Single() is { Name: "AP", Count: 4, Value: 10000, InContainer: false }, "eligible loose stack only");
int scans = rays;
Tick(0.15f);
Check(scanner.Marks.Count == 1 && rays == scans, "completed stacks do not consume rays");
RzConfig.LootContainers.Value = true;
covered = true;
Tick(0.4f);
Tick(0.4f);
Check(scanner.Progress is { Occluded: true, Ratio: > 0.799f and < 0.801f }, "cover status and slowed ring match the timer");
Check(scanner.Marks.Single().Value == 10000, "covered box not complete after clear interval");
Tick(0.10f);
Check(scanner.Marks.Count == 2 && scanner.Marks[0] is { Value: 22500, InContainer: true }, "best stack per box, highest first");
covered = false;
RzConfig.LootMaxValue.Value = 12500;
Tick(0.15f);
Check(scanner.Marks.Single().Value == 10000, "replacement stack in a box must be rescanned");
Check(scanner.Progress is { Ratio: 0, Occluded: false }, "replacement cannot inherit a full ring");
Tick(0.4f);
Check(scanner.Marks[0].Value == 12500, "filter before picking best stack");
RzConfig.LootExclude.Value = "ammoId";
Tick(0.15f);
Check(scanner.Marks.Count == 0, "live exclusion by parent ID");
RzConfig.LootExclude.Value = "";
RzConfig.LootInclude.Value = "AMMO";
box.RootItem.Grids[0].Items.Clear();
Tick(0.15f);
Tick(0.4f);
Check(scanner.Marks.Single().Value == 10000 && RequestHandler.Calls.Count == 1, "reread containers, reuse quote across objects");
loose.Item.StackObjectsCount = 3;
Tick(0.15f);
Check(scanner.Marks.Count == 0, "partial pickup drops below floor");
loose.Item.StackObjectsCount = 4;
RzConfig.LootRange.Value = 9;
Tick(0.15f);
Tick(0.5f);
Check(scanner.Marks.Count == 0, "independent range cap");
RzConfig.LootRange.Value = 80;
loose.transform.position = new(0, 0, 70);
RzConfig.LootScanTime.Value = 0.2f;
RzConfig.ScanOccludedTimePenalty.Value = 0;
covered = true;
scans = rays;
Tick(0.4f);
Check(scanner.Progress is { Occluded: true } && rays == scans + 1, "report cover even when time penalty is zero");
Tick(0.2f);
Check(scanner.Marks.Count == 1 && scanner.Progress == null, "beyond human range, custom time and zero penalty");
RzConfig.LootEnabled.Value = false;
Tick(0.01f);
Check(scanner.Marks.Count == 0, "disable immediately");
RzConfig.LootEnabled.Value = true;
world.LootItems.Clear();
world.LootItems.AddRange(Enumerable.Repeat(loose, 150));
int reads = world.LootItems.Reads;
Tick(0.15f);
Check(world.LootItems.Reads - reads == 64, "slice world discovery");
Tick(0.15f);
Tick(0.15f);
Tick(0.2f);
Check(scanner.Marks.Count == 1, "deduplicate repeated world pointers");
scanner.Tick(world, now + 0.15f, 0.15f, 0.5f, 0.3f);
var abandoned = scanner.Pending;
scanner.Clear();
Check(abandoned != null && abandoned.Wait(3000) && scanner.Marks.Count == 0 && scanner.Progress == null, "late result cannot resurrect a mark");
Tick(0.5f);
Check(scanner.Marks.Count == 0, "new scan starts empty");

// The live ring must follow the worker's actual selection, including preemption and resuming.
scanner.Clear();
world.LootItems.Clear();
RzConfig.LootMaxValue.Value = 0;
RzConfig.LootScanTime.Value = 0.4f;
covered = false;
var priority = new LootItem(new Item(ammo, 12)) { transform = { position = new(6, 0, 10) } };
world.LootItems.AddRange([loose, priority]);
Tick(0.4f);
priority.transform.position = new(3, 0, 10);
Tick(0.2f);
Check(scanner.Progress is { Ratio: 0 } first && first.Position == priority.transform.position, "preempted ring follows the new target");
Tick(0.4f);
Check(scanner.Progress is { Ratio: > 0.499f and < 0.501f } resumed && resumed.Position == loose.transform.position,
    "ring returns to saved progress on the earlier stack");
loose.transform.position = new(0, 0, -10);
Tick(0.15f);
Check(scanner.Progress == null && scanner.Marks.Count == 1, "leaving the frame clears only the in-progress ring");
loose.transform.position = new(0, 0, 10);
Tick(0.5f);
Check(scanner.Progress is { Ratio: 0 }, "returning to the frame starts a new ring");
RzConfig.LootEnabled.Value = false;
Tick(0.01f);
Check(scanner.Progress == null && scanner.Marks.Count == 0, "disable clears the active ring and labels together");

// No other item inside the frame. Retain only the completed stack while the player looks away.
RzConfig.LootEnabled.Value = true;
RzConfig.ScanMarkDuration.Value = 2;
world.LootItems.Clear();
world.LootItems.Add(loose);
Tick(0.2f);
Tick(0.4f);
Check(scanner.Marks.Count == 1, "loose item imaged before looking away");
scans = rays;
loose.transform.position = new(8, 0, 10);
Tick(0.5f);
Check(scanner.Marks.Single().Position == loose.transform.position && scanner.Marks[0].Distance > 12,
    "an off-frame mark tracks world position and distance");
loose.transform.position = new(0, 0, -10);
Tick(0.5f);
Check(scanner.Marks.Count == 1 && scanner.Progress == null, "turning away retains the mark without a ring");
loose.transform.position = new(0, 0, 10);
Tick(0.2f);
Tick(4);
Check(scanner.Marks.Count == 1 && scanner.Progress == null && rays == scans,
    "returning pauses the countdown and needs no raycast or scan");
loose.transform.position = new(0, 4, 10);
Tick(0.95f);
Check(scanner.Marks.Count == 1, "one second remained after the first two departures");
Tick(0.05f);
Check(scanner.Marks.Count == 0 && scanner.Progress == null, "expire without waiting another full refresh");
Tick(0.5f);
Check(rays == scans && scanner.Progress == null, "no reacquisition outside the frame");
loose.transform.position = new(0, 0, 10);
Tick(0.2f);
Check(scanner.Progress is { Ratio: 0 } && scanner.Marks.Count == 0, "reacquire only after expiry");
Tick(0.4f);
scans = rays;
Tick(61);
Check(scanner.Marks.Count == 0 && scanner.Progress == null, "expired quote hides the price");
Tick(0.15f);
Check(scanner.Marks.Count == 1 && rays == scans, "valid refreshed quote restores a known stack without a rescan");
loose.transform.position = new(8, 0, 10);
Tick(0.2f);
loose.activeInHierarchy = false;
Tick(0.2f);
Check(scanner.Marks.Count == 0, "despawned loot does not leave a ghost mark");

var contents = box.RootItem.Grids[0].Items;
contents.Add(new Item(ammo, 8));
Tick(0.4f);
Tick(0.4f);
Check(scanner.Marks.Single() is { InContainer: true, Value: 20000 }, "box scanned");
box.transform.position = new(6, 0, 10);
contents[0].StackObjectsCount = 7;
Tick(0.2f);
Check(scanner.Marks.Single() is { InContainer: true, Count: 7, Value: 17500 }, "off-frame box updates its known stack");
int requests = RequestHandler.Calls.Count;
contents.Clear();
contents.Add(new Item(ammo, 8));
contents.Add(new Item(ammo with { StringId = "unseen" }, 10));
Tick(0.2f);
Check(scanner.Marks.Count == 0 && scanner.Progress == null && RequestHandler.Calls.Count == requests,
    "a replacement in the same box cannot inherit the mark or trigger an off-frame quote");
contents.RemoveAt(1);
box.transform.position = new(0, 0, 10);
Tick(0.2f);
Check(scanner.Progress is { Ratio: 0 }, "a replacement with the same template needs a new scan");
Tick(0.4f);
box.transform.position = new(6, 0, 10);
Tick(0.2f);
RzConfig.LootExclude.Value = "ammoId";
Tick(0.2f);
Check(scanner.Marks.Count == 0, "live exclusion also removes retained marks");

var categories = new LootCategory();
Check(categories.Resolve("gpu", "ch") == "", "handbook unavailable during load");
ItemUiContext.Instance = new();
var nodes = ItemUiContext.Instance.Handbook.AllNodes;
nodes["gpu"] = new Node("gpu", new Data("category-id"), new Node("other"));
Localization.Strings["category-id"] = "电子产品";
Check(LootCategory.Title(categories.Resolve("gpu", "ch"), "显卡", 2) == "电子产品  |  显卡 x2", "direct localized handbook parent");
Localization.Strings["category-id"] = "Electronics";
Check(categories.Resolve("gpu", "en") == "Electronics", "invalidate translated labels on language change");
nodes["custom"] = new Node("custom", Parent: new Node("untranslated"));
Check(LootCategory.Title(categories.Resolve("custom", "en"), "ModKit", 1) == "ModKit", "no placeholder or internal ID");

var self = new Player();
var other = new Player();
bool Friendly() => FriendlyTargets.IsFriendly(self, other);
Check(!Friendly(), "empty IDs do not match");
self.TeamId = other.TeamId = "0";
Check(!Friendly(), "unassigned team does not match");
other.GroupId = "Fika";
Check(Friendly(), "Fika peer while local profile is initializing");
other.GroupId = self.GroupId = "squad-7";
Check(Friendly(), "game group member");
other.GroupId = "other-squad";
Check(!Friendly(), "different squad");
other.Profile = new Profile("companion");
Check(Friendly(), "optional VisitAPI escort without local AI");
other.Profile = null;
var bot = new Bot { BotsGroup = new Group(false, false) };
other.AIData = new Ai(bot);
Check(!Friendly(), "neutral is not confirmed friendly");
bot.BotsGroup = new Group(true, false);
Check(Friendly(), "explicit ally");
bot.Memory = new Memory(new Enemy(self));
Check(!Friendly(), "actively targeting player overrides stale ally");
bot.Memory = null;
bot.BotsGroup = null;
bot.BotFollower = new Follower(new Leader(self));
Check(Friendly(), "native follower");
bot.BotFollower = new Follower(new Leader(new Player()));
Check(!Friendly(), "enemy boss follower is not our teammate");
bot.PlayerFollowData = new Follow(self);
Check(Friendly(), "direct follow order");
bot.BotsGroup = new Group(false, true);
Check(!Friendly(), "hostility overrides stale order");
RzConfig.ScanExcludeFriendlyAI.Value = false;
bot.BotsGroup = new Group(true, false);
Check(!Friendly(), "optional ally detection disabled");
other.GroupId = "Fika";
Check(Friendly(), "squad exclusion independent of AI setting");

var layout = new LootLayout();
Check(layout.TryProgress(80, 30, 400, 220, out var rx, out var ry, out var docked) &&
      !docked && rx == 80 && ry == 30, "ring centered on the current item");
Check(!layout.TryProgress(401, 0, 400, 220, out _, out _, out _), "off-frame ring is hidden, not docked");
layout.ReserveTarget(0, 100, 0, -100);
Check(layout.TryProgress(0, 0, 400, 220, out rx, out ry, out docked) && docked && rx > 300 && ry < 0,
    "human overlap docks progress without removing the human marker");
Check(!layout.TryPlace(0, 105, 960, 540, out _), "never cover chevron");
Check(!layout.TryPlace(10, -50, 960, 540, out _), "never cover silhouette");
Check(layout.TryPlace(100, 10, 960, 540, out float offset) && offset > 0, "label on free side");
Check(layout.TryProgress(150, 10, 400, 220, out _, out _, out docked) && docked, "progress avoids completed labels");
Check(!layout.TryPlace(100, 10, 960, 540, out _), "suppress colliding items");
Check(layout.TryPlace(925, 10, 960, 540, out offset) && offset < 0, "flip at edge");
Check(layout.TryPlace(630, 310, 960, 540, out _), "completed marks fit outside the 400 by 220 half-frame");
Check(!layout.TryPlace(965, 0, 960, 540, out _), "never clamp an off-screen item onto the screen");
layout.Clear();
Check(layout.TryPlace(0, 105, 960, 540, out _), "release reservations next frame");
Console.WriteLine($"Loot scan: {checks} checks passed.");
