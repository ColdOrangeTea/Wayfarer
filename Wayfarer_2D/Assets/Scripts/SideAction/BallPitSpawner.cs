using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 球池生成器：在指定範圍內灑下一堆彈力球，並提供 Play 中的測試操作
/// （補球、爆量灑球、爆炸推開、清空重來），用來檢驗碰撞、堆疊與彈跳手感。
///
/// 每顆球生成時會呼叫 BouncyBall2D.Randomize()，依設定表的隨機範圍抽大小與顏色，
/// 所以一份設定表就能灑出大小不一的一池球；想換成別種球，換掉 configOverride 即可。
///
/// 另外提供「彈跳門檻」的全域物理設定：Unity 2D 會把低於 Physics2D 速度門檻的碰撞
/// 視為非彈性碰撞（球彈幾下就不彈了）。想讓球一直彈，把門檻調小 —— 注意這是全域設定，
/// 會影響同場景的所有物理物件。
/// </summary>
public class BallPitSpawner : MonoBehaviour
{
    [Header("生成對象")]
    [Tooltip("要生成的彈力球 Prefab（Assets/Prefabs/SideAction/BouncyBall.prefab）。")]
    [SerializeField] private GameObject ballPrefab;

    [Tooltip("覆寫球的參數設定表（留空 = 用 Prefab 上原本指定的那份）。指定不同設定表就能灑出不同種類的球。")]
    [SerializeField] private BouncyBallConfigData configOverride;

    [Tooltip("生成的球放在這個父物件底下（留空會自動建立一個名為 Balls 的子物件）。")]
    [SerializeField] private Transform ballContainer;

    [Header("初始生成")]
    [Tooltip("遊戲開始時自動灑球。")]
    [SerializeField] private bool spawnOnStart = true;

    [Tooltip("開場灑幾顆球。")]
    [Min(0)] [SerializeField] private int initialCount = 40;

    [Tooltip("生成範圍（以本物件為中心的矩形，寬 × 高）。球會在這個範圍內隨機出現後落下。")]
    [SerializeField] private Vector2 spawnAreaSize = new Vector2(18f, 5f);

    [Tooltip("生成範圍相對本物件的位移。")]
    [SerializeField] private Vector2 spawnAreaOffset = Vector2.zero;

    [Tooltip("每顆球生成時隨機抽大小與顏色（依設定表的 radiusVariation 與配色方式）。")]
    [SerializeField] private bool randomizeEachBall = true;

    [Tooltip("生成時給球一點隨機初速（讓開場更亂、更快看到碰撞）。0 = 靜靜落下。")]
    [Min(0f)] [SerializeField] private float spawnRandomSpeed = 2f;

    [Tooltip("場上球數上限（含手動擺放的球不計）。避免一直按補球把場面炸掉。")]
    [Min(1)] [SerializeField] private int maxBalls = 300;

    [Header("測試按鍵（Play 模式）")]
    [Tooltip("補一顆球。")]
    [SerializeField] private KeyCode spawnKey = KeyCode.B;

    [Tooltip("補球時生在滑鼠位置（取消勾選 = 生在生成範圍內隨機位置）。")]
    [SerializeField] private bool spawnAtMouse = true;

    [Tooltip("一次爆量灑球。")]
    [SerializeField] private KeyCode burstKey = KeyCode.N;

    [Tooltip("爆量灑球一次生幾顆。")]
    [Min(1)] [SerializeField] private int burstCount = 20;

    [Tooltip("以滑鼠位置為中心把附近的球炸開（測試連鎖碰撞）。")]
    [SerializeField] private KeyCode explodeKey = KeyCode.E;

    [Tooltip("爆炸推力（脈衝）。球越重被推得越少，符合直覺。")]
    [Min(0f)] [SerializeField] private float explodeForce = 22f;

    [Tooltip("爆炸影響半徑。")]
    [Min(0.1f)] [SerializeField] private float explodeRadius = 6f;

    [Tooltip("清空場上由本生成器產生的球。")]
    [SerializeField] private KeyCode clearKey = KeyCode.Backspace;

    [Tooltip("清空後重新灑一次（重置球池）。")]
    [SerializeField] private KeyCode resetKey = KeyCode.R;

    [Header("物理環境（全域 Physics2D 設定，Start 時套用）")]
    [Tooltip("套用下面的彈跳速度門檻。注意這是全域設定，會影響場景中所有物理物件。")]
    [SerializeField] private bool applyBounceThreshold = true;

    [Tooltip("低於這個相對速度的碰撞會被當成不彈（Unity 預設 1）。調小 = 球會一直彈細碎的小跳，調大 = 很快就安靜下來。")]
    [Min(0f)] [SerializeField] private float bounceVelocityThreshold = 0.25f;

    /// <summary>本生成器產生的球（清空 / 爆炸 / 計數都以這份清單為準，不會動到手動擺的球）。</summary>
    private readonly List<BouncyBall2D> spawned = new List<BouncyBall2D>();

    /// <summary>目前場上由本生成器產生的球數。</summary>
    public int BallCount
    {
        get { Prune(); return spawned.Count; }
    }

    private void Start()
    {
        if (applyBounceThreshold) Physics2D.bounceThreshold = bounceVelocityThreshold;

        if (ballPrefab == null)
        {
            Debug.LogWarning("[BallPitSpawner] " + name + " 沒有指定彈力球 Prefab（ballPrefab），不會生成任何球。" +
                "請在 Inspector 指定，或執行 Tools → SideAction → 彈力球與球池 產生一份。", this);
            return;
        }

        if (spawnOnStart) SpawnBurst(initialCount);
    }

