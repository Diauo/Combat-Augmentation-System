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

## Scanner render test

The optional test plugin compiles the same `Visuals/ScanPass.cs` and `Visuals/ScanProjection.cs` as the client. It runs inside the SPT Unity player with a graphics device. The release DLL excludes the test plugin.

1. Build with `dotnet build tests/ScanRenderProbe/ScanRenderProbe.csproj -c Release`. Use the same `SptDir` override as the client if needed.
2. Copy only `tests/ScanRenderProbe/bin/Release/net10.0/ScanRenderProbe.dll` to the BepInEx plugins directory in a separate SPT test installation.
3. From that installation run `EscapeFromTarkov.exe -batchmode -force-d3d11 -casScanProbe -logFile scan-player.log`. The probe requires both the batch and probe flags. It renders a test scene and exits without joining a raid.
4. Check `ScanProbe/result.txt` for `PASS`. The test compares visible pixels with the unmodified scene, checks grey and white coverage behind walls, requires all three contour colours in forward and deferred rendering and checks that clearing the marks restores the original frame. Inspect `optic.png` and `msaa.png` for the additional square camera and 4× MSAA captures.

The probe also measures outlines at 9, 15 and 40 metres in a single frame at 1505×847. It checks the gap below the full-size chevron, changes the field of view from 90° to 25°, and tests the 1 px and 5 px settings. The measurements are saved in `ScanProbe/measurements.txt`.

The probe uses procedural geometry. Real raid testing still covers equipment collection, animation, LOD changes, scopes and any third-party rendering mods.
