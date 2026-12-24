# 塔科夫风格战术轮盘菜单 UI 复用导读（SPT 5.0 / IL2CPP）

本文档梳理 `tushonka-800`（Combat Augmentation System v2.0.0）中**零 AssetBundle、纯 UGUI + TextMeshPro** 实现的塔科夫风格径向轮盘菜单架构，方便其他 SPT 5.0 Mod 直接复用这套轮盘视觉、交互状态机与输入拦截方案。

---

## 1. 模块清单与职责划分

轮盘系统由 5 个低耦合模块组成，均位于 `tushonka-800` 仓库内：

| 文件 | 职责 | 复用方式 |
| --- | --- | --- |
| `Visuals/TarkovHudAssets.cs` | 塔科夫配色表、原生 `Bender` 字体提取 + 中文字体回退、抗锯齿 SDF 扇区/外弧/轮毂/图标精灵生成与销毁 | **整文件可复用**，按需增删业务图标与扇区角度 |
| `Visuals/OverlayService.cs`（`BuildWheelUi` / `UpdateWheel`） | `Canvas` + `CanvasScaler` + `CanvasGroup` 轮盘视图树构建、90ms 展开动效、悬停/选中高亮与中心轮毂文案刷新 | **抽取轮盘段代码**，绑定自定义条目数据源 |
| `Inputs/WheelInputController.cs` | 短按/长按分离状态机（`Idle → Hold → Open`）、鼠标死区与扇区角度命中判定、防重复弹出锁（`_awaitRelease`）、背包/菜单打开拦截 | **直接复用核心状态机**，替换条目列表与确认回调 |
| `Inputs/CursorGate.cs` | 轮盘展开期每帧强压自由光标（对抗 EFT 锁鼠标）、软件战术准星光标、临时禁用 `EventSystem`、关闭时恢复现场 | **原样复用** |
| `Patches/WheelInputBlockPatch.cs` | 轮盘展开时拦截 `TranslateCommand`（防误射/误交互），并在 `TranslateAxes` 中**仅清零视角轴 `[2..5]`、保留移动轴 `[0..1]`** | **原样复用**（注意更换命名空间与 `WheelGate`） |

> 若业务需要支持 `CapsLock` 作为触发键且不切换大小写，可一并复用 `Inputs/CapsLockHook.cs`；使用普通按键（如 `V`、`T`、`R`、鼠标侧键）时不需要此文件。

---

## 2. 视觉设计规范（塔科夫原生质感）

### 2.1 调色板（`TarkovHudAssets`）

```csharp
PanelBgDeep   = new Color32(10, 12, 11, 234);   // 扇区默认底色（深哑光炭黑微橄榄）
PanelBgHover  = new Color32(48, 54, 46, 240);   // 扇区悬停高亮底色
PanelBgActive = new Color32(20, 34, 36, 228);   // 已激活条目底色
BorderSubtle  = new Color32(74, 77, 72, 220);   // 1px 橄榄钢细边
BorderTan     = new Color32(189, 180, 147, 245);// 塔科夫标志沙金色（选中外弧/标题/高亮图标）
Ink           = new Color32(214, 211, 197, 255);// 塔科夫暖骨白主文字
Muted         = new Color32(148, 145, 134, 235);// 卡其灰辅助文字
ReadyGreen    = new Color32(114, 172, 108, 255);// 军事鼠尾草绿（就绪状态）
ActiveTeal    = new Color32(94, 194, 212, 255); // 克制光学青（运行中）
CooldownAmber = new Color32(217, 155, 56, 255); // 战术琥珀（冷却/警告）
AlertRed      = new Color32(206, 62, 56, 255);  // 警告猩红（锁定/不足）
```

### 2.2 字体体系（原生 `Bender` + 自动 CJK 回退）

`TarkovHudAssets.ResolveFonts()` 的解析顺序：
1. 从 `CommonUI.Instance?.EftBattleUIScreen` 或 `ItemUiContext.Instance?._gridWindowTemplate?.Caption?.font` 读取游戏已加载的 `TMP_FontAsset`（即塔科夫原版 `Bender`）。
2. 当游戏语言为中文且原版字体缺汉字时，通过 `Font.CreateDynamicFontFromOSFont(new Il2CppStringArray(new[] { "Microsoft YaHei", "Microsoft YaHei UI", "SimHei", "SimSun" }), 22)` 创建运行时 `TMP_FontAsset`，并将原版 `Bender` 挂到 `fallbackFontAssetTable` 中，保证英文/数字与中文同时清晰且无方块字。
3. **释放原则**：仅销毁插件自己创建的 `_ownedCjkFont`（及其 `atlasTextures` 与 `material`）和 `_ownedOsFont`；**切勿销毁**借用的游戏原生 `TMP_FontAsset`。

