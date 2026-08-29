using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Events;

/// <summary>
/// 水域（可泡、可浮沉的一池水）：掛在一個 BoxCollider2D 觸發區上，
/// 泡在裡面的**任何** Rigidbody2D 都會自動吃到浮力、水阻與水流。
///
/// 設計重點：
///   - 對現有系統零副作用：效果**全部靠 AddForce / AddTorque 施力**，
///     **不去改任何剛體的 gravityScale / drag / velocity**（唯一例外是「入水減速」，只在入水那一幀
///     動一次速度）。因此玩家（PlayerController2D）、彈力球（BouncyBall2D）、布娃娃泡進來都不會
///     和它們原本的手感打架 —— 走進水裡就是變黏、會浮，走出去立刻恢復原樣。
///   - 通用：靠觸發區偵測 + 施力，不需要在每個會泡水的物件上掛任何組件，
///     只要它有 Rigidbody2D、Layer 在 affectedLayers 裡就會生效。
///   - 浮力依「物件中心沒入水面下的深度」線性增減，物件會自然浮沉並停在平衡點（在水面上下晃動），
///     而不是硬邦邦地頂在水面。水面 = 這個 BoxCollider2D 的頂緣。
///
/// 對外接口：config（設定表）/ affectedLayers（哪些 Layer 會被水影響）/ onSplash（入水事件，接音效與濺水特效）。
/// </summary>
[RequireComponent(typeof(BoxCollider2D))]
[DisallowMultipleComponent]
public class WaterVolume2D : MonoBehaviour
{
    /// <summary>入水事件：帶出濺起水花的剛體與入水速度（單位 / 秒），可接音效 / 濺水粒子 / 波紋。</summary>
    [System.Serializable]
    public class SplashEvent : UnityEvent<Rigidbody2D, float> { }

    [Header("參數來源")]
    [Tooltip("水域參數設定表（浮力 / 水阻 / 水流 / 外觀）。沒有指定時水域不作用（只當裝飾），會在 Console 提示一次。")]
    [SerializeField] private WaterConfigData config;

    [Header("作用對象")]
    [Tooltip("哪些 Layer 的物件會被水影響（浮力 / 水阻）。預設 Everything —— 玩家、球、敵人、丟進來的東西都會浮。")]
    [SerializeField] private LayerMask affectedLayers = ~0;

    [Header("外觀接口（留空會自動從子物件找）")]
    [Tooltip("水面外觀子物件的 SpriteRenderer：大小會被自動撐滿觸發區、顏色取自設定表。可換成任何美術 / Shader。")]
    [SerializeField] private SpriteRenderer waterSprite;

    [Header("事件接口")]
    [Tooltip("物件以超過設定表 splashMinSpeed 的速度入水時觸發（可接音效 / 濺水特效）。")]
    [SerializeField] private SplashEvent onSplash = new SplashEvent();

    private BoxCollider2D box;
    private bool warnedNoConfig; // 缺設定表只警告一次，避免洗版 Console

    // 目前泡在水裡的剛體 → 內部的觸發器接觸計數（一個剛體可能有多個 Collider，計數避免其中一個離開就誤判整個離開）
    private readonly Dictionary<Rigidbody2D, int> submerged = new Dictionary<Rigidbody2D, int>();
    private readonly List<Rigidbody2D> scratch = new List<Rigidbody2D>(); // FixedUpdate 迭代用暫存，順便清掉已銷毀的剛體

    /// <summary>目前生效的參數設定表（可能為 null）。</summary>
    public WaterConfigData Config => config;

    /// <summary>入水事件（程式端要動態掛監聽時用）。</summary>
    public SplashEvent OnSplash => onSplash;

    /// <summary>水面的世界 Y 座標（觸發區的頂緣）。浮力與吃水深度都以它為基準。</summary>
    public float SurfaceY => box != null ? box.bounds.max.y : transform.position.y;

    private void Awake()
    {
        CacheComponents();
        ApplyVisual();
    }

    private void OnEnable()
    {
        // 重新啟用（例如過場後）時清掉殘留的追蹤，避免抓到已離開 / 已銷毀的剛體
        submerged.Clear();
    }

    private void CacheComponents()
    {
        if (box == null) box = GetComponent<BoxCollider2D>();
        if (box != null) box.isTrigger = true; // 水域一定是觸發區，物件會穿過去而不是被擋住

        if (waterSprite == null) waterSprite = GetComponentInChildren<SpriteRenderer>(true);
    }

    private void OnTriggerEnter2D(Collider2D other)
    {
        var rb = other.attachedRigidbody;
        if (rb == null) return;                                  // 靜態物件（沒有剛體）不受浮力影響
        if ((affectedLayers.value & (1 << other.gameObject.layer)) == 0) return;

        if (submerged.TryGetValue(rb, out int count))
        {
            submerged[rb] = count + 1; // 同一剛體的第二個 Collider 進來，累加計數
            return;
        }

        submerged[rb] = 1;
        HandleEntrySplash(rb); // 首次入水才算濺水
    }

    private void OnTriggerExit2D(Collider2D other)
    {
        var rb = other.attachedRigidbody;
        if (rb == null) return;

        if (!submerged.TryGetValue(rb, out int count)) return;
        if (count <= 1) submerged.Remove(rb); // 最後一個 Collider 離開 → 真的出水了
        else submerged[rb] = count - 1;
    }

    /// <summary>入水的瞬間：夠快就觸發濺水事件，並依設定做一次性的入水減速（模擬水的緩衝）。</summary>
    private void HandleEntrySplash(Rigidbody2D rb)
    {
        if (config == null) return;

        float impactSpeed = rb.velocity.magnitude;
        if (impactSpeed >= config.splashMinSpeed && onSplash != null)
            onSplash.Invoke(rb, impactSpeed);

        // 入水減速：唯一一次動到速度的地方，只在入水這一幀，避免高速物件一頭栽到底
        if (config.entryDamping > 0f)
            rb.velocity *= (1f - config.entryDamping);
    }

