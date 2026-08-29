using UnityEngine;

/// <summary>
/// 2D 橫向攝影機跟隨：平滑跟隨目標（SmoothDamp），並依玩家面向做前瞻偏移
/// （Look-Ahead，讓玩家前進方向保留較多視野，參考 Hollow Knight / Ori 的鏡頭手感）。
/// target 可為任何 Transform；有指定 player 時才啟用面向前瞻。
///
/// 同時提供「視野（縮放）」控制（僅供開發調整，玩家在遊戲中不能改視野）：
///   ‧ Inspector 調整 viewSize（正交相機的 orthographicSize＝畫面高度的一半），編輯模式即時預覽。
///   ‧ 編輯器測試用快捷鍵（預設 - / = / 滾輪）只在 Unity Editor 內作用，打包後的遊戲完全不讀取，
///     方便在 Play 模式邊玩邊找合適的數值，找到後回填 viewSize。
///   ‧ 其他系統可呼叫 SetViewSize / ZoomBy / ResetViewSize（例如過場拉遠、Boss 戰拉近）。
/// </summary>
[RequireComponent(typeof(Camera))]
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

    [Header("視野（縮放）")]
    [Tooltip("基準視野大小＝正交相機的 orthographicSize（畫面高度的一半，單位為世界單位）。數值越大，看到的範圍越廣。例：12 表示畫面上下共 24 個單位高。")]
    [Min(0.1f)][SerializeField] private float viewSize = 12f;

    [Tooltip("啟動時把基準視野套用到相機。關閉則沿用 Camera 元件上原本的設定（由其他系統控制視野時使用）。")]
    [SerializeField] private bool applyViewSizeOnAwake = true;

    [Tooltip("視野變化的平滑時間（0 = 立即切換，越大縮放越慢越柔和）。")]
    [Min(0f)][SerializeField] private float zoomSmoothTime = 0.2f;

    [Tooltip("視野可縮到的最小值（拉最近）。")]
    [Min(0.1f)][SerializeField] private float minViewSize = 3f;

    [Tooltip("視野可放到的最大值（拉最遠）。")]
    [Min(0.1f)][SerializeField] private float maxViewSize = 20f;

    [Header("視野快捷鍵（僅 Unity Editor 內有效，打包後玩家無法調整）")]
    [Tooltip("在 Unity Editor 的 Play 模式中，是否啟用縮放快捷鍵方便試視野。打包出去的遊戲完全不會讀取這些按鍵，玩家無法改變視野。")]
    [SerializeField] private bool editorZoomShortcuts = true;

    [Tooltip("按住縮放鍵時的變化速度（單位 / 秒）。")]
    [Min(0f)][SerializeField] private float keyZoomSpeed = 6f;

    [Tooltip("拉遠（看得更廣）的按鍵。")]
    [SerializeField] private KeyCode zoomOutKey = KeyCode.Minus;

    [Tooltip("拉遠（替代鍵，None = 不使用）。")]
    [SerializeField] private KeyCode zoomOutKeyAlt = KeyCode.KeypadMinus;

    [Tooltip("拉近（看得更細）的按鍵。")]
    [SerializeField] private KeyCode zoomInKey = KeyCode.Equals;

    [Tooltip("拉近（替代鍵，None = 不使用）。")]
    [SerializeField] private KeyCode zoomInKeyAlt = KeyCode.KeypadPlus;

    [Tooltip("恢復成基準視野的按鍵（None = 不使用）。")]
    [SerializeField] private KeyCode resetViewKey = KeyCode.Alpha0;

    [Tooltip("是否用滑鼠滾輪縮放。")]
    [SerializeField] private bool useMouseWheelZoom = true;

    [Tooltip("滾輪每一格改變的視野量。")]
    [Min(0f)][SerializeField] private float mouseWheelStep = 1.5f;

    private Camera cam;              // 本物件上的相機
    private Vector3 velocity;        // 位置 SmoothDamp 的內部速度快取
    private float targetViewSize;    // 目前的目標視野（縮放後要趨近的值）
    private float defaultViewSize;   // 基準視野（ResetViewSize 用）
    private float zoomVelocity;      // 視野 SmoothDamp 的內部速度快取

    /// <summary>目前的目標視野大小（設定時會被限制在 min / maxViewSize 之間）。</summary>
    public float ViewSize
    {
        get { return targetViewSize; }
        set { SetViewSize(value); }
    }

    private void Awake()
    {
        cam = GetComponent<Camera>();

        if (target == null)
            Debug.LogWarning("[CameraFollow2D] " + name + " 未指定跟隨目標 target，攝影機將不會移動。");

        if (cam == null)
        {
            Debug.LogWarning("[CameraFollow2D] " + name + " 上找不到 Camera 元件，視野（縮放）功能將停用。");
            return;
        }

        if (!cam.orthographic)
            Debug.LogWarning("[CameraFollow2D] " + name + " 的相機不是正交（Orthographic）模式，2D 橫向遊戲請把 Camera 的 Projection 設為 Orthographic，否則視野調整不會生效。");

        defaultViewSize = ClampViewSize(viewSize);
        targetViewSize = applyViewSizeOnAwake ? defaultViewSize : cam.orthographicSize;
        cam.orthographicSize = targetViewSize; // 開場即定位，避免從舊視野漸變過去
    }

