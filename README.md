# Tushonka-800: Combat Augmentation System

**The T stands for Tushonka. Obviously.**

*Powered by food. Cooled by water. Questionably human.*

Ever wondered what happens when a PMC gets experimental combat implants, questionable R&D funding, and an irresponsible amount of canned meat?

Meet the T-800.

T-800 adds a tactical augmentation system to **SPT 5.0**, giving you access to enemy scanning, an integrated directional force shield, and an emergency combat enhancement package.

Because sometimes, surviving Tarkov requires more than good aim, decent armor, and a suspicious amount of painkillers.

Sometimes, you need to become the problem.

## Combat Augmentations

### Target Scanner

**Know your enemy. Preferably before they know you exist.**

The T-800 Tactical Scanner identifies hostiles inside a central 16:9 frame. Targets are analyzed individually, with more distant targets taking longer to identify.

- **Clear line of sight:** Scan targets at distances of up to 600 meters.
- **Obstructed targets:** Walls and terrain limit detection to within 50 meters, with slower scanning.
- The scanner outlines PMCs in red, Scavs in yellow and bosses in magenta by default. The contour follows the whole silhouette, including equipment and the held weapon.
- Visible surfaces keep their normal appearance. Grey and white stripes mark only the parts behind cover. A low wall can hide the legs while leaving the upper body clear. The pattern shows camera visibility. Bullet penetration still depends on the ammunition and the surface.
- **Continuous tracking:** Targets inside the scanning frame remain tracked, while identification marks last approximately 15 seconds after leaving the frame.

![Scanner render test with visible, partially covered and fully covered targets](docs/scan-overlay.png)

*Unity render test with simplified models.*

Under **F12 → Combat Augmentation System → 4. Scan → Outline Width (px)**, choose **1** for the thinnest outline at every distance. The default of **3** preserves a thick outline up close. Smaller targets get a thinner contour, independently for each player and camera. The triangle above the target keeps its original size and leaves a gap above the contour.

### Directional Force Shield

**The best firefight is the one where their bullets don't reach you.**

Deploy an integrated **1.80m × 1.50m faceted sci-fi wedge shield** wrapping around your front heading (0.90m center front + dual 0.45m wings swept back at 47°, with 28° upper/lower inward bevels and exposed lower shins).

- **Clean Minimalist Energy Glass:** Nine planar translucent facets with crisp glowing structural edges, a clearer upper sightline slope for unobstructed ADS, and clean circular impact ripples where enemy rounds strike.
- **Zero-Lag Frontal Tracking:** Synchronized across `FixedUpdate`, `LateUpdate`, and `Camera.onPreCull` directly to your eye position and horizontal heading without movement or turning lag.
- **One-Way Ballistics:** Physically intercepts incoming enemy projectiles across the full wedge polyhedron while allowing your own shots to pass freely.
- Has limited durability (with live HUD durability bar and durability-based color shift) and enters cooldown when broken, depleted, or toggled off.

### Combat Overdrive

**When the situation is bad, make your body someone else's problem.**

Temporarily pushes the T-800's combat augmentation systems into high-performance operation:

- Health regeneration across injured limbs (destroyed limbs remain blacked out).
- Independent pain suppression and concussion purge.
- Increased stamina capacity & restoration rate.
- Incoming damage reduction and carrying weight bonus.
- Temporary combat skill and Strength speed boosts.

Remains active while sufficient energy is available and shuts down automatically if energy runs out.

## Resource Management

### Energy — Your Power Supply

Energy is consumed when activating and maintaining skills. Eating replenishes your energy reserves. If energy drops below the lockout threshold, all active skills shut down and remain locked until you recover.

### Hydration — Your Cooling System

Skills consume hydration while cooling down (stacking per active cooldown). Tap **V** while a skill is cooling down to toggle **3× water-cooled acceleration** at higher hydration drain. If hydration runs below the threshold, accelerated cooling disables and cooldown duration doubles.

**Stay hydrated. Stay lethal.**

## Controls & Tarkov-Style Tactical HUD

- **Hold V:** Open the Tarkov-styled radial module wheel (with live Energy/Hydration telemetry) and select an augmentation.
- **Tap V:** Activate or toggle the selected skill.
- **Tap V while a skill is cooling down:** Toggle 3× water-cooled cooldown acceleration.

The HUD uses Tarkov's native visual language (gunmetal panels, sand-tan accents, native `Bender` typography with automatic CJK fallback, a 3-slot bottom tactical augmentation dock with `[V]` keycap badge and live shield durability/cooldown bars, a 3-sector radial wheel, and a tactical scan frame).

## Configuration

Open the **F12 configuration menu** to customize scanner parameters, outline width, occluded hatch opacity, faction colors, unified shield arc angle/scale/durability/armor class, overdrive bonuses, resource thresholds, HUD scale, and key bindings.

## Technical Information

- **Target:** SPT 5.0 (BepInEx 6 + IL2CPP + Unity 6 / `net10.0`)
- **Framework:** BepInEx 6 IL2CPP client-side plugin
- **Server modifications:** None
- **Profile/save modifications:** None

---

**T-800 — The T stands for Tushonka.**

*Hasta la vista, hydration.*
