using CombatAugmentationSystem.Client.Visuals;

var bar = new SkillBarVisibility();
var options = new SkillBarOptions(true, new(true, true, true, true, true, true), true, 3f, true);
var state = new SkillBarState();
bool subtitles = false;
int checks = 0;

void Expect(float now, bool expected, string scenario)
{
    bool visible = bar.ShouldShow(now, state, options, () => subtitles);
    if (visible != expected)
        throw new InvalidOperationException($"{scenario} at {now}s: expected visible={expected}");
    checks++;
}

Expect(0, true, "spawn");
Expect(3, false, "idle");
state = state with { MarkedCount = 0 };
Expect(4, true, "scanner on");
Expect(7, false, "steady scan");
state = state with { MarkedCount = 1 };
Expect(9, true, "new mark");
state = state with { ShieldLeft = 150, ShieldMax = 150 };
Expect(11, true, "shield on");
Expect(14, false, "steady shield");
state = state with { ShieldLeft = 120 };
Expect(15, true, "impact");
Expect(17.99f, true, "impact grace");
Expect(18, false, "no more hits");

state = state with { Cooling = true };
Expect(19, true, "cooldown starts");
Expect(50, true, "any cooldown");
subtitles = true;
Expect(51, false, "dialogue during cooldown");
state = state with { KeyHeld = true };
Expect(52, true, "key overrides subtitles");
state = state with { KeyHeld = false };
Expect(53, false, "key released during dialogue");
subtitles = false;
Expect(54, true, "resume cooldown");
state = state with { Cooling = false };
Expect(60, true, "last cooldown ends after a long frame");
Expect(62.99f, true, "full grace after cooldown");
Expect(63, false, "cooldown grace expires");

state = state with { KeyHeld = true };
Expect(70, true, "wake on key");
Expect(80, true, "hold past timeout");
state = state with { KeyHeld = false, Selected = 1 };
Expect(81, true, "wheel closes");
subtitles = true;
Expect(82, false, "dialogue starts");
subtitles = false;
Expect(87, false, "no flash after long dialogue");

options = options with { AutoHide = false };
Expect(90, true, "always visible");
subtitles = true;
Expect(100, false, "subtitle option is independent");
options = options with { HideForSubtitles = false, AutoHide = true, Delay = 1.5f };
Expect(101, true, "settings wake the bar");
Expect(102.5f, false, "custom delay");
state = state with { KeyHeld = true };
options = options with { Enabled = false };
Expect(103, false, "master switch");
options = options with { Enabled = true, Layout = default };
Expect(104, false, "no elements");
options = options with { Layout = default(SkillBarLayout) with { Header = true } };
Expect(105, true, "header only");

Console.WriteLine($"PASS: {checks} skill bar checks");
