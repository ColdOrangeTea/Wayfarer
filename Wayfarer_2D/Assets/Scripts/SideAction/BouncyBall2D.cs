using System.Collections.Generic;
using Assets.Scripts.SideAction;
using UnityEngine;
using UnityEngine.Events;

/// <summary>
/// 彈力球：一顆可以隨便撞、隨便滾的物理球體。
/// 把 BouncyBallConfigData 上的大小 / 重量 / 彈力 / 摩擦 / 阻力 / 顏色一次套進
/// Rigidbody2D、CircleCollider2D 與外觀子物件，讓調參集中在設定表，不必逐顆球手改。
///
/// 設計重點：
///   - 根物件不縮放（localScale 永遠 1），大小改的是 CircleCollider2D.radius，
///     外觀交給子物件 Visual 去縮放 —— 物理才會精準，也方便日後把 Visual 換成美術圖或動畫。
///   - 大小與重量連動（設定表選 ByDensity 時）：大球自動變重，撞擊推擠符合直覺。
///   - 彈跳與踩踏並存：平時靠「最低彈跳保證」彈得又輕又久；有人踩到球的上半部時，
///     只夾住對方的回彈速度（不然這麼彈的球會把人彈上天，連踩一下都做不到），
///     球本身仍是自由的動態剛體 —— 會被踩開、滾走，站不站得穩看玩家自己。
///     想要更像平台就打開設定表的「站穩輔助」（穩定化 / 加重 / 站立吸附），預設全關。
///   - 彈力優先用設定表指定的共用材質；單顆球用「個別覆寫」改了彈力時，
///     Play 中會自動改用一份依數值快取的暫存材質（相同數值的球共用同一份，不會爆量）。
///   - 編輯器內改參數會即時反映到場景上的球（OnValidate）。
///
/// 對外接口：ApplyConfig / Randomize / SetRadius / SetMass / SetBounciness / Kick / onImpact 事件。
/// </summary>
[RequireComponent(typeof(Rigidbody2D), typeof(CircleCollider2D))]
[DisallowMultipleComponent]
public class BouncyBall2D : MonoBehaviour
{
    /// <summary>撞擊事件：帶出撞到的球、碰撞資訊與相對撞擊速度（可接音效、特效、計分）。</summary>
    [System.Serializable]
    public class BallImpactEvent : UnityEvent<BouncyBall2D, Collision2D, float> { }

    [Header("參數來源")]
    [Tooltip("彈力球參數設定表。沒有指定時會沿用元件上目前的設定（不會報錯，但調參就失效了）。")]
    [SerializeField] private BouncyBallConfigData config;

    [Header("外觀接口（留空會自動從子物件找）")]
    [Tooltip("外觀子物件的 Transform：大小由這裡縮放，根物件本身不縮放。可換成任何美術物件。")]
    [SerializeField] private Transform visualRoot;

    [Tooltip("外觀的 SpriteRenderer（顏色與圖片來源）。")]
    [SerializeField] private SpriteRenderer spriteRenderer;

    [Header("個別覆寫（負值 = 沿用設定表）")]
    [Tooltip("只改這顆球的半徑。負值 = 用設定表的 radius。")]
    [SerializeField] private float radiusOverride = -1f;

    [Tooltip("只改這顆球的質量。負值 = 依設定表的重量模式換算。")]
    [SerializeField] private float massOverride = -1f;

    [Tooltip("只改這顆球的彈力（0~1）。負值 = 用設定表的 bounciness。")]
    [SerializeField] private float bouncinessOverride = -1f;

    [Tooltip("勾選後改用下面的顏色，不理會設定表的配色方式。")]
    [SerializeField] private bool overrideColor = false;

    [Tooltip("個別指定的顏色。")]
    [SerializeField] private Color colorOverride = Color.white;

    [Tooltip("啟動時依設定表的隨機範圍抽一次大小與顏色（球池生成器會自行呼叫，手動擺在場景上的球才需要勾）。")]
    [SerializeField] private bool randomizeOnAwake = false;

    [Header("事件接口")]
    [Tooltip("撞擊速度超過設定表 minImpactSpeed 時觸發（可接音效 / 特效 / 計分）。")]
    [SerializeField] private BallImpactEvent onImpact = new BallImpactEvent();

    private Rigidbody2D rb;
    private CircleCollider2D circle;
    private bool warnedNoConfig;   // 缺設定表只警告一次，避免大量球洗版 Console
    private bool warnedNoSprite;

