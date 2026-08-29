using System.Collections.Generic;
using Assets.Scripts.SideAction;
using UnityEngine;

/// <summary>
/// 生物設定表（ScriptableObject）：一隻 2D 橫向動作生物的完整定義 ——
/// 體格與移動方式、生命與受擊、感知範圍、序列圖動畫、狀態機、能力（招式）與 Boss 階段行為模式。
/// 一份設定表 = 一隻生物；同一支控制器（UnitBrain）換一份設定表就是完全不同的角色，
/// 所以人、鳥、AI 隊友、Boss 都不需要各寫一支腳本。
///
/// 建立方式：
///   - Unity 選單 → Tools/SideAction/生物編輯器 (Unit Editor)（建議：有狀態流程總覽、範圍預覽與檢查）
///   - 或 Assets 右鍵 → Create → SideAction → 生物設定表 (UnitDefinition)
///
/// 設計參考 Hollow Knight / Cave Story 的敵人：
///   - 招式一定有「看得懂的前搖」：能力拆成前搖 → 判定 → 後搖三段，各有動畫與位移，
///     玩家能從預備動作讀出攻擊，收招後搖則是反擊空檔。
///   - 狀態機負責高階決策（待機 / 巡邏 / 追擊 / 逃跑 / 出招），轉場條件由上而下依序檢查。
///   - Boss 用階段切換招式表與強度倍率，而不是換一隻新的怪，玩家學過的規則仍然成立。
/// </summary>
[CreateAssetMenu(fileName = "UnitDefinition", menuName = "SideAction/生物設定表 (UnitDefinition)")]
public class UnitDefinition : ScriptableObject
{
    #region 身分

    [Header("身分")]
    [Tooltip("顯示名稱（UI / 除錯用）。也是生物編輯器產生 Prefab 時的預設檔名。")]
    public string displayName = "New Unit";

    [Tooltip("種類標籤。只影響編輯器分類與範本，不影響執行時行為。")]
    public UnitKind kind = UnitKind.Humanoid;

    [Tooltip("陣營：決定誰是敵人。玩家方 = AI 隊友；中立 = 不主動找架打。")]
    public UnitFaction faction = UnitFaction.Enemy;

    [Tooltip("設計備註（這隻生物的定位、玩家該用什麼方式應對）。只供團隊閱讀。")]
    [TextArea(2, 5)] public string designNote = "";

    [Tooltip("圖示 / 立繪（可留空）。供 UI、圖鑑或編輯器清單顯示。")]
    public Sprite icon;

    #endregion

    #region 外觀 / 體格

    [Header("外觀 / 體格")]
    [Tooltip("角色在世界中的顯示高度（世界單位）。編輯器產生 Prefab 時用它換算顯示物件的縮放。")]
    [Min(0.1f)] public float visualHeight = 1.7f;

    [Tooltip("身體碰撞框的大小（寬 / 高，世界單位）。根物件原點 = 腳底。")]
    public Vector2 bodySize = new Vector2(0.55f, 1.55f);

    [Tooltip("序列圖原始朝向。取消勾選 = 圖是面向左邊畫的（控制器會自動反過來翻轉）。")]
    public bool spriteFacesRight = true;

    [Tooltip("動畫播放方式：2D 序列圖（開發途中最好用）或 Unity AnimatorController（需要動畫事件 / 混合時）。")]
    public UnitAnimationMode animationMode = UnitAnimationMode.SpriteSequence;

    #endregion

    #region 移動

    [Header("移動")]
    [Tooltip("移動方式：地面行走 / 飛行 / 跳躍前進 / 固定不動。")]
    public UnitLocomotionMode locomotion = UnitLocomotionMode.GroundWalker;

    [Tooltip("巡邏 / 閒晃時的速度（單位 / 秒）。")]
    [Min(0f)] public float walkSpeed = 1.6f;

