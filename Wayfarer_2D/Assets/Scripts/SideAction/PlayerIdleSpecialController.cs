using Assets.Scripts.SideAction;
using UnityEngine;

/// <summary>
/// 特殊待機（長時間待機彩蛋）控制器：玩家長時間靜止不動時，播放一段
/// Start → Loop（循環數次）→ End 的特別待機演出，結束後自然回到平常的 Idle。
///
/// 流程：
///   1. 玩家站立、著地、沒有操作且水平速度趨近 0 → 累計靜止時間。
///   2. 靜止超過 idleTriggerTime → 播放 Player_Idle_Start（起手，只播一次）。
///   3. 起手播完 → 進入 Player_Idle_Loop（循環動態）；由本腳本控制循環次數
///      （loopCountMin ~ loopCountMax，每次進入時隨機取值）。
///   4. 循環達到指定次數 → 播放 Player_Idle_End（收手，只播一次）→ 回到平常 Idle。
///   5. 演出期間玩家一有操作（移動 / 跳躍 / 姿勢切換 / 攻擊投擲 / 離地 / 貼牆）→
///      立即終止演出，直接切回平常的 Idle。
///
/// 特殊待機的三個狀態由本腳本以 Animator.Play 直接驅動（狀態機內不需連線任何轉場）；
/// 平常的 Idle ↔ Walk 仍由 PlayerController2D 的 Speed 參數控制，兩套互不干擾。
/// 動畫狀態與 Clip 為專案既有資產（Assets/Animations/SideAction/Player/ 的 .anim 與 Player.controller）。
///
/// 掛在 Player Prefab 根物件上（與 PlayerController2D 同層），Animator 位於 Body 子物件。
/// </summary>
public class PlayerIdleSpecialController : MonoBehaviour
{
    [Header("組件引用")]
    [Tooltip("玩家控制器（讀取著地 / 姿勢 / 速度 / 按鍵設定；缺省時自動於自身或父物件尋找）。")]
    [SerializeField] private PlayerController2D playerController;

    [Tooltip("身體動畫器（與走路 / 待機共用，掛在 Body 子物件；缺省時自動於子物件尋找）。")]
    [SerializeField] private Animator animator;

    [Header("觸發設定")]
    [Tooltip("靜止不動多久（秒）後開始播放特殊待機。")]
    [Min(0f)][SerializeField] private float idleTriggerTime = 8f;

    [Tooltip("視為「靜止」的水平速度上限（小於此值才算沒在動）。")]
    [Min(0f)][SerializeField] private float stillSpeedThreshold = 0.05f;

    [Header("Loop 循環次數（由本腳本控制）")]
    [Tooltip("Loop 循環的最少次數。")]
    [Min(1)][SerializeField] private int loopCountMin = 3;

    [Tooltip("Loop 循環的最多次數（與最少相同 = 固定次數；每次進入特殊待機隨機取值）。")]
    [Min(1)][SerializeField] private int loopCountMax = 5;

    [Header("Animator 狀態名稱（需與控制器內一致）")]
    [Tooltip("平常的待機狀態名稱。")]
    [SerializeField] private string idleState = "Idle";

    [Tooltip("特殊待機起手狀態名稱。")]
    [SerializeField] private string startState = "Idle_Start";

    [Tooltip("特殊待機循環狀態名稱。")]
    [SerializeField] private string loopState = "Idle_Loop";

    [Tooltip("特殊待機收手狀態名稱。")]
    [SerializeField] private string endState = "Idle_End";

    /// <summary>演出階段。</summary>
    private enum Phase { Normal, Starting, Looping, Ending }

    private Phase phase = Phase.Normal;
    private float idleTimer;      // 靜止累計秒數
    private int targetLoops;      // 本次演出要循環的次數

    private void Awake()
    {
        if (playerController == null) playerController = GetComponent<PlayerController2D>();
        if (playerController == null) playerController = GetComponentInParent<PlayerController2D>();
        if (animator == null) animator = GetComponentInChildren<Animator>();

        // 防禦性檢查：缺少必要引用時給出中文提示並安全停用，不讓 NullReference 直接炸出
        if (playerController == null)
        {
            Debug.LogWarning("[PlayerIdleSpecialController] " + name +
                " 找不到 PlayerController2D，特殊待機已停用。");
            enabled = false;
            return;
        }
        if (animator == null)
        {
            Debug.LogWarning("[PlayerIdleSpecialController] " + name +
                " 找不到 Animator（應在 Body 子物件上），特殊待機已停用。");
            enabled = false;
        }
    }

    private void Update()
    {
        if (playerController == null || animator == null) return;

        // 尚未進入特殊待機：偵測是否靜止夠久
        if (phase == Phase.Normal)
        {
            TickIdleDetection();
            return;
        }

        // 演出期間：玩家一有操作立即中止，直接切回平常 Idle
        if (HasPlayerActed())
        {
            AbortToIdle();
            return;
        }

        AdvanceSequence();
    }

