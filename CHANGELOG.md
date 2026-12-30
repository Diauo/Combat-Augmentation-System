# Changelog

## [2.3.4] - 2026-12-29 (SPT 5.0)

- Corrected the winding of all 14 shield collision triangles. The one-sided collider now faces incoming projectiles rather than the player.
- Temporarily ignore contact between the owner's departing hand grenade and the shield only. Restore contact on clearance, first bounce, timeout, reuse or shield shutdown. No layer-wide exemptions or changes to fuses and damage.
- Resolve shots by raid identity, player bridge or exact held item rather than proximity to the shooter. Debug logging now includes weapon and ammo template IDs for shots that reach the shield check.

## [2.3.3] - 2026-12-29 (SPT 5.0)

- Fixed missing enemy outlines after leaving the hideout or switching worlds. Each world now owns a fresh scanner camera callback and shield registration, even when Unity delays destroying the previous manager.

## [2.3.2] - 2026-12-29 (SPT 5.0)

- Completed loot labels now stay visible beyond the scan frame. Loot and human marks share **4. Scan → Mark Duration** (15 seconds by default). Looking back pauses each timer without requiring another scan.
- The scanner checks the original stack in loose loot and containers. Pickups, replacement items and filtered stacks lose their marks. Unfinished scans still reset on leaving the frame.

## [2.3.1] - 2026-12-28 (SPT 5.0)

- Added a separate violet ring, percentage and cover indicator for the item currently being scanned. Its progress follows the actual scan timer, including interruptions and resumes. A free frame corner is used when another marker is in the way.
- Added **9. Loot Colors → Scan Progress Color**. Completed item labels and human scan colors are unchanged.

## [2.3.0] - 2026-12-28 (SPT 5.0)

- Human and loot scans now run concurrently. An independent worker scans the highest known stack value first, with separate range and time settings and the shared occlusion penalty. No loot marker appears until the scan finishes.
- Replaced generic loot prefixes with localized direct handbook categories. Added **9. Loot Colors** for four price tiers, configurable colors, thresholds and background opacity.
- Excluded Fika group members, squadmates and VisitAPI escorts before human target selection. **4. Scan → Skip Allied AI** also excludes confirmed allies and followers by default.

## [2.2.0] - 2026-12-28 (SPT 5.0)

- Added loot detection to the scanner. Human targets pre-empt loot discovery and labels, retaining all scan slots, counts and outline effects.
- Added blue diamond labels with localized item names, stack values from the current SPT Ragfair average, and distance. Requests are rate-limited and cached per raid.
- Added **8. Loot Scan** to F12 and the config file: type/template allow and deny lists, stack value bounds, range, label cap and optional static container contents.

## [2.1.1] - 2026-12-27 (SPT 5.0)

- Shortened the English shield label to **SHIELD** on the skill bar, wheel sector and center title to prevent overflow.

## [2.1.0] - 2026-12-27 (SPT 5.0)

- The bottom skill bar hides after 3 seconds of inactivity by default. A change in scan count, shield durability or skill status wakes it. The last cooldown to finish starts a fresh delay.
- Game subtitles temporarily hide the bar. Hold the configured skill key to see it immediately, even before the wheel opens.
- Added **7. Skill Bar** to F12 with separate toggles for auto-hide, subtitles, each card, the header, the key badge and progress bars. The delay is adjustable from 0.5 to 30 seconds.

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
