using UnityEngine;

/// <summary>
/// 讓一個 Rigidbody2D 泡進 <see cref="CellularWater2D"/> 格狀水體時會浮起、變黏，並在移動時推出波紋。
/// 掛在玩家 / 球 / 敵人 / 會掉進水裡的物件上即可。
///
/// 設計與 WaterVolume2D 一致：浮力 / 水阻**全部靠 AddForce / AddTorque 施力**，
/// 不去改剛體的 gravityScale / drag / velocity（唯一例外是超速時夾一下），所以不會和
/// PlayerController2D、BouncyBall2D 的既有手感打架。
///
/// 吃水深度是向水體查詢「這個 X 位置的水面高度」算出來的 —— 水面會隨波浪起伏，所以浮力也會跟著晃。
/// 划水推波：泡在水裡水平移動時，把水面的水往前推一點，由水體模擬自然傳成波紋（生物划水的晃動）。
///
/// 此組件由 A_Good_Ink 使用 AI 生成。
/// </summary>
[RequireComponent(typeof(Rigidbody2D))]
[DisallowMultipleComponent]
public class WaterFloatBody2D : MonoBehaviour
{
    [Header("引用")]
    [Tooltip("要泡的格狀水體。留空時自動抓場景中的第一個 CellularWater2D。")]
    [SerializeField] private CellularWater2D water;

    [Tooltip("浮力 / 水阻參數來源（可與水體共用同一份）。留空則不作用，並在 Console 提示一次。")]
    [SerializeField] private WaterConfigData config;

    [Header("划水推波")]
    [Tooltip("水平速度超過這個值（單位 / 秒）才會推動水面產生波紋。0 = 只要在水裡動就推。")]
    [Min(0f)] [SerializeField] private float rippleMinSpeed = 1.5f;

    [Tooltip("推波強度：每個物理步從水面挪走、往前推的水量。越大浪越明顯。0 = 不推波（只有浮力）。")]
    [Min(0f)] [SerializeField] private float rippleStrength = 0.08f;

    [Header("水中上浮（按跳躍鍵浮起到水面）")]
    [Tooltip("啟用「在水裡按跳躍鍵可主動上浮」。只有本物件掛了 PlayerController2D（＝玩家）時才會作用，球 / 其他物件不受影響。")]
    [SerializeField] private bool enableSwimUp = true;

    [Tooltip("上浮的目標速度（單位 / 秒）：按住跳躍時最多以這個速度往上游。到水面附近浮力接手，放開就停在水面上下晃。")]
    [Min(0f)] [SerializeField] private float swimUpSpeed = 5f;

    [Tooltip("上浮的加速度：越大越快到達上浮速度、越「有力」。太小會被浮力平衡點卡住浮不太上來。")]
    [Min(0f)] [SerializeField] private float swimUpAccel = 45f;

    // 上浮用的按鍵：Awake 時自動沿用玩家 PlayerConfigData 的跳躍鍵；抓不到才用這裡的預設。
    private KeyCode swimUpKey = KeyCode.Space;
    private KeyCode swimUpKeyAlt = KeyCode.W;

    private Rigidbody2D rb;
    private PlayerController2D controller; // 有掛才是玩家 → 才允許按跳躍上浮
    private bool warnedNoConfig;

    private void Awake()
    {
        rb = GetComponent<Rigidbody2D>();
        if (water == null) water = FindFirstObjectByType<CellularWater2D>(FindObjectsInactive.Exclude);

        // 上浮鍵沿用玩家自己設定的跳躍鍵（沒有玩家控制器就維持預設；球沒有控制器 → 不會上浮）
        controller = GetComponent<PlayerController2D>();
        if (controller != null && controller.Config != null)
        {
            swimUpKey = controller.Config.jumpKey;
            swimUpKeyAlt = controller.Config.jumpKeyAlt;
        }
    }

    private void FixedUpdate()
    {
        if (rb == null || rb.bodyType != RigidbodyType2D.Dynamic) return;
        if (water == null) return;

        if (config == null)
        {
            if (!warnedNoConfig)
            {
                Debug.LogWarning("[WaterFloatBody2D] " + name + " 沒有指定水域參數設定表（config），不會有浮力。" +
                    "請在 Inspector 指定一份 WaterConfigData（可與水體共用）。", this);
                warnedNoConfig = true;
            }
            return;
        }

        Vector2 center = rb.worldCenterOfMass;
        if (!water.TryGetSurfaceY(center.x, out float surfaceY)) return; // 這一直行沒有水

        float depth = surfaceY - center.y;                 // 重心沉到水面下多深
        float fraction = config.ResolveBuoyancyFraction(depth);
        if (fraction <= 0f) return;                        // 重心還在水面上

        // 浮力（向上，依質量換算 → 輕重物件浮到相近吃水深度）
        rb.AddForce(Vector2.up * (config.buoyancy * fraction * rb.mass), ForceMode2D.Force);

        // 水阻：把速度拉向水流速度（current 為 0 = 拉停 = 一般水阻讓動作變黏）
        Vector2 towardsFlow = config.current - rb.velocity;
        rb.AddForce(towardsFlow * (config.linearDrag * fraction * rb.mass), ForceMode2D.Force);

        // 旋轉水阻
        if (config.angularDrag > 0f && !Mathf.Approximately(rb.angularVelocity, 0f))
            rb.AddTorque(-rb.angularVelocity * (config.angularDrag * fraction * rb.inertia), ForceMode2D.Force);

        // 水中上浮：玩家按住跳躍鍵時往上游到水面（只有掛 PlayerController2D 的玩家才作用；球不受影響）
        if (enableSwimUp && controller != null && rb.velocity.y < swimUpSpeed &&
            (Input.GetKey(swimUpKey) || Input.GetKey(swimUpKeyAlt)))
            rb.AddForce(Vector2.up * (swimUpAccel * rb.mass), ForceMode2D.Force);

        // 水中速度上限（只在超過時夾住）
        if (config.maxSpeed > 0f)
        {
            float speed = rb.velocity.magnitude;
            if (speed > config.maxSpeed) rb.velocity = rb.velocity * (config.maxSpeed / speed);
        }

        // 划水推波：水平移動夠快就把水面往前推一點，讓水體晃起來
        float vx = rb.velocity.x;
        if (rippleStrength > 0f && Mathf.Abs(vx) >= rippleMinSpeed)
            water.Displace(center, vx > 0f ? 1 : -1, rippleStrength * fraction);
    }

    /// <summary>指定要泡的水體與參數（生成工具 / 程式端可用）。</summary>
    public void Configure(CellularWater2D targetWater, WaterConfigData waterConfig)
    {
        water = targetWater;
        config = waterConfig;
        warnedNoConfig = false;
    }
}