    private void Update()
    {
        if (ballPrefab == null) return;

        if (Input.GetKeyDown(spawnKey))
            SpawnBall(spawnAtMouse ? MouseWorldPosition(RandomPointInArea()) : RandomPointInArea());

        if (Input.GetKeyDown(burstKey)) SpawnBurst(burstCount);

        if (Input.GetKeyDown(explodeKey)) Explode(MouseWorldPosition(transform.position));

        if (Input.GetKeyDown(clearKey)) ClearAll();

        if (Input.GetKeyDown(resetKey)) { ClearAll(); SpawnBurst(initialCount); }
    }

    #region 對外接口

    /// <summary>在生成範圍內隨機灑下指定數量的球（受場上球數上限限制）。</summary>
    public void SpawnBurst(int count)
    {
        for (int i = 0; i < count; i++)
        {
            if (SpawnBall(RandomPointInArea()) == null) break; // 到上限或 Prefab 有問題就停手
        }
    }

    /// <summary>在指定位置生成一顆球；到達上限或缺 Prefab 時回傳 null。</summary>
    public BouncyBall2D SpawnBall(Vector2 position)
    {
        if (ballPrefab == null) return null;

        Prune();
        if (spawned.Count >= maxBalls) return null;

        var container = EnsureContainer();
        var go = Instantiate(ballPrefab, position, Quaternion.identity, container);

        var ball = go.GetComponent<BouncyBall2D>();
        if (ball == null)
        {
            Debug.LogWarning("[BallPitSpawner] 指定的 Prefab「" + ballPrefab.name + "」上沒有 BouncyBall2D，" +
                "球仍會生成但無法套用設定表。", this);
            return null;
        }

        if (configOverride != null) ball.SetConfig(configOverride, false);
        if (randomizeEachBall) ball.Randomize();
        else ball.ApplyConfig();

        if (spawnRandomSpeed > 0f)
            ball.Kick(Random.insideUnitCircle * spawnRandomSpeed * ball.Body.mass);

        spawned.Add(ball);
        return ball;
    }

    /// <summary>清空本生成器產生的所有球。</summary>
    public void ClearAll()
    {
        for (int i = 0; i < spawned.Count; i++)
            if (spawned[i] != null) Destroy(spawned[i].gameObject);

        spawned.Clear();
    }

    /// <summary>以指定位置為中心把附近的球炸開（距離越近推得越強）。</summary>
    public void Explode(Vector2 center)
    {
        Prune();

        for (int i = 0; i < spawned.Count; i++)
        {
            var ball = spawned[i];
            if (ball == null) continue;

            Vector2 delta = (Vector2)ball.transform.position - center;
            float distance = delta.magnitude;
            if (distance > explodeRadius) continue;

            // 距離衰減：中心最強，邊緣為 0；正中心時給一個隨機方向避免除以 0
            Vector2 direction = distance > 0.001f ? delta / distance : Random.insideUnitCircle.normalized;
            float falloff = 1f - (distance / explodeRadius);

            ball.Kick(direction * explodeForce * falloff, Random.Range(-explodeForce, explodeForce) * falloff);
        }
    }

    #endregion

    #region 內部

    /// <summary>取得（必要時建立）放球用的父物件，避免 Hierarchy 被幾百顆球洗版。</summary>
    private Transform EnsureContainer()
    {
        if (ballContainer != null) return ballContainer;

        var existing = transform.Find("Balls");
        if (existing != null) { ballContainer = existing; return ballContainer; }

        var go = new GameObject("Balls");
        go.transform.SetParent(transform, false);
        ballContainer = go.transform;
        return ballContainer;
    }

    private Vector2 RandomPointInArea()
    {
        Vector2 center = (Vector2)transform.position + spawnAreaOffset;
        return center + new Vector2(
            Random.Range(-spawnAreaSize.x * 0.5f, spawnAreaSize.x * 0.5f),
            Random.Range(-spawnAreaSize.y * 0.5f, spawnAreaSize.y * 0.5f));
    }

    /// <summary>滑鼠的世界座標；沒有主攝影機時退回備援位置（不讓功能整個壞掉）。</summary>
    private Vector2 MouseWorldPosition(Vector2 fallback)
    {
        var cam = Camera.main;
        if (cam == null) return fallback;

        Vector3 screen = Input.mousePosition;
        screen.z = Mathf.Abs(cam.transform.position.z - transform.position.z); // 正交攝影機用距離換算平面
        return cam.ScreenToWorldPoint(screen);
    }

    /// <summary>清掉已被銷毀的球（清單才不會愈長愈臭）。</summary>
    private void Prune()
    {
        for (int i = spawned.Count - 1; i >= 0; i--)
            if (spawned[i] == null) spawned.RemoveAt(i);
    }

    private void OnDrawGizmosSelected()
    {
        Gizmos.color = new Color(0.4f, 0.9f, 1f, 0.35f);
        Gizmos.DrawCube((Vector2)transform.position + spawnAreaOffset, spawnAreaSize);
        Gizmos.color = new Color(0.4f, 0.9f, 1f, 0.9f);
        Gizmos.DrawWireCube((Vector2)transform.position + spawnAreaOffset, spawnAreaSize);
    }

    #endregion
}
