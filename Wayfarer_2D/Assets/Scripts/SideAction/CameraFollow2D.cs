using UnityEngine;

/// <summary>
/// 2D 橫向攝影機跟隨：平滑跟隨目標（SmoothDamp），並依玩家面向做前瞻偏移
/// （Look-Ahead，讓玩家前進方向保留較多視野，參考 Hollow Knight / Ori 的鏡頭手感）。
/// target 可為任何 Transform；有指定 player 時才啟用面向前瞻。
/// </summary>
public class CameraFollow2D : MonoBehaviour
{
    [Header("跟隨目標")]
    [Tooltip("跟隨的目標（通常為玩家）。")]
    [SerializeField] private Transform target;

    [Tooltip("玩家控制器（可選，用於依面向做前瞻偏移）。")]
    [SerializeField] private PlayerController2D player;

    [Header("跟隨參數")]
    [Tooltip("相對目標的位置偏移（Z 需為負值以看向場景）。")]
    [SerializeField] private Vector3 offset = new Vector3(0f, 1f, -10f);

    [Tooltip("平滑時間（越小跟得越緊）。")]
    [Min(0.01f)][SerializeField] private float smoothTime = 0.5f;

    [Tooltip("面向前瞻的水平偏移量（玩家前進方向多留的視野）。")]
    [Min(0f)][SerializeField] private float lookAheadX = 1f;

    private Vector3 velocity; // SmoothDamp 的內部速度快取

    private void Awake()
    {
        if (target == null)
            Debug.LogWarning("[CameraFollow2D] " + name + " 未指定跟隨目標 target，攝影機將不會移動。");
    }

    private void LateUpdate()
    {
        if (target == null) return;

        Vector3 desired = target.position + offset;
        if (player != null) desired.x += player.FacingSign * lookAheadX; // 面向前瞻

        transform.position = Vector3.SmoothDamp(transform.position, desired, ref velocity, smoothTime);
    }

    /// <summary>設定跟隨目標（供生成玩家後動態綁定）。</summary>
    public void SetTarget(Transform newTarget, PlayerController2D newPlayer = null)
    {
        target = newTarget;
        player = newPlayer;
    }
}