#if UNITY_EDITOR
    // 縮放快捷鍵只在 Unity Editor 內編譯，打包後的遊戲沒有這段程式碼，玩家無從調整視野。
    private void Update()
    {
        if (editorZoomShortcuts) ReadZoomInput();
    }
#endif

    private void LateUpdate()
    {
        ApplyZoom();

        if (target == null) return;

        Vector3 desired = target.position + offset;
        if (player != null) desired.x += player.FacingSign * lookAheadX; // 面向前瞻

        transform.position = Vector3.SmoothDamp(transform.position, desired, ref velocity, smoothTime);
    }

    /// <summary>讀取縮放輸入（按鍵持續縮放、滾輪逐格縮放、重設鍵回到基準視野）。只由 Editor 的 Update 呼叫。</summary>
    private void ReadZoomInput()
    {
        if (cam == null) return;

        float delta = 0f;

        if (IsKeyHeld(zoomOutKey) || IsKeyHeld(zoomOutKeyAlt)) delta += keyZoomSpeed * Time.unscaledDeltaTime;
        if (IsKeyHeld(zoomInKey) || IsKeyHeld(zoomInKeyAlt)) delta -= keyZoomSpeed * Time.unscaledDeltaTime;

        if (useMouseWheelZoom)
        {
            float wheel = Input.GetAxis("Mouse ScrollWheel");
            // 滾輪每格的 axis 值約 ±0.1，乘 10 換算成「一格 = mouseWheelStep」；向前滾（正值）= 拉近
            if (!Mathf.Approximately(wheel, 0f)) delta -= wheel * mouseWheelStep * 10f;
        }

        if (!Mathf.Approximately(delta, 0f)) ZoomBy(delta);

        if (resetViewKey != KeyCode.None && Input.GetKeyDown(resetViewKey)) ResetViewSize();
    }

    /// <summary>把目前視野平滑趨近目標視野。</summary>
    private void ApplyZoom()
    {
        if (cam == null || !cam.orthographic) return;

        if (zoomSmoothTime <= 0f)
        {
            cam.orthographicSize = targetViewSize;
            return;
        }

        cam.orthographicSize = Mathf.SmoothDamp(
            cam.orthographicSize, targetViewSize, ref zoomVelocity, zoomSmoothTime, Mathf.Infinity, Time.unscaledDeltaTime);
    }

    private static bool IsKeyHeld(KeyCode key)
    {
        return key != KeyCode.None && Input.GetKey(key);
    }

    private float ClampViewSize(float value)
    {
        // 防呆：min / max 若被填反了也能正常運作
        float lo = Mathf.Min(minViewSize, maxViewSize);
        float hi = Mathf.Max(minViewSize, maxViewSize);
        return Mathf.Clamp(value, lo, hi);
    }

    /// <summary>直接指定視野大小（會自動限制在 min / maxViewSize 之間）。</summary>
    public void SetViewSize(float newSize)
    {
        targetViewSize = ClampViewSize(newSize);
    }

    /// <summary>相對調整視野大小（正值 = 拉遠看更廣，負值 = 拉近）。</summary>
    public void ZoomBy(float delta)
    {
        SetViewSize(targetViewSize + delta);
    }

    /// <summary>恢復成 Inspector 設定的基準視野。</summary>
    public void ResetViewSize()
    {
        SetViewSize(defaultViewSize);
    }

    /// <summary>更新基準視野並立即套用（供關卡 / 過場切換不同視野時使用）。</summary>
    public void SetDefaultViewSize(float newDefault, bool applyNow = true)
    {
        viewSize = newDefault;
        defaultViewSize = ClampViewSize(newDefault);
        if (applyNow) SetViewSize(defaultViewSize);
    }

    /// <summary>設定跟隨目標（供生成玩家後動態綁定）。</summary>
    public void SetTarget(Transform newTarget, PlayerController2D newPlayer = null)
    {
        target = newTarget;
        player = newPlayer;
    }

#if UNITY_EDITOR
    /// <summary>編輯模式下改 Inspector 的 viewSize 就能在 Game 視窗即時看到結果。</summary>
    private void OnValidate()
    {
        if (maxViewSize < minViewSize) maxViewSize = minViewSize;

        if (Application.isPlaying)
        {
            defaultViewSize = ClampViewSize(viewSize);
            SetViewSize(defaultViewSize);
            return;
        }

        var editorCam = GetComponent<Camera>();
        if (editorCam != null && editorCam.orthographic && applyViewSizeOnAwake)
            editorCam.orthographicSize = ClampViewSize(viewSize);
    }
#endif
}