    // 踩踏狀態：碰撞回呼中登記，下一個物理步消化後清空
    private readonly List<Rigidbody2D> riders = new List<Rigidbody2D>();
    private float baseMass = 1f;      // 沒被踩時的質量（被踩時會暫時加重）
    private bool rideMassApplied;     // 目前是否套著「被踩加重」

    /// <summary>依數值快取的暫存物理材質（相同彈力 / 摩擦的球共用一份，避免每顆球都 new 一個）。</summary>
    private static readonly Dictionary<int, PhysicsMaterial2D> RuntimeMaterials = new Dictionary<int, PhysicsMaterial2D>();

    /// <summary>目前生效的半徑（世界單位）。</summary>
    public float Radius => circle != null ? circle.radius : ResolveRadius();

    /// <summary>目前生效的參數設定表（可能為 null）。</summary>
    public BouncyBallConfigData Config => config;

    /// <summary>這顆球的剛體（外部要施力時用）。</summary>
    public Rigidbody2D Body
    {
        get
        {
            if (rb == null) rb = GetComponent<Rigidbody2D>();
            return rb;
        }
    }

    /// <summary>撞擊事件（程式端要動態掛監聽時用）。</summary>
    public BallImpactEvent OnImpact => onImpact;

    /// <summary>
    /// 目前是否有人踩在球上（上一個物理步的判定結果）。
    /// 註：只有「站穩輔助」開著時才會追蹤踩踏者，全關時一律回傳 false。
    /// </summary>
    public bool IsRidden => riders.Count > 0;

    private void Awake()
    {
        CacheComponents();
        if (randomizeOnAwake) Randomize();
        else ApplyConfig();
    }

    private void FixedUpdate()
    {
        if (config == null || rb == null) { riders.Clear(); return; }

        // ---- 踩踏：把上一個物理步登記到的踩踏者消化掉 ----
        bool ridden = config.standable && riders.Count > 0;
        if (ridden) StabilizeForRiders();
        ApplyRideMass(ridden);
        riders.Clear();

        // 速度上限：避免被連續撞擊或爆炸推力加速到穿透地形
        if (config.maxSpeed > 0f)
        {
            float speed = rb.velocity.magnitude;
            if (speed > config.maxSpeed) rb.velocity = rb.velocity * (config.maxSpeed / speed);
        }

        if (config.maxAngularSpeed > 0f)
            rb.angularVelocity = Mathf.Clamp(rb.angularVelocity, -config.maxAngularSpeed, config.maxAngularSpeed);
    }

    private void OnCollisionEnter2D(Collision2D collision)
    {
        bool riderLanded = IsRiderContact(collision);

        if (riderLanded) DampRiderLanding(collision); // 踩上來的人不要被球彈飛
        else ApplyBounceAssist(collision);            // 其餘撞擊補回彈跳，球才彈得久

        if (onImpact == null) return;

        float threshold = config != null ? config.minImpactSpeed : 3f;
        float impactSpeed = collision.relativeVelocity.magnitude;
        if (impactSpeed >= threshold) onImpact.Invoke(this, collision, impactSpeed);
    }

    private void OnCollisionStay2D(Collision2D collision)
    {
        // 站穩輔助全關（預設）時，踩踏不需要每個接觸點都追蹤 —— 直接省掉這段開銷
        if (!RideAssistActive || !IsRiderContact(collision)) return;

        var rider = collision.rigidbody; // 對方的剛體（本球是 otherRigidbody）
        if (!riders.Contains(rider)) riders.Add(rider);
    }

    #region 對外接口

    /// <summary>
    /// 把設定表（與個別覆寫）的所有參數套用到剛體、碰撞體與外觀上。
    /// 執行時期改了設定表的值，呼叫這個方法就會立刻生效。
    /// </summary>
    public void ApplyConfig()
    {
        CacheComponents();
        if (rb == null || circle == null) return;

        if (config == null)
        {
            if (!warnedNoConfig)
            {
                Debug.LogWarning("[BouncyBall2D] " + name + " 沒有指定彈力球參數設定表（config），" +
                    "目前沿用元件上原本的設定。請在 Inspector 指定，或執行 Tools → SideAction → 彈力球與球池 產生一份。", this);
                warnedNoConfig = true;
            }
            return;
        }

        float radius = ResolveRadius();

        // ---- 碰撞體：大小只改半徑，根物件不縮放，物理才精準 ----
        circle.radius = radius;
        circle.offset = Vector2.zero;

        // ---- 剛體 ----
        rb.bodyType = RigidbodyType2D.Dynamic;
        baseMass = massOverride > 0f ? massOverride : config.ResolveMass(radius);
        rb.mass = rideMassApplied ? baseMass * Mathf.Max(1f, config.rideMassBoost) : baseMass; // 被踩住時維持加重狀態
        rb.gravityScale = config.gravityScale;
        rb.drag = config.linearDrag;
        rb.angularDrag = config.angularDrag;
        rb.freezeRotation = false; // 球一定要能轉，否則永遠不會滾
        rb.collisionDetectionMode = config.continuousCollision
            ? CollisionDetectionMode2D.Continuous
            : CollisionDetectionMode2D.Discrete;
        rb.interpolation = config.interpolate
            ? RigidbodyInterpolation2D.Interpolate
            : RigidbodyInterpolation2D.None;

        ApplyPhysicsMaterial();
        ApplyVisual(radius);
    }