    private void FixedUpdate()
    {
        if (submerged.Count == 0) return;

        if (config == null)
        {
            if (!warnedNoConfig)
            {
                Debug.LogWarning("[WaterVolume2D] " + name + " 沒有指定水域參數設定表（config），" +
                    "泡在裡面的東西不會浮也不會變黏。請在 Inspector 指定，或執行 " +
                    "Tools → SideAction → 水域 (Water Volume Setup) 產生一份。", this);
                warnedNoConfig = true;
            }
            return;
        }

        float surfaceY = SurfaceY;
        float dt = Time.fixedDeltaTime;

        // 收集目前的剛體（順便清掉已銷毀的），再逐一施力
        scratch.Clear();
        foreach (var kv in submerged) scratch.Add(kv.Key);

        for (int i = 0; i < scratch.Count; i++)
        {
            var rb = scratch[i];
            if (rb == null) { submerged.Remove(rb); continue; } // 泡水途中被銷毀 → 移除追蹤
            if (rb.bodyType != RigidbodyType2D.Dynamic) continue; // 靜態 / 運動學剛體不受力

            ApplyWaterForces(rb, surfaceY, dt);
        }
    }

    /// <summary>對單一泡水剛體施加浮力、水阻與水流（全部用 AddForce / AddTorque，不改任何剛體屬性）。</summary>
    private void ApplyWaterForces(Rigidbody2D rb, float surfaceY, float dt)
    {
        // 吃水深度：物件重心沉到水面下多深（負值 = 重心還在水面上，只有腳泡到）
        float depth = surfaceY - rb.worldCenterOfMass.y;
        float fraction = config.ResolveBuoyancyFraction(depth);
        if (fraction <= 0f) return; // 重心還在水面上 → 這一步不施力（讓它自然落下再開始浮）

        // 浮力：向上，已依質量換算（AddForce 的 Force 模式：加速度 = 力 / 質量，所以力要乘質量）。
        // 浮力是「加速度」→ 輕球與鐵球會浮到相近的吃水深度，符合直覺。
        rb.AddForce(Vector2.up * (config.buoyancy * fraction * rb.mass), ForceMode2D.Force);

        // 水阻：把速度拉向「水流速度」（current 為 0 = 拉向靜止 = 一般水阻讓動作變黏）。
        // 依吃水深度加權：只有腳泡到時水阻較弱，整個沉進去才最黏。
        Vector2 towardsFlow = config.current - rb.velocity;
        rb.AddForce(towardsFlow * (config.linearDrag * fraction * rb.mass), ForceMode2D.Force);

        // 旋轉水阻：把自轉拉停（力矩 = -角速度 × 阻力 × 轉動慣量 → 角減速與角速度成正比）。
        if (config.angularDrag > 0f && !Mathf.Approximately(rb.angularVelocity, 0f))
            rb.AddTorque(-rb.angularVelocity * (config.angularDrag * fraction * rb.inertia), ForceMode2D.Force);

        // 水中速度上限：避免高速物件穿透池底（只在超過時夾住，平時不干涉）。
        if (config.maxSpeed > 0f)
        {
            float speed = rb.velocity.magnitude;
            if (speed > config.maxSpeed) rb.velocity = rb.velocity * (config.maxSpeed / speed);
        }
    }

    /// <summary>把水面外觀撐滿觸發區並套上設定表的顏色與排序（沒有外觀也不會出錯，只是看不見水）。</summary>
    public void ApplyVisual()
    {
        CacheComponents();
        if (waterSprite == null || box == null) return;

        // 外觀對齊觸發區：大小 = 觸發區尺寸、位置 = 觸發區中心（外觀子物件用 localPosition = collider.offset）
        waterSprite.transform.localPosition = box.offset;
        if (waterSprite.drawMode != SpriteDrawMode.Simple)
            waterSprite.size = box.size; // Sliced / Tiled 模式用 size 撐滿；Simple 模式交給 localScale（此處不動）

        if (config != null)
        {
            waterSprite.color = config.waterColor;
            waterSprite.sortingOrder = config.sortingOrder;
        }
    }

    /// <summary>指定參數設定表（同一個水域 Prefab 可切換成不同種類的水）。</summary>
    public void SetConfig(WaterConfigData newConfig, bool applyVisual = true)
    {
        config = newConfig;
        warnedNoConfig = false;
        if (applyVisual) ApplyVisual();
    }

    private void OnDrawGizmosSelected()
    {
        var b = GetComponent<BoxCollider2D>();
        if (b == null) return;

        // 水體範圍（半透明藍）與水面線（實線）
        Gizmos.color = new Color(0.3f, 0.6f, 0.95f, 0.15f);
        Gizmos.DrawCube(b.bounds.center, b.bounds.size);
        Gizmos.color = new Color(0.4f, 0.8f, 1f, 0.9f);
        Vector3 max = b.bounds.max, min = b.bounds.min;
        Gizmos.DrawLine(new Vector3(min.x, max.y, 0f), new Vector3(max.x, max.y, 0f)); // 水面
    }

#if UNITY_EDITOR
    /// <summary>編輯器內改觸發區大小 / 設定表時即時更新外觀（延後一幀，避免在 OnValidate 期間直接動元件被警告）。</summary>
    private void OnValidate()
    {
        if (Application.isPlaying) return;

        UnityEditor.EditorApplication.delayCall += () =>
        {
            if (this == null) return; // 期間被刪除 / 場景切換
            ApplyVisual();
        };
    }
#endif
}