    [Tooltip("追擊 / 逃跑時的速度（單位 / 秒）。通常比巡邏快。")]
    [Min(0f)] public float chaseSpeed = 3.2f;

    [Tooltip("水平加減速度（單位 / 秒²）。越大起步 / 煞車越乾脆，越小越有重量感。")]
    [Min(0.1f)] public float acceleration = 26f;

    [Tooltip("重力倍率（控制器在 Awake 寫進 Rigidbody2D）。飛行生物會自動使用 0。")]
    [Min(0f)] public float gravityScale = 3.5f;

    [Tooltip("最大下落速度（避免從高處落下時穿透地形）。")]
    [Min(1f)] public float maxFallSpeed = 18f;

    [Tooltip("跳躍初速度（跳躍前進的生物、跳撲招式的預設值）。")]
    [Min(0f)] public float jumpSpeed = 9f;

    [Tooltip("空中的水平控制力比例（0 = 跳出去完全無法轉向，1 = 空中與地面一樣靈活）。")]
    [Range(0f, 1f)] public float airControl = 0.35f;

    [Header("移動 — 巡邏 / 距離")]
    [Tooltip("巡邏範圍：以出生點為中心來回移動的半徑。設 0 = 站在原地不巡邏。")]
    [Min(0f)] public float patrolRange = 4f;

    [Tooltip("追擊時接近到這個距離就停下來（不要一直往目標身上擠）。")]
    [Min(0f)] public float chaseStopDistance = 1.2f;

    [Tooltip("「保持距離」行為的理想距離（遠程射手的風箏距離）。")]
    [Min(0f)] public float preferredDistance = 4.5f;

    [Tooltip("「跟隨隊長」行為的跟隨距離：離隊長超過這個距離才會追上去（AI 隊友用）。")]
    [Min(0.2f)] public float followDistance = 2.5f;

    [Header("移動 — 地形偵測（地面 / 跳躍生物）")]
    [Tooltip("勾選 = 走到平台邊緣會停下 / 轉身（不會自己跳崖）。")]
    public bool stopAtEdge = true;

    [Tooltip("前方地面探測點往前伸出的距離（從身體前緣再往外多少）。")]
    [Min(0f)] public float edgeProbeForward = 0.30f;

    [Tooltip("前方地面探測的向下深度。這個深度內沒有地面 = 前面是懸崖。")]
    [Min(0.05f)] public float edgeProbeDepth = 0.70f;

    [Tooltip("前方牆壁探測距離（從身體前緣往前）。")]
    [Min(0f)] public float wallProbeDistance = 0.18f;

    [Header("移動 — 飛行 / 跳躍專屬")]
    [Tooltip("飛行：垂直移動速度（單位 / 秒）。")]
    [Min(0f)] public float flyVerticalSpeed = 3f;

    [Tooltip("飛行：想維持在目標上方多高（正值 = 在目標頭上盤旋，負值 = 在目標下方）。")]
    public float hoverHeightOffset = 2.2f;

    [Tooltip("飛行：上下浮動的幅度（世界單位）。0 = 不浮動。")]
    [Min(0f)] public float hoverAmplitude = 0.25f;

    [Tooltip("飛行：上下浮動的頻率（次 / 秒）。")]
    [Min(0f)] public float hoverFrequency = 0.8f;

    [Tooltip("跳躍前進：兩次起跳之間的間隔秒數。")]
    [Min(0.05f)] public float hopInterval = 0.9f;

    [Tooltip("跳躍前進：每次起跳的水平速度。")]
    [Min(0f)] public float hopForwardSpeed = 3.5f;

    #endregion

    #region 生命 / 受擊

    [Header("生命 / 受擊")]
    [Tooltip("最大生命值（編輯器產生 Prefab 時寫進 Damageable）。")]
    [Min(1)] public int maxHp = 5;

    [Tooltip("勾選 = 無敵（有受擊回饋但不扣血，適合訓練假人與純演出角色）。")]
    public bool invincible = false;

