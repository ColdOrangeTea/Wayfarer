using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.Playables;

/// <summary>
/// 狀態動畫綁定器：runtime 端直接讀一份 <see cref="UnitStateAnimationSet"/> 對應表，
/// 依「目前狀態名稱」播放對應的 AnimationClip —— 不必事先在 Prefab 的 Animator /
/// AnimatorOverrideController 上手動掛 clip。
///
/// 為什麼用 Playables 而不是 AnimatorController：
///   對應表本身就是「狀態 → clip」的資料，直接用 PlayableGraph 把 clip 餵給 Animator 播放，
///   就不需要為了掛動畫而產生一個 .controller 與一堆狀態；換一份對應表就換一整套動作，Prefab 不用動。
///   播放採硬切（與專案序列圖動畫一致，不做混合），loop / speed 依對應表每個狀態各自設定。
///
/// 掛法：把本組件放在有 <see cref="Animator"/> 的顯示物件上（Animator 不需要指定 Controller），
///       指定 animationSet，再由狀態機（如 UnitBrain 或你自己的控制器）在切狀態時呼叫 <see cref="PlayState"/>。
///
/// 缺 Animator / 缺對應表 / 找不到狀態 / 狀態沒配 clip 時都只給中文警告並安全退場，不丟例外。
/// 此腳本是由 A_Good_Ink 使用 AI 生成的工具。
/// </summary>
[DisallowMultipleComponent]
public class UnitStateAnimationBinder : MonoBehaviour
{
    [Header("來源")]
    [Tooltip("狀態 → 動畫對應表。runtime 依此決定每個狀態播哪段 clip。")]
    [SerializeField] private UnitStateAnimationSet animationSet;

    [Tooltip("要被驅動的 Animator。留空時自動抓自身或子物件上的第一個 Animator。\n" +
             "此 Animator 不需要指定 Controller —— 由本組件用 Playables 直接餵 clip。")]
    [SerializeField] private Animator animator;

    [Header("啟動")]
    [Tooltip("勾選 = 啟用時自動播放對應表的預設狀態。")]
    [SerializeField] private bool playDefaultOnEnable = true;

    private PlayableGraph _graph;
    private AnimationPlayableOutput _output;
    private AnimationClipPlayable _clipPlayable;
    private bool _hasClip;

    private string _currentState = "";
    private float _currentLength;
    private bool _currentLoop;

    /// <summary>目前正在播放（或維持）的狀態名稱。</summary>
    public string CurrentState => _currentState;

    /// <summary>目前綁定的對應表（可在 runtime 由控制器換表）。</summary>
    public UnitStateAnimationSet AnimationSet
    {
        get => animationSet;
        set
        {
            animationSet = value;
            _currentState = "";
        }
    }

    private void Awake()
    {
        if (animator == null) animator = GetComponentInChildren<Animator>();
        if (animator == null)
            Debug.LogWarning("[UnitStateAnimationBinder] 「" + name +
                "」找不到 Animator，狀態動畫不會播放（請掛一個 Animator，不必指定 Controller）。", this);
    }

    private void OnEnable()
    {
        if (playDefaultOnEnable && animationSet != null)
        {
            var entry = animationSet.GetDefaultEntry();
            if (entry != null) PlayState(entry.stateName, true);
        }
    }

    private void Update()
    {
        // 循環狀態：時間跑過 clip 長度就繞回開頭（不管 clip 匯入設定有沒有開 loop 都能循環）
        if (!_hasClip || !_currentLoop || _currentLength <= 0.0001f) return;
        if (!_graph.IsValid()) return;

        double time = _clipPlayable.GetTime();
        if (time >= _currentLength)
            _clipPlayable.SetTime(time % _currentLength);
    }

    /// <summary>
    /// 切換到某個狀態並播放它對應的 clip。
    /// </summary>
    /// <param name="stateName">狀態名稱（對應表裡的名稱）。</param>
    /// <param name="restart">已經在播同一個狀態時，是否從頭重播。</param>
    public void PlayState(string stateName, bool restart = false)
    {
        if (animationSet == null)
        {
            Debug.LogWarning("[UnitStateAnimationBinder] 「" + name + "」還沒指定狀態動畫對應表，無法播放狀態「" +
                stateName + "」。", this);
            return;
        }

        if (animator == null) return; // Awake 已警告過

        var entry = animationSet.FindEntry(stateName);
        if (entry == null)
        {
            Debug.LogWarning("[UnitStateAnimationBinder] 對應表「" + animationSet.name +
                "」裡沒有狀態「" + stateName + "」，維持前一段動畫。", this);
            return;
        }

        // 沒配 clip 的狀態：不換動畫，維持前一段（合法情況，不算錯）
        if (entry.clip == null)
        {
            _currentState = stateName;
            return;
        }

        if (!restart && _currentState == stateName && _hasClip) return;

        EnsureGraph();
        if (!_graph.IsValid()) return;

        if (_hasClip && _clipPlayable.IsValid())
            _graph.DestroyPlayable(_clipPlayable);

        _clipPlayable = AnimationClipPlayable.Create(_graph, entry.clip);
        _clipPlayable.SetApplyFootIK(false);
        _clipPlayable.SetSpeed(Mathf.Max(entry.speed, 0.01f));

        _output.SetSourcePlayable(_clipPlayable);

        _hasClip = true;
        _currentState = stateName;
        _currentLength = entry.clip.length;
        _currentLoop = entry.loop;

        if (!_graph.IsPlaying()) _graph.Play();
    }

    /// <summary>停止播放（保留最後一格畫面）。</summary>
    public void StopPlayback()
    {
        if (_graph.IsValid()) _graph.Stop();
    }

    private void EnsureGraph()
    {
        if (_graph.IsValid()) return;

        _graph = PlayableGraph.Create(name + "_StateAnim");
        _graph.SetTimeUpdateMode(DirectorUpdateMode.GameTime);

        _output = AnimationPlayableOutput.Create(_graph, "StateAnim", animator);
        // 先接一個空 clip 佔位，PlayState 會換掉它
        _output.SetSourcePlayable(_clipPlayable);
    }

    private void OnDisable()
    {
        if (_graph.IsValid()) _graph.Destroy();
        _hasClip = false;
        _currentState = "";
    }
}
