using Assets.Scripts.SideAction;
using UnityEngine;

/// <summary>
/// 布娃娃骨架（主動式 Ragdoll 的驅動核心）：管理一具由多個 Rigidbody2D + HingeJoint2D
/// 串起來的火柴人身體，並用「扭力 PD 控制」把每個部位拉向指定的目標角度。
///
/// 運作方式：
///   - 每個部位有一個「相對父部位的目標角度」，每個物理幀計算角度誤差 → 施加扭力（不是直接設角度），
///     所以撞到東西、被打、落地時姿勢會被物理推歪 → 這就是布娃娃的自由感。
///   - 扭力已依部位轉動慣量正規化，所以同一組勁度 / 阻尼參數在大小部位上手感一致。
///   - 面向左時所有目標角度自動鏡射（FacingSign）。
///   - GoLimp() 之後完全停止驅動 → 全身癱軟（死亡演出）。
///
/// 只負責「身體怎麼動」，不含 AI；行為由 RagdollEnemyController 之類的控制器指定目標角度。
/// 部位與關節由 Tools → SideAction → 生成 Ragdoll 敵人 自動建立與綁定。
/// </summary>
public class RagdollBody2D : MonoBehaviour
{
    /// <summary>單一部位的驅動設定（由 Editor 工具填入，可在 Inspector 逐部位調鬆緊）。</summary>
    [System.Serializable]
    public class Limb
    {
        [Tooltip("部位類型（決定控制器如何指定這個部位的目標角度）。")]
        public RagdollLimbType type;

        [Tooltip("這個部位的剛體。")]
        public Rigidbody2D body;

        [Tooltip("角度的參考父部位（例：小腿的父是大腿）。留空 = 以世界水平為基準（骨盆用）。")]
        public Rigidbody2D parentBody;

        [Tooltip("扭力勁度：越大越用力維持目標角度（動作精準），越小越軟（布娃娃感）。")]
        [Min(0f)] public float stiffness = 300f;

        [Tooltip("扭力阻尼：抑制擺盪，太小會抖動、太大會遲鈍。")]
        [Min(0f)] public float damping = 26f;

        [System.NonSerialized] public float targetAngle;      // 當前目標角度（度，相對父部位）
        [System.NonSerialized] public float stiffnessScale = 1f; // 單一部位的臨時倍率（例：踢擊時加大）
    }

    [Header("骨架")]
    [Tooltip("全部可驅動的部位（由 Editor 生成工具依 RagdollLimbType 順序填入）。")]
    [SerializeField] private Limb[] limbs;

    [Tooltip("核心部位（骨盆）：移動施力與離地偵測都以它為準。")]
    [SerializeField] private Rigidbody2D hip;

    [Header("外觀")]
    [Tooltip("全身的顯示組件（受擊閃色用；留空會在 Awake 自動蒐集子物件）。")]
    [SerializeField] private SpriteRenderer[] renderers;

    [Header("腿部量測（正常行走的落腳點 IK 用）")]
    [Tooltip("大腿長度（髖關節 → 膝關節）。留 0 = Awake 時依關節錨點自動量測。")]
    [Min(0f)] [SerializeField] private float thighLength;

    [Tooltip("小腿長度（膝關節 → 腳底）。留 0 = Awake 時依關節錨點與碰撞體自動量測。")]
    [Min(0f)] [SerializeField] private float shinLength;

    [Tooltip("骨盆剛體中心到髖關節的垂直距離（正值 = 髖關節在骨盆中心下方）。留 0 = 自動量測。")]
    [Min(0f)] [SerializeField] private float hipPivotOffsetY;

    private readonly Limb[] lookup = new Limb[11]; // 依 RagdollLimbType 索引的快取
    private Collider2D[] ownColliders;

    /// <summary>核心剛體（骨盆）。</summary>
    public Rigidbody2D Hip => hip;

    /// <summary>大腿長度（髖 → 膝）。</summary>
    public float ThighLength => thighLength;

    /// <summary>小腿長度（膝 → 腳底）。</summary>
    public float ShinLength => shinLength;

    /// <summary>整條腿完全打直的長度（髖 → 腳底）。</summary>
    public float LegLength => thighLength + shinLength;

    /// <summary>骨盆剛體中心到髖關節的垂直距離（把「骨盆離地高度」換算成「髖關節離地高度」用）。</summary>
    public float HipPivotOffsetY => hipPivotOffsetY;

    /// <summary>全身總質量（移動施力依此換算，換骨架也不必重調參數）。</summary>
    public float TotalMass { get; private set; }

