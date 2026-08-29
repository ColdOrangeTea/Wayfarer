using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 序列圖敵人參數設定表（ScriptableObject）：集中管理移動、偵測 AI、四階段攻擊、
/// 受擊 / 死亡與 2D 序列圖動畫，讓企劃與美術不需要改程式碼就能調出一隻新的怪。
/// 由 Assets 右鍵 → Create → SideAction → 序列圖敵人參數設定表 建立，
/// 或執行 Tools → SideAction → 生成 序列圖敵人 自動產生。
///
/// 設計概念：
///   - 移動是單一 Rigidbody2D（不是布娃娃），走路 / 攻擊的表現完全交給 2D 序列圖，
///     所以動作看起來乾淨俐落、時間點精準，適合需要「看得懂預備動作」的敵人。
///   - 攻擊刻意拆成四段：煞停蓄力 → 微微後撤 → 往前撲擊 → 收招，
///     每一段各有秒數與各自的序列圖動畫，玩家能從後撤那一下讀出攻擊即將到來。
///
/// 動畫名稱請沿用本檔案的 Clip* 常數（Idle / Walk / Attack_Anticipate / Attack_Backstep /
/// Attack_Lunge / Attack_Recover / Hurt / Dead）；沒做的動畫會自動退回相近的那一段，不會出錯。
/// </summary>
[CreateAssetMenu(fileName = "SpriteEnemyConfig", menuName = "SideAction/序列圖敵人參數設定表 (SpriteEnemyConfigData)")]
public class SpriteEnemyConfigData : ScriptableObject
{
    #region 動畫名稱常數（控制器與 Editor 工具共用）

    public const string ClipIdle = "Idle";
    public const string ClipWalk = "Walk";
    public const string ClipAttackAnticipate = "Attack_Anticipate";
    public const string ClipAttackBackstep = "Attack_Backstep";
    public const string ClipAttackLunge = "Attack_Lunge";
    public const string ClipAttackRecover = "Attack_Recover";
    public const string ClipHurt = "Hurt";
    public const string ClipDead = "Dead";

    /// <summary>一隻完整的敵人建議準備的動畫（缺哪一段都能跑，只是表現會退回相近的動畫）。</summary>
    public static readonly string[] ExpectedClipNames =
    {
        ClipIdle, ClipWalk,
        ClipAttackAnticipate, ClipAttackBackstep, ClipAttackLunge, ClipAttackRecover,
        ClipHurt, ClipDead,
    };

    #endregion

    [Header("移動")]
    [Tooltip("巡邏時的走路速度（單位 / 秒）。")]
    [Min(0f)] public float patrolSpeed = 1.6f;

    [Tooltip("追擊玩家時的移動速度（單位 / 秒）。通常比巡邏快。")]
    [Min(0f)] public float chaseSpeed = 3.0f;

    [Tooltip("水平加減速度（單位 / 秒²）。越大起步 / 煞車越乾脆，越小越有重量感。")]
    [Min(0.1f)] public float acceleration = 26f;

    [Tooltip("最大下落速度（避免從高處落下時穿透地形）。")]
    [Min(1f)] public float maxFallSpeed = 18f;

    [Tooltip("重力倍率（由控制器在 Awake 寫進 Rigidbody2D，改這裡就能整批調整落下手感）。")]
    [Min(0f)] public float gravityScale = 3.5f;

    [Header("偵測 / AI")]
    [Tooltip("水平偵測距離：玩家進入此範圍就開始追擊。")]
    [Min(0f)] public float detectRange = 8f;

    [Tooltip("水平脫離距離：玩家超出此範圍就放棄追擊（比偵測距離大 = 遲滯，避免在邊界反覆切換）。")]
    [Min(0f)] public float loseRange = 11f;

    [Tooltip("垂直偵測距離：高低差超過此值就看不到玩家。")]
    [Min(0f)] public float verticalDetectRange = 3.2f;

    [Tooltip("勾選 = 只看得到面向那一側的玩家（背後偷襲不會被發現）。")]
    public bool requireFacingToDetect = false;

    [Tooltip("巡邏範圍：以出生點為中心來回走動的半徑。設 0 = 站在原地不巡邏。")]
    [Min(0f)] public float patrolRange = 4f;

    [Tooltip("走到巡邏邊界 / 撞牆 / 走到平台邊緣後，停下來轉身前的秒數。")]
    [Min(0f)] public float patrolPauseTime = 1.0f;

    [Header("地形偵測（避免走出平台或推牆）")]
    [Tooltip("前方地面探測點往前伸出的距離（從身體前緣再往外多少）。")]
    [Min(0f)] public float edgeProbeForward = 0.30f;

    [Tooltip("前方地面探測的向下深度。這個深度內沒有地面 = 前面是懸崖。")]
    [Min(0.05f)] public float edgeProbeDepth = 0.70f;

    [Tooltip("前方牆壁探測距離（從身體前緣往前）。")]
    [Min(0f)] public float wallProbeDistance = 0.18f;

    [Tooltip("勾選 = 走到平台邊緣會停下 / 轉身（不會自己跳崖）。取消 = 追玩家追到掉下去。")]
    public bool stopAtEdge = true;

    [Header("攻擊 — 觸發條件")]
    [Tooltip("進入攻擊的水平距離。")]
    [Min(0.1f)] public float attackRange = 1.7f;

    [Tooltip("進入攻擊的垂直高低差上限（玩家跳太高時不會亂揮）。")]
    [Min(0.1f)] public float attackVerticalRange = 1.3f;

    [Tooltip("兩次攻擊之間的冷卻秒數（從收招結束開始算）。")]
    [Min(0f)] public float attackCooldown = 1.5f;