    [Tooltip("受擊硬直秒數（受擊狀態的預設長度）。設 0 = 不會被打斷（霸體）。")]
    [Min(0f)] public float staggerTime = 0.28f;

    [Tooltip("勾選 = 施放能力途中被打會被中斷（能力自己也可以各別設定霸體）。")]
    public bool damageInterruptsAbility = true;

    [Tooltip("受擊後的無敵時間（秒），避免被連續判定瞬間打死。0 = 沒有無敵時間。")]
    [Min(0f)] public float hurtInvincibleTime = 0.15f;

    [Tooltip("死亡後屍體的線性阻力（越大越快停下來）。")]
    [Min(0f)] public float corpseLinearDrag = 6f;

    [Tooltip("死亡後多久銷毀屍體（秒）。負值 = 永遠留在場上。")]
    public float corpseDestroyDelay = 4f;

    #endregion

    #region 感知

    [Header("感知")]
    [Tooltip("水平偵測距離：目標進入此範圍就算「發現」。")]
    [Min(0f)] public float detectRange = 8f;

    [Tooltip("水平脫離距離：目標超出此範圍就算「失去目標」（比偵測距離大 = 遲滯，避免在邊界反覆切換）。")]
    [Min(0f)] public float loseRange = 11f;

    [Tooltip("垂直偵測距離：高低差超過此值就看不到目標。")]
    [Min(0f)] public float verticalDetectRange = 3.2f;

    [Tooltip("勾選 = 只看得到面向那一側的目標（背後偷襲不會被發現）。")]
    public bool requireFacingToDetect = false;

    [Tooltip("勾選 = 需要沒有地形擋住才看得到目標（會做一次射線檢查）。")]
    public bool requireLineOfSight = false;

    [Tooltip("目標的 Tag 篩選（留空 = 依陣營自動判斷：敵方找玩家、玩家方找敵人）。\n" +
             "填了就只會鎖定帶這個 Tag 的物件，可用來做「只攻擊特定目標」的生物。")]
    public string targetTag = "";

    #endregion

    #region 動畫

    [Header("動畫")]
    [Tooltip("這隻生物的所有 2D 序列圖動畫。名稱由狀態與能力各階段引用；\n" +
             "缺少的動畫不會出錯，只是那段時間畫面維持前一張圖。\n" +
             "要批次拖圖，用 Tools → SideAction → 生物編輯器 的「動畫」分頁。")]
    public List<SpriteSequenceClip> animationClips = new List<SpriteSequenceClip>();

    [Tooltip("啟動時預設播放的動畫名稱。")]
    public string defaultClipName = "Idle";

    [Tooltip("動畫方式為「狀態動畫對應表」時使用的對應表（UnitStateAnimationSet）。\n" +
             "由 Tools → SideAction → 狀態機動畫編輯器 產生：每個狀態直接對應一段 AnimationClip，\n" +
             "不必烘焙 AnimatorController，也不必在 Prefab 上手動掛 clip。")]
    public UnitStateAnimationSet stateAnimationSet;

    #endregion

    #region 狀態機

    [Header("狀態機")]
    [Tooltip("這隻生物的所有狀態。第一個狀態預設為進入點（可用下面的欄位指定其他狀態）。")]
    public List<UnitStateDefinition> states = new List<UnitStateDefinition>();

    [Tooltip("進入點狀態名稱。留空 = 用清單的第一個狀態。")]
    public string entryStateName = "";

    [Tooltip("被打到時要切換到的狀態名稱（留空或硬直為 0 = 不會被打斷）。")]
    public string hurtStateName = "Hurt";

    [Tooltip("死亡時要切換到的狀態名稱。")]
    public string deathStateName = "Dead";

    #endregion

    #region 能力

