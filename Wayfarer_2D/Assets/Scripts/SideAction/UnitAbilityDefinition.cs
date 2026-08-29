using System;
using Assets.Scripts.SideAction;
using UnityEngine;

/// <summary>
/// 能力的一個階段（前搖 / 判定 / 後搖）：播哪段動畫、持續多久、這段期間怎麼移動。
/// 招式的重量感就是靠這三段做出來的 —— 前搖微微後撤（拉弓）、判定往前撲、後搖煞停不動，
/// 玩家才讀得出招、有機會反應。
/// </summary>
[Serializable]
public class UnitAbilityPhase
{
    [Tooltip("這個階段播放的動畫名稱（對應設定表的動畫清單）。留空 = 維持前一段動畫。")]
    public string clipName = "";

    [Tooltip("階段長度的決定方式。動畫畫好後改成「動畫長度」，時間點就會完全對上畫面。")]
    public UnitDurationSource durationSource = UnitDurationSource.Fixed;

    [Tooltip("階段秒數（來源為固定秒數時生效；找不到動畫時也會退回這個值）。設 0 = 略過這個階段。")]
    [Min(0f)] public float duration = 0.2f;

    [Tooltip("這個階段的移動方式。")]
    public UnitMoveIntent move = UnitMoveIntent.Hold;

    [Tooltip("這個階段的移動速度（單位 / 秒）。移動方式為「煞停」或「不干涉」時無效。\n" +
             "跳撲時：X 用這個速度，向上初速用下面的跳撲高度速度。")]
    [Min(0f)] public float moveSpeed = 0f;

    [Tooltip("跳撲（LeapTowardTarget）的向上初速度。其他移動方式無效。")]
    [Min(0f)] public float leapUpSpeed = 7f;

    /// <summary>算出這個階段實際要持續幾秒（clipDuration = 對應動畫一輪的長度，0 代表沒有該動畫）。</summary>
    public float ResolveDuration(float clipDuration)
    {
        if (durationSource == UnitDurationSource.FromClip && clipDuration > 0.0001f) return clipDuration;
        return Mathf.Max(duration, 0f);
    }
}

/// <summary>
/// 一個能力（招式）的完整定義：AI 什麼時候想用、三階段的節奏與位移、判定範圍與傷害，
/// 以及投射物 / 召喚 / 增益 / 治療等各類型專屬的參數。
///
/// 可用性沿用專案既有的三態功能開關（啟用 / 停用 / 條件解鎖），
/// 所以同一隻生物可以先鎖住幾招，等劇情旗標或關卡條件觸發後才放出來
/// （執行時呼叫 UnitBrain.UnlockAbilityByCondition(條件代號)）。
/// </summary>
[Serializable]
public class UnitAbilityDefinition
{
    [Header("基本")]
    [Tooltip("能力名稱。狀態與 Boss 階段靠名稱指定招式，同一份設定表內不可重複。")]
    public string abilityName = "New Ability";

    [Tooltip("能力類型：決定判定生效那一瞬間會發生什麼事（開判定框 / 生成投射物 / 召喚 / 增益 / 治療）。")]
    public UnitAbilityKind kind = UnitAbilityKind.MeleeStrike;

    [Tooltip("可用性：啟用（一開始就會用）/ 停用（永遠不會用）/ 條件解鎖（觸發條件後才會用）。")]
    public AbilityAvailability availability = AbilityAvailability.Enabled;

    [Tooltip("條件解鎖用的條件代號。執行時呼叫 UnitBrain.UnlockAbilityByCondition(此代號) 即解鎖，\n" +
             "可對應劇情旗標、關卡事件、Boss 階段演出。")]
    public string unlockConditionId = "";

    [Header("AI 使用條件")]
    [Tooltip("最小使用距離：目標比這個近就不出這招（遠程招式不希望貼身用）。")]
    [Min(0f)] public float minRange = 0f;