    [Tooltip("勾選 = 只有站在地面上才會發動攻擊。")]
    public bool requireGroundedToAttack = true;

    [Header("攻擊 — 第 1 階段：煞停蓄力（停在原地）")]
    [Tooltip("停在原地的秒數。這是玩家用來讀招的時間，太短會變成無法反應的偷襲。")]
    [Min(0f)] public float anticipateTime = 0.22f;

    [Header("攻擊 — 第 2 階段：微微後撤（拉弓）")]
    [Tooltip("往後退開的距離（世界單位）。刻意設小，只是「微微」往後拉一下。")]
    [Min(0f)] public float backstepDistance = 0.35f;

    [Tooltip("後撤所花的秒數。實際後退速度 = 後撤距離 ÷ 這個秒數。")]
    [Min(0.01f)] public float backstepTime = 0.16f;

    [Header("攻擊 — 第 3 階段：往前撲擊（判定生效）")]
    [Tooltip("往前撲的速度（單位 / 秒）。")]
    [Min(0f)] public float lungeSpeed = 8.5f;

    [Tooltip("往前撲的持續秒數。實際撲擊距離 ≈ 撲擊速度 × 這個秒數（撞牆會提早停）。")]
    [Min(0.01f)] public float lungeTime = 0.20f;

    [Tooltip("從開始往前撲算起，過多久才打開傷害判定（讓拳腳先伸出去才會打到人）。")]
    [Min(0f)] public float hitWindowDelay = 0.04f;

    [Tooltip("傷害判定持續的秒數。")]
    [Min(0.01f)] public float hitWindowTime = 0.14f;

    [Header("攻擊 — 第 4 階段：收招後搖")]
    [Tooltip("收招硬直的秒數。這是玩家的反擊空檔，越長越好打。")]
    [Min(0f)] public float recoverTime = 0.35f;

    [Header("攻擊 — 時間來源")]
    [Tooltip("勾選 = 四個階段的長度改用對應序列圖動畫的實際長度（幀數 ÷ 幀率），" +
             "缺該段動畫時自動退回上面設定的秒數。美術把動畫畫完後勾起來，時間點就會完全對上畫面。")]
    public bool attackPhaseTimeFromClip = false;

    [Header("受擊 / 死亡")]
    [Tooltip("受擊硬直的秒數（這段時間不移動也不能攻擊）。設 0 = 不會被打斷（霸體）。")]
    [Min(0f)] public float staggerTime = 0.28f;

    [Tooltip("勾選 = 攻擊動作進行中被打會被中斷（判定立刻關閉）。取消 = 攻擊中有霸體。")]
    public bool attackInterruptedByDamage = true;

    [Tooltip("死亡後屍體的線性阻力（越大越快停下來，不會一直滑）。")]
    [Min(0f)] public float corpseLinearDrag = 6f;

    [Tooltip("死亡後多久銷毀屍體（秒）。負值 = 永遠留在場上。")]
    public float corpseDestroyDelay = 4f;

    [Header("外觀（2D 序列圖）")]
    [Tooltip("序列圖原始的朝向。取消勾選 = 圖是面向左邊畫的（控制器會自動反過來翻轉）。")]
    public bool spriteFacesRight = true;

    [Tooltip("角色在世界中的顯示高度（單位）。Editor 工具用它換算顯示物件的縮放。")]
    [Min(0.1f)] public float visualHeight = 1.7f;

    [Tooltip("勾選 = 走路動畫的播放速度跟著實際移動速度變化（走得快腳步就快）。")]
    public bool walkAnimFollowsSpeed = true;

    [Tooltip("走路動畫速度倍率的上下限（僅在上面勾選時生效）。")]
    public Vector2 walkAnimSpeedRange = new Vector2(0.6f, 1.8f);

    [Tooltip("這隻敵人的所有序列圖動畫。名稱請用 Idle / Walk / Attack_Anticipate / Attack_Backstep / " +
             "Attack_Lunge / Attack_Recover / Hurt / Dead；缺的動畫會自動退回相近的那一段。\n" +
             "在此 Inspector 直接把序列圖拖進各段動畫的 frames 即可。")]
    public List<SpriteSequenceClip> animationClips = new List<SpriteSequenceClip>();

    /// <summary>
    /// 補齊八段建議動畫的空欄位（已存在的同名動畫不會被動到，使用者的內容不會遺失）。
    /// Editor 工具產生設定表時會呼叫；也可以在 Inspector 右上角選單手動執行。
    /// </summary>
    [ContextMenu("補齊建議的動畫欄位")]
    public void EnsureAnimationClipSlots()
    {
        if (animationClips == null) animationClips = new List<SpriteSequenceClip>();

        foreach (string clipName in ExpectedClipNames)
        {
            if (FindClip(clipName) != null) continue;

            bool loop = clipName == ClipIdle || clipName == ClipWalk;
            animationClips.Add(new SpriteSequenceClip
            {
                clipName = clipName,
                frames = new Sprite[0],
                frameRate = clipName == ClipWalk ? 10f : 12f,
                loop = loop,
                holdLastFrame = true,
            });
        }
    }

    /// <summary>依名稱取得動畫定義；找不到時回傳 null。</summary>
    public SpriteSequenceClip FindClip(string clipName)
    {
        if (animationClips == null || string.IsNullOrEmpty(clipName)) return null;

        foreach (var clip in animationClips)
            if (clip != null && clip.clipName == clipName) return clip;

        return null;
    }

    /// <summary>是否至少有一段動畫已經填了序列圖（Editor 工具用來決定要不要保留佔位外觀）。</summary>
    public bool HasAnyFrames()
    {
        if (animationClips == null) return false;

        foreach (var clip in animationClips)
            if (clip != null && clip.HasFrames) return true;

        return false;
    }
}
