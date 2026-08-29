using UnityEngine;

/// <summary>
/// 落下動畫控制器：玩家「非跳躍地」離地（走出平台邊緣 / 被推落 / 向下穿越單向平台）時，
/// 播放 Fall_Start（開始下墜），接著播放 Fall（下墜姿勢，只播一次並停在最後一 frame），
/// 落地後接 Fall_End（落地）再回到平常的 Idle / Walk。邏輯與 PlayerJumpAnimController 相同，
/// 差別只在觸發條件：
///   - 跳躍（起跳有向上初速）→ 由 PlayerJumpAnimController 處理。
///   - 落下（離地當下沒有向上速度）→ 由本腳本處理。
///
/// 流程：
///   1. 從著地變離地、且離地當下垂直速度不向上 → 播放 Player_Fall_Start。
///   2. 起始播完 → 進入 Player_Fall（只播一次，停在最後一 frame 維持下墜姿勢）。
///   3. 再次著地 → 播放 Player_Fall_End（落地）。
///   4. 落地播完 → 回到平常 Idle（恢復由 Speed 參數控制 Idle ↔ Walk）。
///
/// 若下墜途中玩家起跳（土狼時間內起跳）→ 收到 OnJumped 事件即中止落下演出，改由跳躍接手。
/// 三個狀態由本腳本以 Animator.Play 直接驅動（狀態機內不需連線），與 Speed 驅動的
/// Idle ↔ Walk、特殊待機、跳躍互不干擾。
///
/// 掛在 Player Prefab 根物件上（與 PlayerController2D 同層），Animator 位於 Body 子物件。
/// 動畫狀態與 Clip 為專案既有資產（Assets/Animations/SideAction/Player/ 的 .anim 與 Player.controller）。
/// </summary>
[DefaultExecutionOrder(100)]
public class PlayerFallAnimController : MonoBehaviour
{
    [Header("組件引用")]
    [Tooltip("玩家控制器（讀取著地狀態 / 垂直速度、訂閱 OnJumped；缺省時自動於自身或父物件尋找）。")]
    [SerializeField] private PlayerController2D playerController;

    [Tooltip("身體動畫器（與走路 / 待機共用，掛在 Body 子物件；缺省時自動於子物件尋找）。")]
    [SerializeField] private Animator animator;

    [Header("觸發設定")]
    [Tooltip("離地當下垂直速度低於此值才視為「落下」（高於此值代表向上起跳，交由跳躍動畫處理）。")]
    [SerializeField] private float fallStartVelocityThreshold = 0.05f;

    [Tooltip("離地要持續超過此秒數才確認為落下。短於此的瞬間離地（走過不同材質地板的接縫 / 微小高低差、物理微彈跳）會被忽略，不會誤判成落下；也等同落下動畫的土狼寬限。")]
    [SerializeField] private float fallGraceTime = 0.08f;

    [Header("Animator 狀態名稱（需與控制器內一致）")]
    [Tooltip("平常的待機狀態名稱（落地後回到此狀態）。")]
    [SerializeField] private string idleState = "Idle";

    [Tooltip("開始下墜狀態名稱。")]
    [SerializeField] private string startState = "Fall_Start";

    [Tooltip("下墜狀態名稱（只播一次，停在最後一 frame）。")]
    [SerializeField] private string airState = "Fall";

    [Tooltip("落地狀態名稱。")]
    [SerializeField] private string endState = "Fall_End";

    /// <summary>演出階段。</summary>
    private enum Phase { None, Starting, Air, Ending }

    private Phase phase = Phase.None;
    private bool wasGrounded = true;   // 上一幀是否著地（用來抓「離地」的瞬間）
    private bool hasLeftGround;        // 本次落下是否已真的離地
    private bool pendingFall;          // 已「非跳躍地」離地、疑似落下，等待 grace 確認（過接縫 / 小落差會在 grace 內取消）
    private float airborneTimer;       // 疑似落下的持續離地時間（超過 fallGraceTime 才確認）