    /// <summary>面向（1 = 右，-1 = 左）。設定後所有目標角度會自動鏡射。</summary>
    public int FacingSign { get; set; } = 1;

    /// <summary>是否已癱軟（死亡）。癱軟後不再施加任何驅動扭力。</summary>
    public bool IsLimp { get; private set; }

    private void Awake()
    {
        if (hip == null)
            Debug.LogWarning("[RagdollBody2D] " + name + " 缺少核心剛體 hip（骨盆），移動與站立支撐將無法運作。");

        if (limbs == null || limbs.Length == 0)
        {
            Debug.LogWarning("[RagdollBody2D] " + name + " 沒有設定任何部位（limbs），布娃娃將完全不受控制。");
            limbs = new Limb[0];
        }

        // 建立部位查表 + 累計總質量
        foreach (var limb in limbs)
        {
            if (limb == null) continue;
            if (limb.body == null)
            {
                Debug.LogWarning("[RagdollBody2D] " + name + " 的部位「" + limb.type + "」沒有指定剛體，已略過。");
                continue;
            }

            int index = (int)limb.type;
            if (index >= 0 && index < lookup.Length) lookup[index] = limb;
            TotalMass += limb.body.mass;
        }

        // 自身各部位之間互不碰撞（前後手腳、大腿與骨盆本來就會重疊）
        ownColliders = GetComponentsInChildren<Collider2D>();
        for (int i = 0; i < ownColliders.Length; i++)
            for (int j = i + 1; j < ownColliders.Length; j++)
                if (ownColliders[i] != null && ownColliders[j] != null)
                    Physics2D.IgnoreCollision(ownColliders[i], ownColliders[j], true);

        if (renderers == null || renderers.Length == 0)
            renderers = GetComponentsInChildren<SpriteRenderer>();

        MeasureLegs();
    }

    /// <summary>
    /// 量測腿部尺寸（Prefab 的靜止姿勢就是站直姿勢，所以此時量到的就是骨架真實比例）。
    /// Inspector 上填了非 0 的值就以填的為準，換骨架或想手動微調都不必改程式。
    /// </summary>
    private void MeasureLegs()
    {
        var thighLimb = GetLimb(RagdollLimbType.LegUpperFront);
        var shinLimb = GetLimb(RagdollLimbType.LegLowerFront);
        var thigh = thighLimb != null ? thighLimb.body : null;
        var shin = shinLimb != null ? shinLimb.body : null;

        if (thigh == null || shin == null)
        {
            // 沒有腿就沒辦法量；給一組不會讓 IK 除以 0 的保底值
            if (thighLength <= 0.001f) thighLength = 0.36f;
            if (shinLength <= 0.001f) shinLength = 0.36f;
            if (hipPivotOffsetY <= 0.001f) hipPivotOffsetY = 0.09f;
            Debug.LogWarning("[RagdollBody2D] " + name + " 找不到前側大腿 / 小腿，腿部尺寸改用預設值，正常行走的落腳點可能不準。");
            return;
        }

        var hipJoint = thigh.GetComponent<HingeJoint2D>();  // 髖關節（錨點在大腿頂端）
        var kneeJoint = shin.GetComponent<HingeJoint2D>();  // 膝關節（錨點在小腿頂端）

        Vector2 hipPivot = hipJoint != null
            ? (Vector2)thigh.transform.TransformPoint(hipJoint.anchor)
            : thigh.position;
        Vector2 kneePivot = kneeJoint != null
            ? (Vector2)shin.transform.TransformPoint(kneeJoint.anchor)
            : shin.position;

        if (thighLength <= 0.001f)
            thighLength = Mathf.Max(Vector2.Distance(hipPivot, kneePivot), 0.05f);

        if (shinLength <= 0.001f)
        {
            var shinCollider = shin.GetComponent<Collider2D>();
            float footY = shinCollider != null ? shinCollider.bounds.min.y : shin.position.y - thighLength;
            shinLength = Mathf.Max(kneePivot.y - footY, 0.05f);
        }

        if (hipPivotOffsetY <= 0.001f && hip != null)
            hipPivotOffsetY = Mathf.Max(hip.position.y - hipPivot.y, 0f);
    }

    #region 姿勢驅動

    /// <summary>設定某部位的目標角度（度；相對父部位，以面向右為基準）。</summary>
    public void SetTargetAngle(RagdollLimbType type, float angle)
    {
        var limb = GetLimb(type);
        if (limb != null) limb.targetAngle = angle;
    }