### 2.3 轮盘几何与精灵结构

无需 Unity 6 AssetBundle，也不依赖已失效的 `Graphic.OnPopulateMesh` 子类化，全部由标准 `UnityEngine.UI.Image` 拼装：

- **Canvas 层级**：`RenderMode.ScreenSpaceOverlay`，`sortingOrder = 32000`，配 `CanvasScaler (ScaleWithScreenSize, 1920x1080, MatchWidthOrHeight = 0.5f)`。
- **轮盘根节点**：挂载 `CanvasGroup`（`blocksRaycasts = false`, `interactable = false`），展开时做 **90ms** 二次缓出动效：
  - `alpha`: `0 → 1`
  - `localScale`: `0.90 → 1.00`（乘以用户 `HudScale`）
- **扇区背景与外弧指示条**：
  - `BuildAnnularSectorTexture(size: 256, halfSpanDeg, innerR: 0.48f, outerR: 0.92f, borderOnly: false)` 生成一张**对称朝向正上方（90°）**的抗锯齿环形扇区贴图，并自带 1.5px 边缘微提亮。
  - `BuildAnnularSectorTexture(..., innerR: 0.945f, outerR: 0.992f, borderOnly: true)` 生成外侧细高亮弧条（悬停时全亮沙金、已选中时半亮沙金、激活时光学青）。
  - 同一张扇区贴图复制 `N` 份，绕 Z 轴顺时针旋转即可拼出完整轮盘。
- **中心轮毂圆盘**：`BuildHubCircleTexture(160)` 生成直径约 `wheelDiameter * 0.44` 的磨砂暗盘（带 1px 边框与四向准星短刻度），内部自上而下排布 4 行：
  1. 焦点条目标题（沙金色加粗，如 `SCN // 战术扫描`）
  2. 简短功能说明（自动换行，骨白色）
  3. 操作提示（`松开或左键确认选择` / `移动准星选择模块`）
  4. 可选底部遥测行（如弹药数/能量/水分/当前模式）

---

## 3. 推广到任意 N 个扇区（关键角度公式）

`tushonka-800` 默认是 3 扇区，其他 Mod 若需要 **4 / 5 / 6 / 8 个选项**，只需按以下统一公式参数化，**UI 渲染与鼠标命中会严格对齐**：

设条目数为 `N`（建议 `2 <= N <= 8`），相邻扇区之间留缝 `gapDeg`（建议 `4°~5°`）：

1. **精灵半张角（`TarkovHudAssets`）**：
   ```csharp
   float sectorDeg = 360f / N;
   float halfSpanDeg = sectorDeg * 0.5f - (gapDeg * 0.5f);
   // 例：N=3, gap=5° -> halfSpanDeg = 57.5°
   // 例：N=4, gap=4° -> halfSpanDeg = 43.0°
   // 例：N=6, gap=4° -> halfSpanDeg = 28.0°
   ```
2. **第 `i` 个扇区（`0 <= i < N`，0 号居中朝正上方，顺时针排列）**：
   ```csharp
   float zRotation = -i * sectorDeg;       // SectorBg / OuterArc 的 localEulerAngles.z
   float labelDeg  = 90f - i * sectorDeg;  // 扇区图标+文字锚点极角（度）
   float rad       = labelDeg * Mathf.Deg2Rad;
   Vector2 contentPos = new Vector2(Mathf.Cos(rad), Mathf.Sin(rad)) * (wheelDiameter * 0.355f);
   ```
3. **鼠标坐标命中第 `i` 个扇区（`WheelInputController.UpdateHighlight`）**：
   ```csharp
   var center = new Vector2(Screen.width * 0.5f, Screen.height * 0.5f);
   var delta = (Vector2)UnityEngine.Input.mousePosition - center;
   if (delta.magnitude < SelectionDeadzonePx * hudScale)
   {
       _highlighted = -1; // 位于中心轮毂死区内 = 取消/不选
       return;
   }

   float angle = Mathf.Atan2(delta.y, delta.x) * Mathf.Rad2Deg;
   if (angle < 0f) angle += 360f;

   float sector = 360f / N;
   float cwFromTop = (90f - angle + 360f) % 360f;
   float shifted = (cwFromTop + sector * 0.5f) % 360f; // 使 0 号扇区以正上方为中心
   _highlighted = Mathf.Clamp(Mathf.FloorToInt(shifted / sector), 0, N - 1);
   ```

