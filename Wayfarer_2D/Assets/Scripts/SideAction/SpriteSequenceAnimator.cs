using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 一段 2D 序列圖動畫的定義（幀陣列 + 播放設定）。
/// 可以直接放在 SpriteSequenceAnimator 上，也可以放進 ScriptableObject 參數設定表
/// （例如 SpriteEnemyConfigData），再由控制器在執行時餵給 SpriteSequenceAnimator，
/// 讓「一份設定表 = 一種敵人的外觀 + 手感」。
/// </summary>
[Serializable]
public class SpriteSequenceClip
{
    [Tooltip("動畫名稱。控制器用名稱切換動畫（例如 Idle / Walk / Attack_Lunge），大小寫需一致。")]
    public string clipName = "New Clip";

    [Tooltip("序列圖的每一格，由上到下就是播放順序。留空 = 這段動畫不播（畫面維持原本的圖）。")]
    public Sprite[] frames = new Sprite[0];

    [Tooltip("播放速率（格 / 秒）。越大播越快。")]
    [Min(0.1f)] public float frameRate = 10f;

    [Tooltip("勾選 = 循環播放（待機 / 走路）；取消 = 播完一次就停（攻擊 / 受擊 / 死亡）。")]
    public bool loop = true;

    [Tooltip("不循環時：勾選 = 播完停在最後一格；取消 = 播完回到第一格。")]
    public bool holdLastFrame = true;

    /// <summary>播完一輪需要的秒數（沒有幀時為 0）。</summary>
    public float Duration => HasFrames ? frames.Length / Mathf.Max(frameRate, 0.0001f) : 0f;

    /// <summary>是否有可播放的內容。</summary>
    public bool HasFrames => frames != null && frames.Length > 0;
}

/// <summary>
/// 輕量 2D 序列圖播放器：以名稱切換多段序列圖動畫，逐格寫進 SpriteRenderer.sprite。
///
/// 為什麼不用 Animator：序列圖動畫的內容（幀、幀率、是否循環）常常在調整，
/// 用資料驅動就不必每次重新產生 .anim 與狀態機；美術把圖拖進陣列即可看到結果，
/// 也讓同一支控制器能套用在不同外觀的敵人身上（換一份設定表就換一隻怪）。
///
/// 動畫來源有兩種，擇一即可：
///   1. 直接在本組件的 clips 陣列上編輯。
///   2. 由控制器在 Awake 呼叫 <see cref="SetClips"/> 餵入（例如從 ScriptableObject 參數設定表）。
///
/// 缺少 SpriteRenderer、找不到動畫名稱、動畫沒有任何幀時都只會給出中文警告並安全退場，不會丟例外。
/// </summary>
[DisallowMultipleComponent]
public class SpriteSequenceAnimator : MonoBehaviour
{
    [Header("顯示")]
    [Tooltip("要被逐格換圖的顯示組件。留空時自動抓自身或子物件上的第一個 SpriteRenderer。")]
    [SerializeField] private SpriteRenderer spriteRenderer;

    [Header("動畫")]
    [Tooltip("這個物件內建的序列圖動畫。控制器有餵入動畫（SetClips）時會被覆蓋。")]
    [SerializeField] private List<SpriteSequenceClip> clips = new List<SpriteSequenceClip>();

    [Tooltip("啟動時自動播放的動畫名稱。留空 = 不自動播放。")]
    [SerializeField] private string defaultClipName = "Idle";

    [Tooltip("勾選 = 使用不受 Time.timeScale 影響的時間（暫停畫面上仍要動的表演才需要）。")]
    [SerializeField] private bool useUnscaledTime = false;

    private readonly Dictionary<string, SpriteSequenceClip> clipLookup =
        new Dictionary<string, SpriteSequenceClip>();