    [Header("能力（招式）")]
    [Tooltip("這隻生物會的所有招式。狀態機的「施放能力」狀態與 Boss 階段的招式表都靠名稱引用。")]
    public List<UnitAbilityDefinition> abilities = new List<UnitAbilityDefinition>();

    #endregion

    #region Boss 階段

    [Header("Boss 階段行為模式")]
    [Tooltip("勾選 = 啟用階段系統（Boss / 多形態生物）。取消 = 一直用同一組招式與倍率。")]
    public bool usePhases = false;

    [Tooltip("階段清單。由上到下依序檢查觸發條件，成立就切過去（不會往回退）。")]
    public List<UnitPhaseDefinition> phases = new List<UnitPhaseDefinition>();

    #endregion

    #region 查詢輔助

    /// <summary>依名稱取得狀態；找不到回傳 null。</summary>
    public UnitStateDefinition FindState(string name)
    {
        if (states == null || string.IsNullOrEmpty(name)) return null;

        foreach (var state in states)
            if (state != null && state.stateName == name) return state;

        return null;
    }

    /// <summary>取得進入點狀態（指定的名稱找不到時退回清單第一個）。</summary>
    public UnitStateDefinition GetEntryState()
    {
        var entry = FindState(entryStateName);
        if (entry != null) return entry;

        if (states == null) return null;
        foreach (var state in states)
            if (state != null) return state;

        return null;
    }

    /// <summary>依名稱取得能力；找不到回傳 null。</summary>
    public UnitAbilityDefinition FindAbility(string name)
    {
        if (abilities == null || string.IsNullOrEmpty(name)) return null;

        foreach (var ability in abilities)
            if (ability != null && ability.abilityName == name) return ability;

        return null;
    }

    /// <summary>依名稱取得動畫定義；找不到回傳 null。</summary>
    public SpriteSequenceClip FindClip(string clipName)
    {
        if (animationClips == null || string.IsNullOrEmpty(clipName)) return null;

        foreach (var clip in animationClips)
            if (clip != null && clip.clipName == clipName) return clip;

        return null;
    }

    /// <summary>動畫在清單中的索引（AnimatorController 模式用它切換動畫狀態）；找不到回傳 -1。</summary>
    public int GetClipIndex(string clipName)
    {
        if (animationClips == null || string.IsNullOrEmpty(clipName)) return -1;

        for (int i = 0; i < animationClips.Count; i++)
            if (animationClips[i] != null && animationClips[i].clipName == clipName) return i;

        return -1;
    }

    /// <summary>某段動畫播完一輪的秒數；沒有這段動畫或沒有幀時回傳 0。</summary>
    public float GetClipDuration(string clipName)
    {
        var clip = FindClip(clipName);
        return clip != null ? clip.Duration : 0f;
    }

    /// <summary>是否至少有一段動畫已經填了序列圖（編輯器用來決定要不要保留佔位外觀）。</summary>
    public bool HasAnyFrames()
    {
        if (animationClips == null) return false;

        foreach (var clip in animationClips)
            if (clip != null && clip.HasFrames) return true;

        return false;
    }

    /// <summary>目前狀態機與能力總共引用到的動畫名稱（不重複，依出現順序）。</summary>
    public List<string> CollectUsedClipNames()
    {
        var result = new List<string>();

        void Add(string name)
        {
            if (string.IsNullOrEmpty(name)) return;
            if (!result.Contains(name)) result.Add(name);
        }

        Add(defaultClipName);

        if (states != null)
            foreach (var state in states)
                if (state != null) Add(state.clipName);

        if (abilities != null)
        {
            foreach (var ability in abilities)
            {
                if (ability == null) continue;
                if (ability.windup != null) Add(ability.windup.clipName);
                if (ability.active != null) Add(ability.active.clipName);
                if (ability.recover != null) Add(ability.recover.clipName);
            }
        }

        return result;
    }

