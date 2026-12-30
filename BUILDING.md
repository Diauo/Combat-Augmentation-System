# Building

This repository contains the client-side source of **Combat Augmentation System (Tushonka-800)** for **SPT 5.0** (BepInEx 6 + IL2CPP + Unity 6).

## Prerequisites

- .NET 10 SDK (`net10.0`)
- An SPT 5.0 client installation (default path: `E:\Games\SPT_EFT_5.0`; override via `-p:SptDir=<path>`)

## Reference assemblies

The project references assemblies directly from your SPT 5.0 installation (`Private=false`, never bundled into output):

- `$(SptDir)\BepInEx\core\` (`0Harmony.dll`, `BepInEx.Core.dll`, `BepInEx.Unity.Common.dll`, `BepInEx.Unity.IL2CPP.dll`, `Il2CppInterop.Common.dll`, `Il2CppInterop.Runtime.dll`)
- `$(SptDir)\BepInEx\plugins\sptushonka\` (`SPTushonka.Common.dll`, `SPTushonka.Core.dll`, `SPTushonka.Reflection.dll`)
- `$(SptDir)\BepInEx\interop\` (`Assembly-CSharp.dll`, `BSG.GameSettings.dll`, `Comfort.dll`, `CoreServices.dll`, `DissonanceVoip.dll`, `NetworkPackets.dll`, `PlayerEnums.dll`, `Il2Cppmscorlib.dll`, `Il2CppSystem.dll`, `Il2CppSystem.Core.dll`, `Sirenix.*`, `Unity.TextMeshPro.dll`, `UnityEngine.*`)

## Build

```cmd
dotnet build CombatAugmentationSystem.Client.csproj -c Release
```

Or specify a custom SPT 5.0 directory:

```cmd
dotnet build CombatAugmentationSystem.Client.csproj -c Release -p:SptDir="D:\Games\SPT_5.0"
```

Output: `bin/Release/net10.0/CombatAugmentationSystem.dll`

## Install

Copy `CombatAugmentationSystem.dll` to `BepInEx/plugins/CombatAugmentationSystem/` inside your SPT 5.0 installation.

## Skill bar tests

Run `dotnet run --project tests/SkillBarTests -c Release` with the .NET 10 SDK. This exercises the production visibility rules with a simulated clock, including idle timeouts, cooldowns, subtitles, key holds and live configuration changes. These tests run without SPT. In a raid, check that a visible subtitle clears the bar during cooldown, that holding the skill key temporarily restores it and that the remaining cards center when toggled in F12.

## Loot scanner tests

Run `dotnet run --project tests/LootScanTests -c Release`. This exercises the production loot worker, game-thread adapter, filters, price cache, handbook labels, placement rules and ally checks with simulated EFT/VisitAPI objects and transport. It needs neither a game installation nor network access. The client build checks the real SPT interop signatures separately. Only the test clock waits for the worker: Unity polls a single job and retains ownership of world discovery, physics and UI. Stopping a scan detaches its job and discards the lane.

In an SPT 5.0 test raid:

1. Set the minimum stack value to zero. Aim at a tradeable loose item, compare its tag with the server flea average times quantity, and pick it up. Check that the tag clears. Enable containers and check that only the most valuable matching direct stack is shown per box.
2. Frame two differently priced stacks and a hostile. Test both one and multiple human slots. With warm prices, the more expensive stack should get a violet progress ring and percentage first, then a diamond and price. Check that the ring moves to the next stack, docks in a free corner on overlap, and clears on shutdown. Change Scan Progress Color while scanning. Verify the human count, progress colors, chevron and striped silhouette remain unchanged.
3. Compare open and obstructed items with warm quotes. Set the penalty to 100% and confirm a covered scan takes twice as long. Shrink the human distance cap below the loot range and check independent detection. Change colors, thresholds and opacity on an already visible tag. Compare the localized category with the item's parent in the flea browser.
4. Check Fika teammates, a VisitAPI escort, an ordinary hostile and a friendly AI on host and guest. Check that joining the squad removes an existing mark. Test without either optional mod as well.
5. Change include/exclude types, min/max, range, label cap and the loot switch via F12. Look away, stop the scanner, then start another raid. Check that old labels never return. Test a server without a valid quote: no invented price, no interruption to enemy detection.
6. Set Mark Duration to 5 seconds. Finish scanning a stack, then pan until it is outside the frame but still on screen. Check that the label follows the stack. After 2 seconds, bring it back into the frame for 6 seconds. Pan away again and check that the tag expires after the remaining 3 seconds. Repeat with a container and pick up its marked stack to verify that a replacement earns a fresh scan.

## Shield tests

Run `dotnet run --project tests/ShieldTests -c Release`. The test uses the production mesh indices, shot identification and grenade contact code with simulated game objects. It does not run PhysX.

In a raid, activate the shield and throw overhand and underhand into open space, then toward a solid wall. Check normal release, wall contact and rebound with the standard throw and, if installed, Better Throwables. Confirm a hostile grenade is not granted the outgoing exemption. Repeat after visiting the hideout, after toggling the shield and with different shield scales.

For the reported MP5/MPX difference, use the same 9×19 cartridge and target. Compare short and extended muzzle setups, hip fire and ADS, shield off/on. Confirm impacts on the target and no shield durability loss on the owner's shots. Verify incoming frontal shots still drain durability. Enable Debug Logging to capture `shield shot owner=` with weapon/ammo IDs if a shot reaches the shield filter. A clean outgoing ray can skip the collider entirely, so no log is expected for every shot.

## Scanner render test

For a world-transition regression check, enter the hideout, leave it and join a Fika raid without restarting. Check for `[CAS] RaidManager released` followed by a fresh `RaidManager attached` for the map. Scan one visible and one partly covered enemy. After the first `marked` message, expect `scan overlay on` for the FPS camera and a contour with hatching only behind cover. Check the optic, then repeat in a second raid. The standalone probe below does not exercise this lifecycle.

The optional test plugin compiles the same `Visuals/ScanPass.cs` and `Visuals/ScanProjection.cs` as the client. It runs inside the SPT Unity player with a graphics device. The release DLL excludes the test plugin.

1. Build with `dotnet build tests/ScanRenderProbe/ScanRenderProbe.csproj -c Release`. Use the same `SptDir` override as the client if needed.
2. Copy only `tests/ScanRenderProbe/bin/Release/net10.0/ScanRenderProbe.dll` to the BepInEx plugins directory in a separate SPT test installation.
3. From that installation run `EscapeFromTarkov.exe -batchmode -force-d3d11 -casScanProbe -logFile scan-player.log`. The probe requires both the batch and probe flags. It renders a test scene and exits without joining a raid.
4. Check `ScanProbe/result.txt` for `PASS`. The test compares visible pixels with the unmodified scene, checks grey and white coverage behind walls, requires all three contour colours in forward and deferred rendering and checks that clearing the marks restores the original frame. Inspect `optic.png` and `msaa.png` for the additional square camera and 4× MSAA captures.

The probe also measures outlines at 9, 15 and 40 metres in a single frame at 1505×847. It checks the gap below the full-size chevron, changes the field of view from 90° to 25°, and tests the 1 px and 5 px settings. The measurements are saved in `ScanProbe/measurements.txt`.

The probe uses procedural geometry. Real raid testing still covers equipment collection, animation, LOD changes, scopes and any third-party rendering mods.