    /// <summary>
    /// 依設定表的隨機範圍抽一次大小與顏色並套用（球池生成器每生一顆球就呼叫一次）。
    /// 抽出來的值會寫進「個別覆寫」欄位，所以在 Inspector 上看得到、也可以事後手動改。
    /// </summary>
    public void Randomize()
    {
        if (config == null) { ApplyConfig(); return; }

        float variation = Mathf.Clamp01(config.radiusVariation);
        radiusOverride = config.radius * Random.Range(1f - variation, 1f + variation);

        if (config.colorMode != BallColorMode.Fixed)
        {
            overrideColor = true;
            colorOverride = config.PickColor();
        }

        ApplyConfig();
    }

    /// <summary>指定這顆球的半徑（會連動重量，設定表為 ByDensity 時）。傳入 0 或負值 = 還原成設定表的大小。</summary>
    public void SetRadius(float newRadius)
    {
        radiusOverride = newRadius > 0f ? newRadius : -1f;
        ApplyConfig();
    }

    /// <summary>指定這顆球的質量。傳入 0 或負值 = 還原成依設定表換算。</summary>
    public void SetMass(float newMass)
    {
        massOverride = newMass > 0f ? newMass : -1f;
        ApplyConfig();
    }

    /// <summary>指定這顆球的彈力（0~1）。傳入負值 = 還原成設定表的值。</summary>
    public void SetBounciness(float newBounciness)
    {
        bouncinessOverride = newBounciness >= 0f ? Mathf.Clamp01(newBounciness) : -1f;
        ApplyConfig();
    }

    /// <summary>指定這顆球的顏色（外部特效 / 隊伍配色用）。</summary>
    public void SetColor(Color color)
    {
        overrideColor = true;
        colorOverride = color;
        if (spriteRenderer != null) spriteRenderer.color = color;
    }

    /// <summary>給球一記推力（測試碰撞、爆炸、球拍擊球都用這個）。</summary>
    public void Kick(Vector2 impulse, float spin = 0f)
    {
        if (Body == null) return;
        rb.AddForce(impulse, ForceMode2D.Impulse);
        if (!Mathf.Approximately(spin, 0f)) rb.AddTorque(spin, ForceMode2D.Impulse);
    }

    /// <summary>把球傳送到指定位置並清空速度（重置測試用）。</summary>
    public void Teleport(Vector2 position)
    {
        transform.position = position;
        if (Body == null) return;
        rb.velocity = Vector2.zero;
        rb.angularVelocity = 0f;
    }

    /// <summary>指定參數設定表（球池生成器可用同一個 Prefab 生出不同種類的球）。</summary>
    public void SetConfig(BouncyBallConfigData newConfig, bool apply = true)
    {
        config = newConfig;
        warnedNoConfig = false;
        if (apply) ApplyConfig();
    }

    #endregion

    #region 彈跳質感與踩踏支援

    /// <summary>
    /// 「站穩輔助」是否有任何一項開著（三項全關 = 預設，球被踩就滾走，完全不需要追蹤踩踏者）。
    /// </summary>
    private bool RideAssistActive =>
        config != null && config.standable &&
        (config.rideStabilize > 0f || config.riderStickAccel > 0f || config.rideMassBoost > 1f);