    [Tooltip("最大使用距離：目標比這個遠就不出這招。")]
    [Min(0.1f)] public float maxRange = 2f;

    [Tooltip("垂直可用範圍：與目標的高低差超過這個值就不出這招（玩家跳太高時不會對空亂揮）。")]
    [Min(0.1f)] public float verticalRange = 1.5f;

    [Tooltip("冷卻秒數（從整套招式收招結束開始算）。")]
    [Min(0f)] public float cooldown = 2f;

    [Tooltip("進場後第一次可以使用前要等的秒數（避免一出場就開大絕）。")]
    [Min(0f)] public float initialCooldown = 0.5f;

    [Tooltip("勾選 = 只有站在地面上才會出這招（飛行生物請取消）。")]
    public bool requireGrounded = true;

    [Tooltip("勾選 = 需要對目標有視線（中間沒有地形擋住）才會出這招。")]
    public bool requireLineOfSight = false;

    [Tooltip("隨機挑招時的權重（Boss 階段的攻擊模式用）。越大越常出現；0 = 隨機時不會被挑到。")]
    [Min(0f)] public float weight = 1f;

    [Header("節奏（前搖 → 判定 → 後搖）")]
    [Tooltip("第 1 段：前搖（預備動作）。玩家用來讀招的時間，太短會變成無法反應的偷襲。")]
    public UnitAbilityPhase windup = new UnitAbilityPhase
    {
        clipName = "", durationSource = UnitDurationSource.Fixed, duration = 0.25f,
        move = UnitMoveIntent.Hold, moveSpeed = 0f,
    };

    [Tooltip("第 2 段：判定（招式真正生效的階段）。")]
    public UnitAbilityPhase active = new UnitAbilityPhase
    {
        clipName = "", durationSource = UnitDurationSource.Fixed, duration = 0.2f,
        move = UnitMoveIntent.Forward, moveSpeed = 4f,
    };

    [Tooltip("第 3 段：後搖（收招硬直）。這是玩家的反擊空檔，越長越好打。")]
    public UnitAbilityPhase recover = new UnitAbilityPhase
    {
        clipName = "", durationSource = UnitDurationSource.Fixed, duration = 0.35f,
        move = UnitMoveIntent.Hold, moveSpeed = 0f,
    };

    [Tooltip("勾選 = 出招瞬間先轉身面對目標。")]
    public bool faceTargetOnStart = true;

    [Tooltip("勾選 = 整套招式期間鎖住面向（撲出去途中不回頭，玩家繞背就能閃掉）。")]
    public bool lockFacingDuringAbility = true;

    [Tooltip("勾選 = 施放途中被打會被中斷（判定立刻關閉）。取消 = 這招有霸體。")]
    public bool interruptible = true;

    [Header("傷害判定")]
    [Tooltip("勾選 = 這招會開傷害判定。純增益 / 治療 / 召喚的招式請取消。")]
    public bool dealsDamage = true;

    [Tooltip("判定形狀。")]
    public UnitHitboxShape hitboxShape = UnitHitboxShape.Box;

    [Tooltip("判定框大小（圓形只用 X 當半徑；方形是寬 / 高）。")]
    public Vector2 hitboxSize = new Vector2(1.2f, 1.0f);

    [Tooltip("判定框相對身體的位置（X 是「面向前方」的距離，會自動跟著面向鏡射；Y 從腳底往上算）。")]
    public Vector2 hitboxOffset = new Vector2(0.9f, 0.9f);

    [Tooltip("從判定階段開始算，過多久才真的打開判定（讓拳腳先伸出去才會打到人）。")]
    [Min(0f)] public float hitDelay = 0.02f;

    [Tooltip("判定持續的秒數。")]
    [Min(0.01f)] public float hitDuration = 0.12f;

    [Tooltip("命中造成的傷害值（Boss 階段的傷害倍率會再乘上去）。")]
    [Min(0)] public int damage = 1;

