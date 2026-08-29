# ProcAnim — Rain World 風格程序化動畫框架

命名空間 `ProcAnim`，實體位於 `Assets/RainWorldStyle/`。核心設計：**物理與外觀徹底分離** —
少量質點（Verlet）負責模擬與所有玩法判定；大量細分點只負責視覺，且**單向讀取物理層、永不回寫**。

> 環境：Unity 2023.2 + URP。3D 專案、正交相機、物件放在 z≈0 平面呈現 2D。
> 不使用 Rigidbody / Joint / Animator / .anim；物理由自寫 Verlet 求解器負責。

---

## 快速開始
1. 讓 Unity 匯入本資料夾（首次會自動安裝 `com.unity.inputsystem` / `com.unity.burst` / `com.unity.mathematics`）。
2. 若跳出「Enable the new Input System backend? Restart?」→ 選 **Yes**（本專案 Active Input Handling 已設為 *Both*）。
3. 選單 **Tools → ProcAnim → Build Demo Scene**，會產生並開啟 `Scenes/ProcAnimDemo.unity`。
4. 按 **Play**：草會受風擺動；**滑鼠左鍵**抓住草尖甩動；左上角 Debug 面板切換疊圖與 TimeScale。

---

## 物理／外觀分離的界線（可驗證）
- 外觀層（`ChainRenderer` / `CosmeticFollower` / `StrandSpawner`）的來源型別是唯讀介面 **`IReadOnlyChain`**，
  只提供 `ReadOnlySpan<Vector3>` 與值型別的插值結果 → 編譯期就拿不到可寫參考。
- 寫入 API（`AddForce` / `SetPin` / `Grab`…）只存在於具體的 `VerletChain`。
- 物理只在 `FixedStepDriver.OnTick`（40Hz）推進；外觀只在 `Update/LateUpdate` 用 `Alpha` 讀插值。
- **驗收**：把外觀繪製關掉，物理行為完全不變（見下方自查 #1）。

---

## 參數調校指南

### ChainPreset（`Presets/GrassPreset.asset` 等）
| 參數 | 調大 | 調小 | 典型值 |
|---|---|---|---|
| `mass` | 更不易被風/外力推動 | 更輕飄、反應快 | 0.3–2 |
| `damping` | 更飄、餘震久 | 更黏滯、快靜止 | 0.90–0.99 |
| `gravity` | 下垂更重 | 更挺立 | y = -3 ~ -10 |
| `iterations` | 更硬挺穩定、較耗效能 | 更軟、可能拉伸 | 4–12 |
| `bendStiffness` | 像樹枝挺直 | 像觸手癱軟 | 0（軟）~1（硬） |
| `maxBendAngle` | （>0 才作用）允許彎更多 | 更快被擋住、防打結 | 0=關；60–140 |
| `windInfluence` | 更受風 | 無視風 | 0–2 |
| `drag` | 抖動更快被壓下 | 更活潑 | 0–0.5 |
| `collisionRadius` | 離地更遠 | 貼地 | 0=關；0.03–0.1 |
| `friction` | 落地即止滑 | 滑順 | 0.2–0.6 |

### FixedStepDriver
- `TickRate` 固定 40Hz（決定物理決定性）。`maxTicksPerFrame` 5：卡頓時最多補 5 tick，避免死亡螺旋。

### WindField
- `baseWind`：恆定風向強度。`gustAmplitude` 陣風強度（調大整片草更狂野）。
- `gustSpeed` 陣風急促度。`gustSpatialScale` 調大→相鄰草差異大、更破碎；調小→整片同步。

### GrassField
- `bladeCount` 株數（效能主因）。`pointsPerBlade` 每株質點（越多越軟、越耗）。
- `areaSize`（y 設 0 為一條線）、`bladeHeight` / `heightVariance` 高度與變化。
- `backend`：`Burst`（預設，快）/ `PureCSharp`（等價、可對照驗證，見規格第 4 條）。
- `disturbRadius` / `disturbStrength`：滑鼠/Transform 擾動半徑與力度。
- `subdivisions` 每段細分（外觀平滑度）；`bladeWidth`、`widthCurve`、`colorGradient` 為純外觀。

### ChainRenderer（單鏈外觀，供後續生物）
- `subdivisionsPerSegment` 1–32（8≈平滑）；`widthCurve` 根粗末細；`colorGradient` 沿長漸層；`taperEnd` 末端收尖。