    /// <summary>
    /// 最低彈跳保證：撞上靜態地形後，若彈起速度不到「撞進去速度 × minBounceRatio」就補到那個值。
    /// 純物理的彈力會被阻尼與 Physics2D 的彈跳門檻吃掉，補上這一段球才彈得又輕又久。
    /// 只作用在靜態地形（球對球維持純物理，避免兩顆球互相補償造成能量無中生有）。
    /// </summary>
    private void ApplyBounceAssist(Collision2D collision)
    {
        if (config == null || rb == null) return;
        if (config.minBounceRatio <= 0f || collision.contactCount == 0) return;

        // 對方是會動的剛體 → 不補償（能量守恆交給物理引擎）
        var other = collision.rigidbody;
        if (other != null && other.bodyType == RigidbodyType2D.Dynamic) return;

        Vector2 normal = collision.GetContact(0).normal; // 由接觸面指向本球（地板 = 向上）
        float approach = Mathf.Abs(Vector2.Dot(collision.relativeVelocity, normal));
        if (approach < config.minBounceSpeed) return;    // 太輕的接觸不處理，避免在地上抖動

        float rebound = Vector2.Dot(rb.velocity, normal); // 解算後已經彈開的速度
        float wanted = approach * config.minBounceRatio;
        if (rebound < wanted) rb.velocity += normal * (wanted - rebound);
    }

    /// <summary>這次碰撞是不是「有人踩在球的上半部」（踩踏支援的判定入口）。</summary>
    private bool IsRiderContact(Collision2D collision)
    {
        if (config == null || !config.standable || circle == null) return false;
        if (collision.collider == null) return false;
        if (collision.rigidbody == null) return false; // 靜態地形不算「踩在球上的人」
        if ((config.riderMask.value & (1 << collision.collider.gameObject.layer)) == 0) return false;

        // 接觸點高於球心一定比例 = 踩在上面（側面撞到、下方頂到都不算）
        float threshold = transform.position.y + circle.radius * config.riderTopRatio;
        int count = collision.contactCount;
        for (int i = 0; i < count; i++)
            if (collision.GetContact(i).point.y > threshold) return true;

        return false;
    }

    /// <summary>
    /// 夾住「踩上來的人」的回彈速度：球很彈，直接落上來會被彈飛，
    /// 這裡在碰撞解算後把對方的向上速度壓回 riderBounceSpeed（0 = 踩上去完全不彈）。
    /// </summary>
    private void DampRiderLanding(Collision2D collision)
    {
        if (config == null) return;

        var rider = collision.rigidbody;
        if (rider == null) return;

        float maxUp = config.riderBounceSpeed;
        if (rider.velocity.y > maxUp) rider.velocity = new Vector2(rider.velocity.x, maxUp);
    }

    /// <summary>
    /// 站穩輔助（預設全關）：被踩住時把球穩定成一塊平台 —— 停止自轉、止住水平滑動、不把人往上頂，
    /// 並用「站立吸附」把人拉回球頂，抵銷從圓弧滑落的重力分量。
    /// 要做「踩上去會穩穩站住的球平台」才需要打開；沒人踩的時候完全不執行。
    /// </summary>
    private void StabilizeForRiders()
    {
        float k = Mathf.Clamp01(config.rideStabilize);
        if (k > 0f)
        {
            rb.angularVelocity = Mathf.Lerp(rb.angularVelocity, 0f, k); // 不要從腳下滾走

            Vector2 v = rb.velocity;
            v.x = Mathf.Lerp(v.x, 0f, k);
            if (v.y > 0.5f) v.y = Mathf.Lerp(v.y, 0f, k); // 不要把踩在上面的人往上頂
            rb.velocity = v;
        }

        if (config.riderStickAccel <= 0f) return;

        float centerX = rb.position.x;
        for (int i = 0; i < riders.Count; i++)
        {
            var rider = riders[i];
            if (rider == null) continue;

            // 偏離球頂越多拉得越強（超過 1 個世界單位就不再增強），以加速度形式施加，
            // 角色自己走動的速度遠大於此，所以不會影響操控手感。
            float offset = Mathf.Clamp(centerX - rider.position.x, -1f, 1f);
            rider.velocity += new Vector2(offset * config.riderStickAccel * Time.fixedDeltaTime, 0f);
        }
    }

    /// <summary>被踩住時暫時加重（避免被踩沉或一腳踢飛），離開後還原。</summary>
    private void ApplyRideMass(bool ridden)
    {
        if (config == null || rb == null) return;

        float boost = Mathf.Max(1f, config.rideMassBoost);
        if (ridden == rideMassApplied) return; // 狀態沒變就不動 mass，避免每步擾動解算器

        rideMassApplied = ridden;
        rb.mass = ridden ? baseMass * boost : baseMass;
    }

    #endregion

    #region 內部