    /// <summary>設定某部位的臨時扭力倍率（例：踢擊時把踢擊腿加硬）。</summary>
    public void SetStiffnessScale(RagdollLimbType type, float scale)
    {
        var limb = GetLimb(type);
        if (limb != null) limb.stiffnessScale = Mathf.Max(0f, scale);
    }

    /// <summary>取得部位設定（不存在時回傳 null）。</summary>
    public Limb GetLimb(RagdollLimbType type)
    {
        int index = (int)type;
        return index >= 0 && index < lookup.Length ? lookup[index] : null;
    }

    /// <summary>
    /// 對所有部位施加一次驅動扭力（請在 FixedUpdate 呼叫）。
    /// 扭力 = 轉動慣量 × (勁度 × 角度誤差 − 阻尼 × 角速度)，誤差與角速度都換算成弧度，
    /// 因此勁度的物理意義接近「自然頻率平方」，換部位大小也不必重調。
    /// </summary>
    /// <param name="globalStiffnessScale">全身扭力倍率（受擊硬直 / 鬆散度總開關用）。</param>
    public void DriveLimbs(float globalStiffnessScale)
    {
        if (IsLimp) return;

        float globalScale = Mathf.Max(0f, globalStiffnessScale);

        foreach (var limb in limbs)
        {
            if (limb == null || limb.body == null) continue;

            float parentAngle = limb.parentBody != null ? limb.parentBody.rotation : 0f;
            float desired = parentAngle + FacingSign * limb.targetAngle;
            float errorDeg = Mathf.DeltaAngle(limb.body.rotation, desired);

            float scale = limb.stiffnessScale * globalScale;
            float kp = limb.stiffness * scale;
            // 阻尼隨勁度開根號縮放，軟化時才不會變成過阻尼的慢動作
            float kd = limb.damping * Mathf.Sqrt(Mathf.Max(scale, 0.0001f));

            // 沒有碰撞體的部位轉動慣量可能為 0，給一個下限避免施力失效
            float inertia = Mathf.Max(limb.body.inertia, 0.0005f);
            float torque = inertia * (kp * errorDeg * Mathf.Deg2Rad - kd * limb.body.angularVelocity * Mathf.Deg2Rad);
            limb.body.AddTorque(torque);
        }
    }

    /// <summary>把所有部位的臨時扭力倍率還原成 1。</summary>
    public void ResetStiffnessScales()
    {
        foreach (var limb in limbs)
            if (limb != null) limb.stiffnessScale = 1f;
    }

    #endregion

    #region 整體施力 / 死亡癱軟

    /// <summary>對全身每個部位施加相同的速度變化量（用於跳躍：整具身體一起離地，不會被自己扯散）。</summary>
    public void AddVelocityToAll(Vector2 velocityDelta)
    {
        foreach (var limb in limbs)
            if (limb != null && limb.body != null) limb.body.velocity += velocityDelta;
    }

    /// <summary>對全身每個部位施加隨機角速度（死亡翻滾用）。</summary>
    public void AddRandomSpin(float maxSpinSpeed)
    {
        if (maxSpinSpeed <= 0f) return;
        foreach (var limb in limbs)
            if (limb != null && limb.body != null)
                limb.body.angularVelocity += Random.Range(-maxSpinSpeed, maxSpinSpeed);
    }

    /// <summary>
    /// 全身癱軟（死亡）：停止所有驅動扭力，並把阻力調成屍體用的數值，
    /// 讓身體只剩重力與關節限制作用 → 自然癱倒在地板上，之後慢慢停下。
    /// 關節不解除，所以四肢仍連在身上，只是完全不出力。
    /// </summary>
    public void GoLimp(float linearDrag, float angularDrag)
    {
        if (IsLimp) return;
        IsLimp = true;

        foreach (var limb in limbs)
        {
            if (limb == null || limb.body == null) continue;
            limb.targetAngle = 0f;
            limb.stiffnessScale = 0f;
            limb.body.constraints = RigidbodyConstraints2D.None; // 解除任何旋轉鎖定，才能整個攤平
            limb.body.drag = linearDrag;
            limb.body.angularDrag = angularDrag;
        }
    }

    #endregion

    #region 外觀

    /// <summary>把全身顯示組件的顏色設為指定顏色（受擊閃色用）。</summary>
    public void SetAllColors(Color color)
    {
        if (renderers == null) return;
        foreach (var sr in renderers)
            if (sr != null) sr.color = color;
    }

    /// <summary>全身顯示組件（供外部做淡出等演出）。</summary>
    public SpriteRenderer[] Renderers => renderers;

    #endregion
}