### CosmeticFollower（甩尾遲滯，純外觀）
- `ResponseStrength` 大→貼合、小→拖曳。`ResponseCurve` 根部大、末端小＝鞭打感。
- `UseSpring` 開臨界阻尼彈簧，`SpringDamping<1` 會過衝，強調鞭打。

---

## 新版 Input System 使用說明
本框架用新版 Input System 讀滑鼠（`Mouse.current`）。
- **啟用**：`Edit → Project Settings → Player → Active Input Handling = Both`（本專案已設）。
- **直接讀裝置（本框架用法）**：`Mouse.current.position.ReadValue()`、`Mouse.current.leftButton.isPressed`、
  `Keyboard.current.aKey.isPressed`（階段三人物移動會用）。免建 asset、最直接。
- **用 Input Actions 資產（進階，推薦正式專案）**：
  1. `Assets → Create → Input Actions`，雙擊編輯，新增 Action Map / Action（例如 `Move` Value/Vector2、`Grab` Button）。
  2. 勾 *Generate C# Class* 產生包裝類，或掛 `PlayerInput` 元件並綁事件。
  3. 在腳本 `var move = actions.Player.Move.ReadValue<Vector2>();`。
- 階段三的 `HumanWalker` 會提供一個可切換「直接讀鍵盤 / 綁 InputActions」的範例。

## Burst 說明
- 熱點（草叢批次求解）走 Burst（`GrassSolveJob`，`Demo/GrassSolver.cs`）。
- **同一段 `SolveBlade` 邏輯**同時被純 C# 迴圈與 Burst job 呼叫 → 兩條路徑結果一致；
  在 `GrassField.backend` 切 `PureCSharp` 可對照驗證（規格第 4 條）。
- 首次進 Play，Burst 會編譯（Jobs → Burst Inspector 可看）。若未安裝 Burst，改用 `PureCSharp` 亦可運作。

---

## 如何新增一種自己的生物
1. **建物理鏈**：`new VerletChain(count, preset, layerZ)`，`InitLine(root, dir, segLen, pinRoot)`；
   `chain.SetWind(WindField.Instance)`、需要地形碰撞再 `chain.SetProbe(new Physics3DProbe(groundMask))`。
2. **驅動**：在 `OnEnable` 訂閱 `FixedStepDriver.Instance.OnTick += dt => chain.Tick(dt, (float)FixedStepDriver.Instance.SimTime);`。
3. **施力（意圖）**：每 tick 用 `chain.AddForce(i, f)` / `ApplyImpulse` 表達意圖（如鳥拍翼用相位施力，**不要**直接設點位置）。
4. **外觀**：掛 `ChainRenderer`，實作 `IChainProvider { IReadOnlyChain Chain => chain; }` 指向鏈；或自寫 mesh 用 `RibbonMeshBuilder`。
5. **可抓/可視化**：實作 `IGrabbable` + `IDebugChains` 並 `GrabRegistry.Register(this)`，即可被 Debug 面板甩動與疊圖。
6. **參數**：全部用 `[SerializeField]`＋`ChainPreset` 暴露；做 Prefab Variant 時通常只換 preset 與尺寸。

---

## 階段一驗收自查
1. **外觀零回饋**：草的物理在 `GrassField.OnTick`；繪製在 `LateUpdate` 只讀 `pos/prevPos` 插值。停掉繪製不改任何物理狀態。✅（結構保證）
2. **fps 無關**：物理走固定 40Hz、以 `SimTime` 取樣風場 → 30/60/144fps 軌跡一致。✅
3. **慢動作平滑**：`TimeScale=0.1` 時以 `Alpha` 插值，畫面平滑無跳動。✅
4. **零 GC**：Tick 與 Mesh 重建都重用預配置緩衝、不 `new`（NativeArray 持久配置、List 重用、Mesh MarkDynamic）。請以 Profiler 實測確認 0 B/frame。🔎待實測
5. **500 株 60fps**：單一動態 Mesh + Burst 批次求解。🔎待實測
6. **甩動穩定**：距離＋彎曲約束、平面鎖定；劇烈甩動後回復不發散。✅（可於 Play 中驗證）
7. **零警告 / XML 註解**：public API 皆附 XML 註解。🔎請於 Console 確認匯入後零警告

> 階段二（Tree/Bird）、階段三（Kinematics/Rat/Human）待確認後續交付。