    private void Awake()
    {
        if (playerController == null) playerController = GetComponent<PlayerController2D>();
        if (playerController == null) playerController = GetComponentInParent<PlayerController2D>();
        if (animator == null) animator = GetComponentInChildren<Animator>();

        // 防禦性檢查：缺少必要引用時給出中文提示並安全停用，不讓 NullReference 直接炸出
        if (playerController == null)
        {
            Debug.LogWarning("[PlayerFallAnimController] " + name +
                " 找不到 PlayerController2D，落下動畫已停用。");
            enabled = false;
            return;
        }
        if (animator == null)
        {
            Debug.LogWarning("[PlayerFallAnimController] " + name +
                " 找不到 Animator（應在 Body 子物件上），落下動畫已停用。");
            enabled = false;
        }
    }

    private void OnEnable()
    {
        if (playerController != null) playerController.OnJumped += HandleJumped;
    }

    private void OnDisable()
    {
        if (playerController != null) playerController.OnJumped -= HandleJumped;

        // 中途被停用時把動畫拉回平常 Idle，避免卡在落下狀態
        if (phase != Phase.None && animator != null) animator.Play(idleState, 0, 0f);
        phase = Phase.None;
        pendingFall = false;
        airborneTimer = 0f;
    }

    /// <summary>玩家起跳 → 落下演出讓位給跳躍（土狼時間內從邊緣起跳的情況）。</summary>
    private void HandleJumped()
    {
        phase = Phase.None; // 只中止落下，不播 Idle；由 PlayerJumpAnimController 接手播 Jump_Start
        pendingFall = false; // 取消 grace 期間的疑似落下（土狼跳在確認落下前起跳）
        airborneTimer = 0f;
    }

    private void Update()
    {
        if (playerController == null || animator == null) return;

        bool grounded = playerController.IsGrounded;

        // 尚未進入落下演出：偵測「非跳躍地離地」，再以 grace 去彈跳確認
        if (phase == Phase.None)
        {
            // 剛離地的瞬間分類：向上起跳交給跳躍動畫；否則進入「疑似落下」計時
            if (wasGrounded && !grounded &&
                playerController.Velocity.y <= fallStartVelocityThreshold)
            {
                pendingFall = true;
                airborneTimer = 0f;
            }

            if (pendingFall)
            {
                if (grounded)
                {
                    // grace 內又著地 → 只是走過接縫 / 小落差的瞬間離地，取消，不播落下
                    pendingFall = false;
                }
                else
                {
                    airborneTimer += Time.deltaTime;
                    if (airborneTimer >= fallGraceTime)
                    {
                        // 確認離地夠久才是真的落下
                        animator.Play(startState, 0, 0f);
                        phase = Phase.Starting;
                        hasLeftGround = true;
                        pendingFall = false;
                    }
                }
            }

            wasGrounded = grounded;
            return;
        }

        wasGrounded = grounded;
        if (!grounded) hasLeftGround = true;

        // 已真的離地後再次著地 → 播放落地（不論此時是起始段或下墜段）
        if ((phase == Phase.Starting || phase == Phase.Air) && hasLeftGround && grounded)
        {
            animator.Play(endState, 0, 0f);
            phase = Phase.Ending;
            return;
        }

        var st = animator.GetCurrentAnimatorStateInfo(0);
        switch (phase)
        {
            case Phase.Starting:
                // 起始播完 → 進入下墜（只播一次，停在最後一 frame）
                if (st.IsName(startState) && st.normalizedTime >= 1f)
                {
                    animator.Play(airState, 0, 0f);
                    phase = Phase.Air;
                }
                break;

            case Phase.Air:
                // 停在最後一 frame 維持下墜姿勢，等待落地（落地由上方著地判斷處理）
                break;

            case Phase.Ending:
                // 落地播完 → 回到平常 Idle（恢復 Speed 驅動的 Idle ↔ Walk）
                if (st.IsName(endState) && st.normalizedTime >= 1f)
                {
                    animator.Play(idleState, 0, 0f);
                    phase = Phase.None;
                }
                break;
        }
    }
}