    private SpriteSequenceClip current;   // 目前播放的動畫（null = 沒有在播）
    private int frameIndex;               // 目前顯示的格數索引
    private float frameTimer;             // 這一格已經顯示的秒數
    private bool finished;                // 不循環的動畫是否已播完
    private float speedScale = 1f;        // 播放速度倍率（走路可隨移動速度加快）

    /// <summary>動畫播完一輪時觸發（參數 = 動畫名稱）。循環動畫每繞完一圈也會觸發。</summary>
    public event Action<string> OnClipFinished;

    /// <summary>目前播放中的動畫名稱（沒有在播時為空字串）。</summary>
    public string CurrentClipName => current != null ? current.clipName : string.Empty;

    /// <summary>不循環的動畫是否已經播完（循環動畫永遠是 false）。</summary>
    public bool IsFinished => finished;

    /// <summary>目前使用的顯示組件（供外部做染色 / 排序調整）。</summary>
    public SpriteRenderer Renderer => spriteRenderer;

    private void Awake()
    {
        if (spriteRenderer == null) spriteRenderer = GetComponent<SpriteRenderer>();
        if (spriteRenderer == null) spriteRenderer = GetComponentInChildren<SpriteRenderer>();

        if (spriteRenderer == null)
        {
            Debug.LogWarning("[SpriteSequenceAnimator] " + name +
                " 找不到 SpriteRenderer，序列圖動畫已停用。請指定 spriteRenderer 欄位或在同物件加上 SpriteRenderer。");
            enabled = false;
            return;
        }

        RebuildLookup();
    }

    private void Start()
    {
        // 控制器可能在 Awake 就先呼叫 Play 指定動畫，這裡不覆蓋它
        if (current == null && !string.IsNullOrEmpty(defaultClipName)) Play(defaultClipName);
    }

    private void Update()
    {
        if (current == null || !current.HasFrames) return;
        if (finished) return;

        float dt = useUnscaledTime ? Time.unscaledDeltaTime : Time.deltaTime;
        frameTimer += dt * Mathf.Max(speedScale, 0f);

        float frameDuration = 1f / Mathf.Max(current.frameRate, 0.0001f);
        // while：幀率很高或掉幀時，一個更新可能要跨過好幾格
        while (frameTimer >= frameDuration)
        {
            frameTimer -= frameDuration;
            if (!AdvanceFrame()) break; // 已播完且不循環
        }

        ApplyCurrentFrame();
    }

    /// <summary>推進一格；回傳 false 代表這段動畫已經結束（不循環）。</summary>
    private bool AdvanceFrame()
    {
        frameIndex++;
        if (frameIndex < current.frames.Length) return true;

        string finishedName = current.clipName;
        if (current.loop)
        {
            frameIndex = 0;
            OnClipFinished?.Invoke(finishedName);
            return true;
        }

        frameIndex = current.holdLastFrame ? current.frames.Length - 1 : 0;
        finished = true;
        OnClipFinished?.Invoke(finishedName);
        return false;
    }

    /// <summary>
    /// 切換動畫。已經在播同一段動畫時預設不會重播（避免每幀重置），
    /// 需要從頭播（例如連續受擊）請把 restart 設為 true。
    /// </summary>
    /// <param name="clipName">動畫名稱。</param>
    /// <param name="restart">true = 就算是同一段動畫也從第一格重播。</param>
    /// <returns>是否成功切換 / 播放。</returns>
    public bool Play(string clipName, bool restart = false)
    {
        if (string.IsNullOrEmpty(clipName)) return false;

        if (!clipLookup.TryGetValue(clipName, out var clip) || clip == null)
        {
            // 動畫還沒做好是很常見的中間狀態，只提示一次避免洗版
            WarnMissingOnce(clipName);
            return false;
        }

        if (!clip.HasFrames)
        {
            WarnMissingOnce(clipName);
            return false;
        }

        if (current == clip && !restart) return true;

        current = clip;
        frameIndex = 0;
        frameTimer = 0f;
        finished = false;
        ApplyCurrentFrame();
        return true;
    }