    /// <summary>靜止偵測：符合靜止條件就累計時間，超時開始特殊待機；一有動作就歸零。</summary>
    private void TickIdleDetection()
    {
        if (IsRestingStill())
        {
            idleTimer += Time.deltaTime;
            if (idleTimer >= idleTriggerTime) BeginSpecialIdle();
        }
        else
        {
            idleTimer = 0f;
        }
    }

    /// <summary>推進 Start → Loop → End → 回到平常 Idle 的演出流程。</summary>
    private void AdvanceSequence()
    {
        var st = animator.GetCurrentAnimatorStateInfo(0);
        switch (phase)
        {
            case Phase.Starting:
                // 起手播完（normalizedTime >= 1）→ 進入循環
                if (st.IsName(startState) && st.normalizedTime >= 1f)
                {
                    animator.Play(loopState, 0, 0f);
                    phase = Phase.Looping;
                }
                break;

            case Phase.Looping:
                // 循環狀態設為 Loop，normalizedTime 會持續累加，整數部分 = 已完成的循環次數
                if (st.IsName(loopState) && Mathf.FloorToInt(st.normalizedTime) >= targetLoops)
                {
                    animator.Play(endState, 0, 0f);
                    phase = Phase.Ending;
                }
                break;

            case Phase.Ending:
                // 收手播完 → 回到平常 Idle，恢復由 Speed 參數控制
                if (st.IsName(endState) && st.normalizedTime >= 1f)
                {
                    animator.Play(idleState, 0, 0f);
                    phase = Phase.Normal;
                    idleTimer = 0f;
                }
                break;
        }
    }

    /// <summary>開始特殊待機：隨機決定循環次數並播放起手。</summary>
    private void BeginSpecialIdle()
    {
        int max = Mathf.Max(loopCountMin, loopCountMax);
        targetLoops = Random.Range(loopCountMin, max + 1); // 上限為 exclusive，故 +1
        animator.Play(startState, 0, 0f);
        phase = Phase.Starting;
    }

    /// <summary>中止演出，立即切回平常 Idle 並重置靜止計時。</summary>
    private void AbortToIdle()
    {
        animator.Play(idleState, 0, 0f);
        phase = Phase.Normal;
        idleTimer = 0f;
    }

    /// <summary>是否處於可進入特殊待機的靜止狀態（站立、著地、沒操作、速度趨近 0、且正在播放平常 Idle）。</summary>
    private bool IsRestingStill()
    {
        if (!playerController.IsGrounded) return false;
        if (playerController.Posture != PlayerPostureType.Stand) return false;
        if (playerController.IsWallClinging) return false;
        if (Mathf.Abs(Input.GetAxisRaw("Horizontal")) > 0.01f) return false;
        if (Mathf.Abs(playerController.Velocity.x) > stillSpeedThreshold) return false;

        // 只有正在播放平常 Idle 時才進入特殊待機（避免走路 / 跳躍過程中誤觸）
        return animator.GetCurrentAnimatorStateInfo(0).IsName(idleState);
    }

    /// <summary>演出期間玩家是否有任何操作（含離地 / 貼牆等被動打斷）。</summary>
    private bool HasPlayerActed()
    {
        if (Mathf.Abs(Input.GetAxisRaw("Horizontal")) > 0.01f) return true;

        var cfg = playerController.Config;
        if (cfg != null)
        {
            if (KeyDown(cfg.jumpKey, cfg.jumpKeyAlt)) return true;
            if (KeyDown(cfg.crouchKey, cfg.crouchKeyAlt)) return true;
            if (KeyDown(cfg.standKey, cfg.standKeyAlt)) return true;
            if (KeyDown(cfg.attackKey, cfg.attackKeyAlt)) return true;
            if (KeyDown(cfg.throwKey, cfg.throwKeyAlt)) return true;
        }

        // 被動打斷：離地（掉落 / 被推）、貼牆、或水平速度突然變大
        if (!playerController.IsGrounded) return true;
        if (playerController.IsWallClinging) return true;
        if (Mathf.Abs(playerController.Velocity.x) > stillSpeedThreshold) return true;
        return false;
    }

    /// <summary>主鍵或替代鍵任一被按下（None 視為未設定，略過）。</summary>
    private static bool KeyDown(KeyCode key, KeyCode altKey)
    {
        return (key != KeyCode.None && Input.GetKeyDown(key)) ||
               (altKey != KeyCode.None && Input.GetKeyDown(altKey));
    }

    private void OnDisable()
    {
        // 中途被停用時把動畫拉回平常 Idle，避免卡在特殊待機狀態
        if (phase != Phase.Normal && animator != null)
            animator.Play(idleState, 0, 0f);
        phase = Phase.Normal;
        idleTimer = 0f;
    }
}