    private void CacheComponents()
    {
        if (rb == null) rb = GetComponent<Rigidbody2D>();
        if (circle == null) circle = GetComponent<CircleCollider2D>();

        // 外觀沒指定時自動找：優先找名為 Visual 的子物件，再退而求其次找任何 SpriteRenderer
        if (spriteRenderer == null) spriteRenderer = GetComponentInChildren<SpriteRenderer>(true);
        if (visualRoot == null && spriteRenderer != null) visualRoot = spriteRenderer.transform;
    }

    private float ResolveRadius()
    {
        if (radiusOverride > 0f) return radiusOverride;
        return config != null ? Mathf.Max(0.01f, config.radius) : 0.4f;
    }

    private float ResolveBounciness()
    {
        if (bouncinessOverride >= 0f) return Mathf.Clamp01(bouncinessOverride);
        return config != null ? Mathf.Clamp01(config.bounciness) : 0f;
    }

    /// <summary>
    /// 套用物理材質：數值與共用材質一致時直接用共用材質（最省資源）；
    /// 個別覆寫導致數值不同時，Play 中改用依數值快取的暫存材質。
    /// 編輯模式不產生暫存材質（避免在專案裡留下看不見的暫存資產）。
    /// </summary>
    private void ApplyPhysicsMaterial()
    {
        float bounciness = ResolveBounciness();
        float friction = config != null ? Mathf.Clamp01(config.friction) : 0.4f;

        var shared = config != null ? config.physicsMaterial : null;
        if (shared != null &&
            Mathf.Approximately(shared.bounciness, bounciness) &&
            Mathf.Approximately(shared.friction, friction))
        {
            circle.sharedMaterial = shared;
            return;
        }

        if (!Application.isPlaying)
        {
            circle.sharedMaterial = shared; // 編輯模式：先掛共用材質（可能為 null），實際數值進 Play 才生效
            return;
        }

        circle.sharedMaterial = GetRuntimeMaterial(bounciness, friction);
    }

    private static PhysicsMaterial2D GetRuntimeMaterial(float bounciness, float friction)
    {
        int key = Mathf.RoundToInt(bounciness * 1000f) * 100003 + Mathf.RoundToInt(friction * 1000f);

        if (RuntimeMaterials.TryGetValue(key, out var mat) && mat != null) return mat;

        mat = new PhysicsMaterial2D("BouncyBall (Runtime " +
            bounciness.ToString("0.###") + " / " + friction.ToString("0.###") + ")")
        {
            bounciness = bounciness,
            friction = friction,
            hideFlags = HideFlags.HideAndDontSave, // 只活在記憶體裡，不會被存進場景或專案
        };
        RuntimeMaterials[key] = mat;
        return mat;
    }

    /// <summary>把外觀縮放到符合半徑，並套上顏色與排序（沒有外觀也不會出錯，只是看不見）。</summary>
    private void ApplyVisual(float radius)
    {
        if (spriteRenderer == null || visualRoot == null) return;

        if (config != null && config.sprite != null) spriteRenderer.sprite = config.sprite;

        var sprite = spriteRenderer.sprite;
        if (sprite == null)
        {
            if (!warnedNoSprite)
            {
                Debug.LogWarning("[BouncyBall2D] " + name + " 的外觀沒有指定 Sprite，球看不見（物理仍正常）。" +
                    "可在設定表的 sprite 欄位指定圖片。", this);
                warnedNoSprite = true;
            }
            return;
        }

        // sprite.bounds.size.x = 這張圖在 scale 1 時的世界寬度；縮放到剛好等於直徑
        float spriteWidth = sprite.bounds.size.x;
        if (spriteWidth > 0.0001f)
            visualRoot.localScale = Vector3.one * (radius * 2f / spriteWidth);

        spriteRenderer.color = overrideColor
            ? colorOverride
            : (config != null ? config.baseColor : spriteRenderer.color);

        if (config != null) spriteRenderer.sortingOrder = config.sortingOrder;
    }

    private void OnDrawGizmosSelected()
    {
        Gizmos.color = new Color(0.4f, 0.9f, 1f, 0.6f);
        Gizmos.DrawWireSphere(transform.position, ResolveRadius());
    }

#if UNITY_EDITOR
    /// <summary>編輯器內改參數時即時套用（延後一幀執行，避免在 OnValidate 期間直接動元件被 Unity 警告）。</summary>
    private void OnValidate()
    {
        if (Application.isPlaying) return;

        UnityEditor.EditorApplication.delayCall += () =>
        {
            if (this == null) return; // 期間被刪除 / 場景切換
            ApplyConfig();
        };
    }
#endif

    #endregion
}
