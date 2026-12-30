# Tushonka-800: Combat Augmentation System

**The T stands for Tushonka. Obviously.**

*Powered by food. Cooled by water. Questionably human.*

Ever wondered what happens when a PMC gets experimental combat implants, questionable R&D funding, and an irresponsible amount of canned meat?

Meet the T-800.

T-800 adds a tactical augmentation system to **SPT 5.0**, giving you access to enemy and loot scanning, an integrated directional force shield, and an emergency combat enhancement package.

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
- **Friendly recognition:** Fika 3.0 group members, squadmates and companions on VisitAPI's escort roster are excluded before slot assignment. **4. Scan → Skip Allied AI** also skips confirmed AI allies and followers by default. The scanner does not assume that every member of a faction or every neutral is friendly. If a remote client or mod exposes no relationship data, unconfirmed targets remain scannable. Neither Fika nor VisitAPI is required.

![Scanner render test with visible, partially covered and fully covered targets](docs/scan-overlay.png)

*Unity render test with simplified models.*

Under **F12 → Combat Augmentation System → 4. Scan → Outline Width (px)**, choose **1** for the thinnest outline at every distance. The default of **3** preserves a thick outline up close. Smaller targets get a thinner contour, independently for each player and camera. The triangle above the target keeps its original size and leaves a gap above the contour.

### Loot Scan / 物品扫描

**Hostiles and loot scan simultaneously.** The independent loot worker images one priced stack at a time, highest known total first, then nearest on ties. A newly priced, higher-value stack can take priority without losing the previous item's progress while it remains eligible. The default time per item after pricing is **0.4 s**, or **0.5 s** under the default **4. Scan → Occluded Time Penalty** of 25%. Loot never consumes human slots, outlines, hatching or target counts.

**Completed loot marks** stay visible outside the frame while the item remains in range. Like human marks, each gets **15 seconds** outside the frame by default. Returning pauses the countdown with the remaining time intact. Turning away before the scan finishes resets progress. Adjust both mark lifetimes under **F12 → 4. Scan → Mark Duration**.

The current item has its own **violet progress ring and percentage**, matching the shape of the human scan indicator. It shows `OCC` behind cover. If another marker blocks the ring, it moves to a free corner of the scan frame. Change its color in **9. Loot Colors → Scan Progress Color**.

**物品扫描进度：** 开始成像后，当前物品位置显示亮紫色圆环和实时百分比，隔墙附带「遮挡」提示。与人形或已有标签重叠时，进度环移至扫描框空闲角落。可在 **F12 → 9. 物品价值配色 → 物品扫描进度颜色** 单独调色。

Only completed scans show a blue diamond and a translucent label: **direct flea category | short name**, stack size, value and distance. The category is the localized handbook parent, not the filter's template class. Items without a translated category show just the name. Container tags say `BOX` beside the price. Labels yield locally to human markers and more valuable stacks, without pausing either scanner.

**F12 → Combat Augmentation System → 8. Loot Scan** or edit `BepInEx/config/com.rz99.combat-augmentation-system.cfg` with the game closed. The defaults show up to 6 loose stacks worth at least 10,000 RUB within **30 m**. Range is independent of both human distance limits, even through cover. Enable **Include Containers** for the most valuable matching stack directly inside each registered static container. No corpses, player inventories, recursive bag searches, quest items or templates flagged unlootable/non-tradable.

**9. Loot Colors / 物品价值配色** sets all four background colors, the three inclusive price thresholds and opacity (default 60%). Values are stack totals. Overlapping thresholds are evaluated from lowest to highest. Text and the diamond are independent of background opacity.

| Stack value / 堆叠总价（卢布） | Background / 默认底色 |
|---|---|
| < 30,000 | Slate blue / 蓝灰 |
| 30,000 – 79,999 | Green / 绿色 |
| 80,000 – 199,999 | Violet / 紫色 |
| ≥ 200,000 | Gold / 金色 |

**Valuation:** the current SPT server's `/client/ragfair/itemMarketPrice` average × stack size, rounded to whole RUB. This is the server's estimate, not the cheapest listing or a guaranteed sale. SPT may supply a reference price when no offers exist. Requests are asynchronous, per eligible template, at most five per second and two in flight. Quotes expire after 60 seconds. Items without a positive quote are hidden. No external price service, server mod or profile edit is required.

**中文使用说明**　选中扫描仪后轻按技能键（默认 V）。人形和物品同时扫描，互不占用进程。物品默认独立扫描 30 米内的目标，按已知总价从高到低逐件成像，同价优先近处。获得报价后默认耗时 0.4 秒，隔墙沿用人形遮挡加成，默认 25% 即 0.5 秒。完成后显示蓝色菱形和「电子产品 | 显卡」这样的标签，分类取自跳蚤手册直接父级。容器标识显示在价格旁。物品不描边，标签会避开人形标记。