    [Tooltip("擊退的水平速度（沿命中方向）。")]
    [Min(0f)] public float knockbackSpeed = 6f;

    [Tooltip("擊退的向上速度（讓被打的人稍微飛起來）。")]
    [Min(0f)] public float knockbackUpSpeed = 3f;

    [Tooltip("勾選 = 判定期間可重複命中同一個目標（持續傷害的光束 / 旋轉攻擊）。")]
    public bool multiHit = false;

    [Tooltip("可重複命中時，同一個目標兩次受傷之間的間隔秒數。")]
    [Min(0.02f)] public float multiHitInterval = 0.25f;

    [Header("投射物（類型 = 遠程投射 時使用）")]
    [Tooltip("投射物 Prefab。建議沿用專案既有的 Assets/Prefabs/SideAction/Projectile.prefab，或任何有 Rigidbody2D 的物件。")]
    public GameObject projectilePrefab;

    [Tooltip("投射物生成點相對身體的位置（X 會跟著面向鏡射，Y 從腳底往上算）。")]
    public Vector2 projectileSpawnOffset = new Vector2(0.6f, 1.0f);

    [Tooltip("投射物的初速度（水平方向）。")]
    [Min(0f)] public float projectileSpeed = 10f;

    [Tooltip("投射物的向上初速度（>0 會變成拋物線）。")]
    public float projectileUpSpeed = 0f;

    [Tooltip("一次發射幾發。")]
    [Min(1)] public int projectileCount = 1;

    [Tooltip("多發時的散射角度（度）。0 = 全部同方向。")]
    [Min(0f)] public float projectileSpreadAngle = 10f;

    [Tooltip("多發時的發射間隔秒數（0 = 同時射出；>0 = 連發）。")]
    [Min(0f)] public float projectileInterval = 0.08f;

    [Tooltip("勾選 = 朝目標的實際方向射（含仰角）；取消 = 只朝面向的水平方向射。")]
    public bool aimAtTarget = true;

    [Header("召喚（類型 = 召喚 時使用）")]
    [Tooltip("要召喚出來的 Prefab（小怪 / 分身 / 陷阱）。")]
    public GameObject summonPrefab;

    [Tooltip("召喚數量。")]
    [Min(1)] public int summonCount = 1;

    [Tooltip("召喚位置相對身體的偏移（X 跟著面向鏡射，Y 從腳底往上算）。")]
    public Vector2 summonOffset = new Vector2(1.5f, 0.2f);

    [Tooltip("多隻時左右散開的間距。")]
    [Min(0f)] public float summonSpread = 1.5f;

    [Header("增益 / 治療（類型 = 自我增益 / 治療 時使用）")]
    [Tooltip("增益持續秒數。")]
    [Min(0f)] public float buffDuration = 5f;

    [Tooltip("增益期間的移動速度倍率。")]
    [Min(0.1f)] public float buffMoveMultiplier = 1.3f;

    [Tooltip("增益期間的傷害倍率。")]
    [Min(0.1f)] public float buffDamageMultiplier = 1.3f;

    [Tooltip("治療回復的生命值。")]
    [Min(0)] public int healAmount = 2;

    [Header("表現")]
    [Tooltip("判定生效瞬間生成的特效 Prefab（可留空）。生成在判定框中心，不會自動銷毀請自行在 Prefab 上處理。")]
    public GameObject effectPrefab;

    /// <summary>是否為一開始就能用（沒有被停用、也不需要條件解鎖）。</summary>
    public bool InnatelyEnabled => availability == AbilityAvailability.Enabled;

    /// <summary>是否為條件解鎖的招式。</summary>
    public bool IsConditional => availability == AbilityAvailability.LockedUntilCondition;

    /// <summary>目標在這一招的可用距離內嗎（dx / dy 為與目標的水平 / 垂直距離絕對值）。</summary>
    public bool InRange(float dx, float dy)
    {
        return dx >= minRange && dx <= maxRange && dy <= verticalRange;
    }
}
