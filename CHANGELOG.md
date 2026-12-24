# Changelog

## [2.0.2] - 2026-12-24 (SPT 5.0)

- Renamed the scanner frame to **T-800 Tactical Scanner** / **T-800 战术扫描仪**.
- Outlines now scale with each target's apparent size in the current camera. The F12 outline width still controls the close-range appearance. Set it to 1 px for the thinnest outline at every distance and magnification.
- Kept the original marker triangle size and added screen-space clearance above the head and torso. The screen edge no longer pushes the triangle onto the target.
- Added mixed-distance, zoom and live width changes to the Unity render probe.

## [2.0.1] - 2026-12-24 (SPT 5.0)

- The scanner now builds a complete silhouette in a private render texture. Only the exterior outline and grey/white diagonal bands behind cover are composited onto the camera image.
- The visibility pass tests all marked geometry against scene depth. Visible armour and weapons clear the hatch mask even when other target surfaces lie behind them.
- Added held weapons and holstered gear to the contour, corrected the colours of AI PMC roles and released per-camera buffers when marks expire.
- New installations default to a 3 px outline and 75% hatch opacity. Existing F12 keys still work.
- Added a separate Unity rendering probe for visible, partially covered and fully covered targets.

## [2.0.0] - 2026-12-23 (SPT 5.0)

### SPT 5.0 Migration
- Migrated client plugin to **SPT 5.0** (`net10.0`, BepInEx 6 IL2CPP, `SPTushonka.Reflection` `ModulePatch`, Unity 6).
- Replaced Mono `BaseUnityPlugin` with `BasePlugin` + `ClassInjector` IL2CPP registration and `Il2CppCompat` pointer/cast safety.
- Migrated ballistics layer registration to `BallisticsCalculatorConstants.HitMask`, `TranslateAxes` to `Il2CppStructArray<float>`, `Shot.CheckCollision` to `Il2CppSystem.Func`, and `BallisticCollider` penetration/deflection overrides to IL2CPP `ModulePatch` hooks.

### Tarkov-Style HUD Refactor
- Completely replaced the old procedural `SkillHudGraphic` mesh overlay with native UGUI (`CanvasScaler`, `Image`, `TextMeshProUGUI`) styled to match Escape from Tarkov's battle UI palette (matte gunmetal, steel-olive frames, sand-tan highlights, native `Bender` font with automatic CJK fallback).
- Added a 3-slot bottom tactical augmentation dock showing all modules, `[V]` keycap badge on the selected slot, live shield durability bar, scanner lock counts, cooldown progress, water-cooling boost (`×3`), dehydration (`×0.5`), and low-energy lockout telemetry.
- Rebuilt the radial selection wheel with anti-aliased 120° beveled sectors, smooth open animation, per-module descriptions, and live Energy / Hydration readouts in the central hub.
- Redesigned the optic scanning viewfinder and target markers (including radial lock progress and `[OCC]` occlusion indicators) and added a configurable `HUD Scale` setting.

### Scanner Outline & Occluded Diagonal Hatching
- Replaced `ChamsService` material swapping with `ScanOutlineService` (`CommandBuffer` + Stencil bits 6/7 at `CameraEvent.AfterForwardAlpha`, zero material modification on enemies or corpses).
- Marked targets now retain 100% of their original visual details with a crisp screen-space contour outline (`Outline Width` configurable), while occluded body and equipment segments behind cover are rendered with per-pixel 45° diagonal dashed lines and a distinct occluded outline.
- Added support for PiP magnified optic cameras alongside the main FPS camera.

### Unified Sci-Fi Wedge Shield & Real-Time Tracking
- Replaced the three-panel flat shield with an integrated **1.80m × 1.50m faceted sci-fi wedge shield** (0.90m center + 47° swept 0.45m side wings, 28° upper/lower inward bevels, 12 vertices, 9 planar facets, 20 glowing 3D structural edges, clean translucent glass finish without honeycomb texture, and circular impact ripples).
- Upgraded ballistic collision and fallback damage interception to the exact 9-facet (14-triangle) polyhedron with Möller–Trumbore segment intersection.
- Eliminated tracking lag by synchronizing shield pose in `FixedUpdate`, `LateUpdate`, and `Camera.onPreCull` directly against the current-frame eye position and horizontal heading.

## [1.0.1] - SPT 4.1.6
- Fixed wheel/HUD rendering across consecutive raids (stale UI pool cleanup).
- Added inventory key gate so skills and wheel do not trigger while inventory/menus are open.

## [1.0.0] - SPT 4.1.6
- Initial release of Tushonka-800: Combat Augmentation System (Target Scanner, Directional Force Shield, Combat Overdrive).
