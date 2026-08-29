using UnityEngine;

/// <summary>
/// 跳躍動畫控制器：玩家起跳時播放 Jump_Start（起跳），接著播放 Jump
/// （上升 / 滯空姿勢，只播一次並停在最後一 frame），落地後接 Jump_End（落地）
/// 再回到平常的 Idle / Walk。
///
/// 流程：
///   1. PlayerController2D 觸發 OnJumped（一般跳 / 趴下跳 / 蹬牆跳）→ 播放 Player_Jump_Start。
///   2. 起跳播完 → 進入 Player_Jump（只播一次，停在最後一 frame 維持滯空姿勢）。
///   3. 離地後再次著地 → 播放 Player_Jump_End（落地）。
///   4. 落地播完 → 回到平常 Idle（恢復由 Speed 參數控制 Idle ↔ Walk）。
///
/// 三個狀態由本腳本以 Animator.Play 直接驅動（狀態機內不需連線）；與 Speed 驅動的
/// Idle ↔ Walk、以及 PlayerIdleSpecialController 的特殊待機互不干擾
/// （起跳離地會讓特殊待機自動中止）。本腳本以較後的執行順序（DefaultExecutionOrder）
/// 運作，確保起跳當幀的動畫切換優先於特殊待機的中止。
///
/// 掛在 Player Prefab 根物件上（與 PlayerController2D 同層），Animator 位於 Body 子物件。
/// 動畫狀態與 Clip 為專案既有資產（Assets/Animations/SideAction/Player/ 的 .anim 與 Player.controller）。
/// </summary>
[DefaultExecutionOrder(100)]
public class PlayerJumpAnimController : MonoBehaviour
{
    [Header("組件引用")]
    [Tooltip("玩家控制器（訂閱 OnJumped、讀取著地狀態；缺省時自動於自身或父物件尋找）。")]
    [SerializeField] private PlayerController2D playerController;

    [Tooltip("身體動畫器（與走路 / 待機共用，掛在 Body 子物件；缺省時自動於子物件尋找）。")]
    [SerializeField] private Animator animator;

    [Header("Animator 狀態名稱（需與控制器內一致）")]
    [Tooltip("平常的待機狀態名稱（落地後回到此狀態）。")]
    [SerializeField] private string idleState = "Idle";

    [Tooltip("起跳狀態名稱。")]
    [SerializeField] private string startState = "Jump_Start";

    [Tooltip("上升 / 滯空狀態名稱（只播一次，停在最後一 frame）。")]
    [SerializeField] private string airState = "Jump";

    [Tooltip("落地狀態名稱。")]
    [SerializeField] private string endState = "Jump_End";

    [Header("保險")]
    [Tooltip("起跳後若幾乎沒離地就持續貼在地面（例如矮通道蹲跳，起跳速度當幀被天花板抵銷、人沒真的離地），持續超過此秒數就直接收尾回 Idle，避免卡在跳躍狀態。")]
    [SerializeField] private float landRecoveryTime = 0.08f;

    /// <summary>演出階段。</summary>
    private enum Phase { None, Starting, Air, Ending }

    private Phase phase = Phase.None;
    private bool jumpRequested;   // OnJumped 觸發後待處理旗標（事件在 FixedUpdate 觸發，Update 才切動畫）
    private bool hasLeftGround;   // 本次跳躍是否已真的離地（避免起跳當幀就誤判落地）
    private float groundedSettleTimer; // 起跳/滯空階段持續貼地的累計時間（逾時強制收尾，避免卡在跳躍狀態）

    private void Awake()
    {
        if (playerController == null) playerController = GetComponent<PlayerController2D>();
        if (playerController == null) playerController = GetComponentInParent<PlayerController2D>();
        if (animator == null) animator = GetComponentInChildren<Animator>();

        // 防禦性檢查：缺少必要引用時給出中文提示並安全停用，不讓 NullReference 直接炸出
        if (playerController == null)
        {
            Debug.LogWarning("[PlayerJumpAnimController] " + name +
                " 找不到 PlayerController2D，跳躍動畫已停用。");
            enabled = false;
            return;
        }
        if (animator == null)
        {
            Debug.LogWarning("[PlayerJumpAnimController] " + name +
                " 找不到 Animator（應在 Body 子物件上），跳躍動畫已停用。");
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

        // 中途被停用時把動畫拉回平常 Idle，避免卡在跳躍狀態
        if (phase != Phase.None && animator != null) animator.Play(idleState, 0, 0f);
        phase = Phase.None;
        jumpRequested = false;
        groundedSettleTimer = 0f;
    }

    /// <summary>PlayerController2D 起跳事件（於 FixedUpdate 觸發，這裡只記旗標，Update 再處理動畫）。</summary>
    private void HandleJumped()
    {
        jumpRequested = true;
    }

    private void Update()
    {
        if (playerController == null || animator == null) return;

        // 起跳（含滯空中的蹬牆跳）→ 重新從 Jump_Start 播起
        if (jumpRequested)
        {
            jumpRequested = false;
            animator.Play(startState, 0, 0f);
            phase = Phase.Starting;
            hasLeftGround = false;
            groundedSettleTimer = 0f;
            return;
        }

        if (phase == Phase.None) return;

        bool grounded = playerController.IsGrounded;
        if (!grounded) hasLeftGround = true;

        // 已真的離地後再次著地 → 播放落地（不論此時是起跳段或滯空段）
        if ((phase == Phase.Starting || phase == Phase.Air) && hasLeftGround && grounded)
        {
            animator.Play(endState, 0, 0f);
            phase = Phase.Ending;
            groundedSettleTimer = 0f;
            return;
        }

        // 保險：起跳當幀速度被天花板抵銷、人其實沒離地（矮通道蹲跳）時，hasLeftGround 永遠抓不到，
        // 會卡在 Jump。若起跳/滯空階段持續貼地且沒有向上速度，逾時就直接收尾回 Idle。
        if (phase == Phase.Starting || phase == Phase.Air)
        {
            if (grounded && playerController.Velocity.y <= 0.05f)
            {
                groundedSettleTimer += Time.deltaTime;
                if (groundedSettleTimer >= landRecoveryTime)
                {
                    animator.Play(endState, 0, 0f);
                    phase = Phase.Ending;
                    groundedSettleTimer = 0f;
                    return;
                }
            }
            else
            {
                groundedSettleTimer = 0f; // 一旦離地或向上，代表是正常跳躍，歸零
            }
        }

        var st = animator.GetCurrentAnimatorStateInfo(0);
        switch (phase)
        {
            case Phase.Starting:
                // 起跳播完 → 進入滯空（只播一次，停在最後一 frame）
                if (st.IsName(startState) && st.normalizedTime >= 1f)
                {
                    animator.Play(airState, 0, 0f);
                    phase = Phase.Air;
                }
                break;

            case Phase.Air:
                // 停在最後一 frame 維持滯空姿勢，等待落地（落地由上方著地判斷處理）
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