    /// <summary>指定名稱的動畫是否存在且有內容（控制器用來做動畫的退回選擇）。</summary>
    public bool HasPlayableClip(string clipName)
    {
        if (string.IsNullOrEmpty(clipName)) return false;
        return clipLookup.TryGetValue(clipName, out var clip) && clip != null && clip.HasFrames;
    }

    /// <summary>取得某段動畫播完一輪的秒數；不存在時回傳 0（可用來讓攻擊階段長度跟著動畫走）。</summary>
    public float GetClipDuration(string clipName)
    {
        if (string.IsNullOrEmpty(clipName)) return 0f;
        return clipLookup.TryGetValue(clipName, out var clip) && clip != null ? clip.Duration : 0f;
    }

    /// <summary>
    /// 由外部（通常是參數設定表）換掉整組動畫。會保留目前播放中的動畫名稱並嘗試接續播放。
    /// </summary>
    public void SetClips(IList<SpriteSequenceClip> newClips)
    {
        if (newClips == null)
        {
            Debug.LogWarning("[SpriteSequenceAnimator] " + name + " 收到空的動畫組（SetClips(null)），維持原本的動畫。");
            return;
        }

        string playingName = CurrentClipName;

        clips = new List<SpriteSequenceClip>(newClips);
        current = null;
        RebuildLookup();

        if (!string.IsNullOrEmpty(playingName)) Play(playingName, restart: true);
    }

    /// <summary>設定播放速度倍率（1 = 原速）。走路動畫可以跟著實際移動速度加減速。</summary>
    public void SetSpeedScale(float scale)
    {
        speedScale = Mathf.Max(scale, 0f);
    }

    /// <summary>左右翻轉顯示（面向左時使用），SpriteRenderer 缺失時安全略過。</summary>
    public void SetFlipX(bool flip)
    {
        if (spriteRenderer != null) spriteRenderer.flipX = flip;
    }

    private void RebuildLookup()
    {
        clipLookup.Clear();
        if (clips == null) return;

        foreach (var clip in clips)
        {
            if (clip == null || string.IsNullOrEmpty(clip.clipName)) continue;
            if (clipLookup.ContainsKey(clip.clipName))
            {
                Debug.LogWarning("[SpriteSequenceAnimator] " + name + " 有重複的動畫名稱「" +
                    clip.clipName + "」，只會使用第一個。");
                continue;
            }
            clipLookup.Add(clip.clipName, clip);
        }
        warnedClipNames.Clear();
    }

    /// <summary>把目前這一格寫進 SpriteRenderer。空的格子會跳過，避免漏填時整個角色閃不見。</summary>
    private void ApplyCurrentFrame()
    {
        if (spriteRenderer == null || current == null || !current.HasFrames) return;

        int index = Mathf.Clamp(frameIndex, 0, current.frames.Length - 1);
        Sprite frame = current.frames[index];
        if (frame == null) return;

        // 產生 Prefab 時的佔位圖用的是 Sliced（可拉伸的方塊），換成真正的序列圖要切回 Simple 才不會變形
        if (spriteRenderer.drawMode != SpriteDrawMode.Simple) spriteRenderer.drawMode = SpriteDrawMode.Simple;
        spriteRenderer.sprite = frame;
    }

    private readonly HashSet<string> warnedClipNames = new HashSet<string>();

    /// <summary>同一個缺漏的動畫名稱只警告一次（動畫還沒畫好是常見的中間狀態）。</summary>
    private void WarnMissingOnce(string clipName)
    {
        if (!warnedClipNames.Add(clipName)) return;
        Debug.LogWarning("[SpriteSequenceAnimator] " + name + " 找不到動畫「" + clipName +
            "」或它沒有任何序列圖，這段動畫會被略過（畫面維持前一張圖）。");
    }
}