> 若希望轮盘支持**动态条目数量**（如根据背包里的弹匣/药品数量变化），可将 `WheelSectorSprite` 按 `N` 缓存，或直接预建一个 `Dictionary<int, (Sprite sector, Sprite arc)>` 按需生成并在 `Dispose()` 时统一销毁。

---

## 4. 交互与输入管线接线

### 4.1 状态机流转（`WheelInputController`）

```text
Idle ──(按下触发键)──> Hold ──(短于阈值松开)──> 触发单击动作 -> Idle
                         │
                         └──(按住 >= HoldMs)──> Open (WheelGate.IsOpen = true, CursorGate.Enter())
                                                  │
                         ┌──(左键点击高亮项)──────┤
                         └──(松开触发键)──────────┘
                                 │
                                 ▼
                  有高亮项则提交选择 -> CloseWheel() -> _awaitRelease = true -> 松键后回 Idle
```

- **UI 遮挡门控（`IsUiBlocking`）**：检查 `GamePlayerOwner.MyPlayer.IsInventoryOpened`、`FirearmController.IsInventoryOpen()` 以及 `Cursor.visible`，避免在背包、箱子或暂停菜单中误触轮盘。
- **反重开锁（`_awaitRelease`）**：用左键点击确认选项时玩家可能还按着触发键，必须等到触发键松开后再允许进入下一次 `Hold`。

### 4.2 每帧调用时序（宿主 `MonoBehaviour`）

```csharp
private void Update()
{
    if (_wheel.IsOpen)
        CursorGate.Maintain(); // 游戏会持续重新锁定光标，必须在 Update + LateUpdate 双压回自由态
    _wheel.Tick(Time.unscaledTime);
}

private void LateUpdate()
{
    if (_wheel.IsOpen)
        CursorGate.Maintain();
    _overlay.Update();
}
```

### 4.3 输入冻结补丁（SPT 5.0 IL2CPP 必改点）

直接复用 `Patches/WheelInputBlockPatch.cs` 时注意 SPT 5.0 两条硬性要求：
1. 必须继承 `SPTushonka.Reflection.Patching.ModulePatch`（禁用原生 `[HarmonyPatch]`）。
2. `GamePlayerOwner.TranslateAxes` 的参数在 IL2CPP 下是 **`ref Il2CppStructArray<float>? axes`**（不是 `float[]`），只清零索引 `2..5`（转向与视角），保留 `0..1`（WASD 移动），实现**边走边切轮盘**的流畅手感。

---

## 5. 迁移到其他 SPT 5.0 Mod 的避坑清单

1. **禁止继承 `UnityEngine.UI.Graphic` 并覆写 `OnPopulateMesh`**：IL2CPP 下原生 `CanvasRenderer` 不会回调托管虚函数，必须使用标准 `Image` + 程序生成 `Sprite`（本套方案已完全规避）。
2. **IL2CPP 对象判等与转型**：比较 `Player` / `TMP_FontAsset` / `Camera` 时使用 `Pointer` 判等（`Il2CppCompat.Same`）；转型 `HandsController` 使用 `TryCast<EFT.Player.FirearmController>()`。
3. **跨战局资源清理**：战局退出时场景卸载会销毁 `Canvas` 子物体，务必在 `GameWorld.OnDispose` / `OnDestroy` 中调用 `ForceClose()`、`CursorGate.Exit()`（防止光标永久卡死在自由态或 `EventSystem` 永久禁用）以及 `OverlayService.Dispose()`。
4. **TextMeshPro 描边参数**：小号中文字体（10~14pt）建议 `outlineWidth = 0.08f ~ 0.10f`，过大易导致笔画糊成一团。
5. **额外引用程序集（`.csproj`）**：复用 `TarkovHudAssets` 需要引用 `BepInEx\interop\` 下的 `CoreServices.dll`（`CommonUI.Instance` 基类）、`Unity.TextMeshPro.dll`、`UnityEngine.UI.dll`、`UnityEngine.UIModule.dll`、`UnityEngine.TextRenderingModule.dll`、`UnityEngine.TextCoreFontEngineModule.dll`。