    /// <summary>
    /// 把狀態機與能力引用到、但動畫清單裡還沒有的動畫名稱補成空欄位
    /// （已存在的同名動畫不會被動到，使用者已填的序列圖不會遺失）。
    /// </summary>
    /// <returns>實際補了幾段。</returns>
    [ContextMenu("補齊狀態機 / 能力用到的動畫欄位")]
    public int EnsureAnimationClipSlots()
    {
        if (animationClips == null) animationClips = new List<SpriteSequenceClip>();

        int added = 0;
        foreach (string clipName in CollectUsedClipNames())
        {
            if (FindClip(clipName) != null) continue;

            // 待機 / 移動類的動畫預設循環，招式 / 受擊 / 死亡預設播一次
            bool loop = clipName.Contains("Idle") || clipName.Contains("Walk") ||
                        clipName.Contains("Fly") || clipName.Contains("Run") || clipName.Contains("Move");

            animationClips.Add(new SpriteSequenceClip
            {
                clipName = clipName,
                frames = new Sprite[0],
                frameRate = 10f,
                loop = loop,
                holdLastFrame = true,
            });
            added++;
        }

        return added;
    }

    #endregion

    #region 檢查

    /// <summary>
    /// 檢查設定表有沒有做不出來的地方（名稱打錯、指到不存在的狀態 / 能力…）。
    /// 生物編輯器的「產出與檢查」分頁會顯示結果；訊息以「錯誤：」開頭代表遊戲會實際出問題。
    /// </summary>
    public List<string> Validate()
    {
        var problems = new List<string>();

        // ---- 狀態 ----
        if (states == null || states.Count == 0)
        {
            problems.Add("錯誤：沒有任何狀態，這隻生物不會有任何行為。");
        }
        else
        {
            var seen = new HashSet<string>();
            foreach (var state in states)
            {
                if (state == null) continue;

                if (string.IsNullOrEmpty(state.stateName))
                    problems.Add("錯誤：有狀態沒有取名字，轉場無法指到它。");
                else if (!seen.Add(state.stateName))
                    problems.Add("錯誤：狀態名稱重複「" + state.stateName + "」，只有第一個會被使用。");

                if (state.behaviour == UnitStateBehaviour.UseAbility && !state.pickAbilityFromPhase)
                {
                    if (string.IsNullOrEmpty(state.abilityName))
                        problems.Add("錯誤：狀態「" + state.stateName + "」是施放能力，但沒有指定要用哪一招。");
                    else if (FindAbility(state.abilityName) == null)
                        problems.Add("錯誤：狀態「" + state.stateName + "」指定的能力「" + state.abilityName + "」不存在。");
                }

                if (!string.IsNullOrEmpty(state.clipName) && FindClip(state.clipName) == null)
                    problems.Add("提醒：狀態「" + state.stateName + "」用到的動畫「" + state.clipName + "」不在動畫清單裡。");

                if (state.transitions != null)
                {
                    foreach (var transition in state.transitions)
                    {
                        if (transition == null) continue;

                        if (string.IsNullOrEmpty(transition.targetStateName))
                            problems.Add("錯誤：狀態「" + state.stateName + "」有一條轉場沒有指定目標狀態。");
                        else if (FindState(transition.targetStateName) == null)
                            problems.Add("錯誤：狀態「" + state.stateName + "」的轉場指到不存在的狀態「" +
                                         transition.targetStateName + "」。");

                        if (transition.condition == UnitTransitionCondition.AbilityReady &&
                            !string.IsNullOrEmpty(transition.abilityName) &&
                            FindAbility(transition.abilityName) == null)
                            problems.Add("錯誤：狀態「" + state.stateName + "」的轉場檢查不存在的能力「" +
                                         transition.abilityName + "」。");
                    }
                }

                if (state.behaviour != UnitStateBehaviour.Dead &&
                    state.durationSource == UnitDurationSource.Infinite &&
                    (state.transitions == null || state.transitions.Count == 0))
                    problems.Add("提醒：狀態「" + state.stateName + "」不會自己結束、也沒有任何轉場，會永遠卡在這裡。");
            }

            if (GetEntryState() == null)
                problems.Add("錯誤：找不到進入點狀態。");

            if (staggerTime > 0f && !string.IsNullOrEmpty(hurtStateName) && FindState(hurtStateName) == null)
                problems.Add("錯誤：受擊狀態「" + hurtStateName + "」不存在（被打到時會沒有反應）。");

            if (!string.IsNullOrEmpty(deathStateName) && FindState(deathStateName) == null)
                problems.Add("錯誤：死亡狀態「" + deathStateName + "」不存在。");
        }

        // ---- 能力 ----
        if (abilities != null)
        {
            var seenAbility = new HashSet<string>();
            foreach (var ability in abilities)
            {
                if (ability == null) continue;

                if (string.IsNullOrEmpty(ability.abilityName))
                    problems.Add("錯誤：有能力沒有取名字，狀態與階段無法指到它。");
                else if (!seenAbility.Add(ability.abilityName))
                    problems.Add("錯誤：能力名稱重複「" + ability.abilityName + "」，只有第一個會被使用。");

                if (ability.maxRange < ability.minRange)
                    problems.Add("錯誤：能力「" + ability.abilityName + "」的最大使用距離小於最小使用距離，永遠不會被觸發。");

                if (ability.kind == UnitAbilityKind.Projectile && ability.projectilePrefab == null)
                    problems.Add("錯誤：能力「" + ability.abilityName + "」是遠程投射，但沒有指定投射物 Prefab。");

                if (ability.kind == UnitAbilityKind.Summon && ability.summonPrefab == null)
                    problems.Add("錯誤：能力「" + ability.abilityName + "」是召喚，但沒有指定要召喚的 Prefab。");

                if (ability.requireGrounded && locomotion == UnitLocomotionMode.Flyer)
                    problems.Add("提醒：能力「" + ability.abilityName + "」要求站在地面，但這是飛行生物，可能永遠不會出招。");

                if (ability.dealsDamage && ability.damage <= 0)
                    problems.Add("提醒：能力「" + ability.abilityName + "」會開判定但傷害是 0。");
            }
        }

        // ---- 階段 ----
        if (usePhases)
        {
            if (phases == null || phases.Count == 0)
            {
                problems.Add("錯誤：啟用了階段系統但沒有任何階段。");
            }
            else
            {
                foreach (var phase in phases)
                {
                    if (phase == null) continue;

                    if (!string.IsNullOrEmpty(phase.enterStateName) && FindState(phase.enterStateName) == null)
                        problems.Add("錯誤：階段「" + phase.phaseName + "」的進場狀態「" +
                                     phase.enterStateName + "」不存在。");

                    if (phase.abilityNames == null) continue;
                    foreach (string abilityName in phase.abilityNames)
                        if (FindAbility(abilityName) == null)
                            problems.Add("錯誤：階段「" + phase.phaseName + "」的招式表裡有不存在的能力「" +
                                         abilityName + "」。");
                }
            }
        }

        // ---- 動畫 ----
        if (animationClips != null)
        {
            var seenClip = new HashSet<string>();
            foreach (var clip in animationClips)
            {
                if (clip == null || string.IsNullOrEmpty(clip.clipName)) continue;
                if (!seenClip.Add(clip.clipName))
                    problems.Add("錯誤：動畫名稱重複「" + clip.clipName + "」，只有第一個會被使用。");
            }

            if (!HasAnyFrames())
                problems.Add("提醒：還沒有填任何序列圖，遊戲中會維持佔位外觀（行為仍然正常）。");
        }

        // ---- 感知 ----
        if (loseRange < detectRange)
            problems.Add("提醒：脫離距離比偵測距離短，目標會在邊界反覆被發現 / 跟丟。");

        return problems;
    }

    #endregion
}