**离框保留**　扫描完成后，物品仍在扫描距离内时，标签可以在扫描框外显示。人形与物品共用 **F12 → 4. 扫描 → 标记持续（秒）**，默认 15 秒。每个目标单独计时，回到框内暂停倒计时，再次离框从剩余时长继续。未完成的物品扫描离框后仍会重置。

Fika 队员、同队成员和 VisitAPI 随行队员不参与锁定。**4. 扫描 → 排除友好AI** 默认开启，额外排除游戏明确标为盟友或正在跟随我方的 AI。不按阵营或暂时未开火判断友好；模组或远端客户端未提供关系数据时，仍可能显示目标。

**中文配置示例：** 在 F12 可即时修改，也可在退出游戏后编辑上述配置文件。示例只看 30 米内总价至少 3 万卢布的钥匙、电子产品和药品，排除门禁卡，并检查固定容器。

```ini
[8. Loot Scan | 物品扫描]
Enable Loot Scan | 启用物品扫描 = true
Include Containers | 扫描固定容器内物品 = true
Range (m) | 物品扫描距离（米） = 30
Scan Time (s) | 单件成像时间（秒） = 0.4
Max Labels | 物品标记上限 = 6
Include Types or IDs | 包含类型或模板ID = Key,Electronics,Meds
Exclude Types or IDs | 排除类型或模板ID = Keycard
Min Stack Value (RUB) | 最低堆叠总价（卢布） = 30000
Max Stack Value (RUB) | 最高堆叠总价（卢布） = 0

[9. Loot Colors | 物品价值配色]
Background Opacity | 背景不透明度 = 0.6
Tier 2 (RUB) | 二档起价（卢布） = 30000
Tier 3 (RUB) | 三档起价（卢布） = 80000
Tier 4 (RUB) | 四档起价（卢布） = 200000
```

Types / 类型：`Key` 钥匙（含 `Keycard` 门禁卡）、`Electronics` 电子产品、`Jewelry` 贵重品、`BarterItem` 交易物品、`Meds` 药品、`FoodDrink` 食物饮料、`Ammo` 弹药、`AmmoBox` 弹药盒、`Weapon` 武器、`Mod` 配件。Use EFT parent names, parent IDs or exact template IDs, not localized item names. Comma-separated, case-insensitive; an empty include list allows all, exclusions win. Both limits are inclusive; zero disables the corresponding bound.

类型按游戏内部父类名匹配，包含子类；也可直接填写类别 ID 或具体物品模板 ID。不区分大小写，逗号分隔，包含列表留空表示不限，排除优先。上下限均含边界，0 表示不限。价格按当前 SPT 服务器返回的跳蚤均价 × 数量计算，缓存 60 秒；没有挂单时服务端可能返回参考价，并非保证成交价。无有效报价的物品不显示。

### Directional Force Shield

**The best firefight is the one where their bullets don't reach you.**

Deploy an integrated **1.80m × 1.50m faceted sci-fi wedge shield** wrapping around your front heading (0.90m center front + dual 0.45m wings swept back at 47°, with 28° upper/lower inward bevels and exposed lower shins).

- **Clean Minimalist Energy Glass:** Nine planar translucent facets with crisp glowing structural edges, a clearer upper sightline slope for unobstructed ADS, and clean circular impact ripples where enemy rounds strike.
- **Zero-Lag Frontal Tracking:** Synchronized across `FixedUpdate`, `LateUpdate`, and `Camera.onPreCull` directly to your eye position and horizontal heading without movement or turning lag.
- **One-Way Ballistics:** Physically intercepts incoming enemy projectiles across the full wedge polyhedron while allowing your own shots to pass freely.
- **Grenade throws:** Your own hand-thrown grenades can leave the shield. They still hit walls and terrain; a rebound can hit the shield again. This does not change the fuse, fragment damage or the Block Explosions setting.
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

### Bottom skill bar

The bar hides after **3 seconds** without a change, even while scanning or holding up an undamaged shield. A change in the number of marked targets, shield durability or skill status brings it back. It stays visible while any skill is cooling down, then waits the full delay after the last cooldown ends.

During dialogue the bar makes room for game subtitles, even during cooldowns. **Hold the skill key (V by default)** to see the bar immediately. Release it to clear the subtitle area again. The idle timer continues during dialogue.

Under **F12 → Combat Augmentation System → 7. Skill Bar**, choose which skill cards, header, key badge and progress bars to show. The remaining cards center automatically. Set the delay from **0.5 to 30 seconds**. Auto Hide and Hide During Subtitles work independently. Switching off Show Skill Bar leaves the wheel and scanner available.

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
