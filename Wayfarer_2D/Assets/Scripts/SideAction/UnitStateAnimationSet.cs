using System;
using System.Collections.Generic;
using Assets.Scripts.SideAction;
using UnityEngine;

/// <summary>
/// 狀態動畫對應表（ScriptableObject）：記錄「一隻 unit 的狀態機裡，每個狀態要播哪一段 AnimationClip」。
///
/// 用途：把「狀態 → 動作 clip」的對應關係集中存成一份資料檔，於是：
///   - 不必再開 Prefab、手動在 Animator / AnimatorOverrideController 上一格一格掛 clip；
///   - runtime 端（<see cref="UnitStateAnimationBinder"/>）直接讀這份表，就知道每個狀態該播哪段動畫；
///   - 換一份對應表 = 同一隻角色換一整套動作外觀（受傷版、換裝版…），Prefab 不用動。
///
/// 建立方式：
///   - Unity 選單 → Tools/SideAction/狀態機動畫編輯器 (Unit State Machine + Animation)（建議：可增刪編狀態、配 clip、檢查）
///   - 或 Assets 右鍵 → Create → SideAction → 狀態動畫對應表 (UnitStateAnimationSet)
///
/// 資料本身自給自足（自己就存有一整份狀態清單 + 每個狀態對應的 clip），
/// 也可以選擇性連到一份 <see cref="UnitDefinition"/> 生物設定表，方便從既有狀態機匯入狀態。
/// </summary>
[CreateAssetMenu(fileName = "UnitStateAnimationSet", menuName = "SideAction/狀態動畫對應表 (UnitStateAnimationSet)")]
public class UnitStateAnimationSet : ScriptableObject
{
    #region 身分

    [Header("身分")]
    [Tooltip("顯示名稱（UI / 除錯 / 編輯器清單用）。也是編輯器另存新檔時的預設檔名。")]
    public string displayName = "New Unit";

    [Tooltip("（可留空）這份對應表對應到的生物設定表。指定後，編輯器可一鍵從它的狀態機匯入狀態。")]
    public UnitDefinition sourceUnit;

    [Tooltip("設計備註。只供團隊閱讀。")]
    [TextArea(1, 4)] public string note = "";

    #endregion

    #region 狀態 → 動畫對應

    [Header("狀態 → 動畫對應")]
    [Tooltip("這隻 unit 的所有狀態，以及每個狀態要播的 AnimationClip。由編輯器增刪編輯。")]
    public List<UnitStateAnimationEntry> entries = new List<UnitStateAnimationEntry>();

    [Tooltip("啟動時預設播放的狀態名稱。留空 = 用清單第一個。")]
    public string defaultStateName = "Idle";

    #endregion

    #region 查詢輔助

    /// <summary>依狀態名稱取得對應項；找不到回傳 null。</summary>
    public UnitStateAnimationEntry FindEntry(string stateName)
    {
        if (entries == null || string.IsNullOrEmpty(stateName)) return null;

        foreach (var entry in entries)
            if (entry != null && entry.stateName == stateName) return entry;

        return null;
    }

    /// <summary>依狀態名稱取得對應的 AnimationClip；沒有這個狀態或沒配 clip 時回傳 null。</summary>
    public AnimationClip GetClip(string stateName)
    {
        var entry = FindEntry(stateName);
        return entry != null ? entry.clip : null;
    }

    /// <summary>某個狀態是否已配好可播放的 clip。</summary>
    public bool HasClip(string stateName)
    {
        return GetClip(stateName) != null;
    }

    /// <summary>取得預設狀態的對應項（指定名稱找不到時退回清單第一個）。</summary>
    public UnitStateAnimationEntry GetDefaultEntry()
    {
        var entry = FindEntry(defaultStateName);
        if (entry != null) return entry;

        if (entries == null) return null;
        foreach (var candidate in entries)
            if (candidate != null) return candidate;

        return null;
    }

    /// <summary>所有狀態名稱（依出現順序，略過空名）。</summary>
    public List<string> GetStateNames()
    {
        var result = new List<string>();
        if (entries == null) return result;

        foreach (var entry in entries)
            if (entry != null && !string.IsNullOrEmpty(entry.stateName))
                result.Add(entry.stateName);

        return result;
    }

    #endregion

    #region 從生物設定表匯入

    /// <summary>
    /// 從一份生物設定表的狀態機匯入 / 同步狀態清單：
    ///   - 設定表裡有、但這份對應表還沒有的狀態 → 新增一筆（保留 behaviour，clip 先留空）；
    ///   - 兩邊都有的狀態 → 保留既有的 clip 指定（不會覆蓋使用者已配好的動畫）。
    /// 不刪除對應表裡多出來的狀態（那可能是使用者自己加的演出狀態）。
    /// 純資料操作（不碰 AssetDatabase），供編輯器與其他工具重用。
    /// </summary>
    /// <returns>實際新增了幾個狀態。</returns>
    public int ImportStatesFrom(UnitDefinition unit)
    {
        if (unit == null || unit.states == null) return 0;
        if (entries == null) entries = new List<UnitStateAnimationEntry>();

        int added = 0;
        foreach (var state in unit.states)
        {
            if (state == null || string.IsNullOrEmpty(state.stateName)) continue;
            if (FindEntry(state.stateName) != null) continue;

            entries.Add(new UnitStateAnimationEntry
            {
                stateName = state.stateName,
                behaviour = state.behaviour,
                sourceClipName = state.clipName,
                clip = null,
                loop = state.behaviour == UnitStateBehaviour.Idle ||
                       state.behaviour == UnitStateBehaviour.Patrol ||
                       state.behaviour == UnitStateBehaviour.Chase ||
                       state.behaviour == UnitStateBehaviour.Flee ||
                       state.behaviour == UnitStateBehaviour.KeepDistance ||
                       state.behaviour == UnitStateBehaviour.FollowLeader,
                speed = 1f,
                editorColor = state.editorColor,
            });
            added++;
        }

        if (string.IsNullOrEmpty(defaultStateName) || FindEntry(defaultStateName) == null)
        {
            var entry = unit.GetEntryState();
            if (entry != null) defaultStateName = entry.stateName;
        }

        if (string.IsNullOrEmpty(displayName) || displayName == "New Unit")
            displayName = unit.displayName;

        return added;
    }

    #endregion

    #region 檢查

    /// <summary>
    /// 檢查這份對應表有沒有問題（名稱重複 / 狀態沒配 clip / 預設狀態不存在…）。
    /// 訊息以「錯誤：」開頭代表 runtime 會實際少一段動畫；「提醒：」只是待辦。
    /// </summary>
    public List<string> Validate()
    {
        var problems = new List<string>();

        if (entries == null || entries.Count == 0)
        {
            problems.Add("錯誤：沒有任何狀態，這份對應表是空的。");
            return problems;
        }

        var seen = new HashSet<string>();
        foreach (var entry in entries)
        {
            if (entry == null) continue;

            if (string.IsNullOrEmpty(entry.stateName))
                problems.Add("錯誤：有一筆狀態沒有名字，讀取時無法對應。");
            else if (!seen.Add(entry.stateName))
                problems.Add("錯誤：狀態名稱重複「" + entry.stateName + "」，只有第一筆會被使用。");

            if (entry.clip == null && !string.IsNullOrEmpty(entry.stateName))
                problems.Add("提醒：狀態「" + entry.stateName + "」還沒配動畫 clip，該狀態會維持前一段動畫。");
        }

        if (!string.IsNullOrEmpty(defaultStateName) && FindEntry(defaultStateName) == null)
            problems.Add("錯誤：預設狀態「" + defaultStateName + "」不在清單裡。");

        return problems;
    }

    #endregion
}

/// <summary>
/// 狀態動畫對應表裡的「一個狀態 → 一段 AnimationClip」對應項。
/// </summary>
[Serializable]
public class UnitStateAnimationEntry
{
    [Tooltip("狀態名稱。對應生物狀態機裡的狀態名稱（runtime 用名稱查這段動畫）。同一份表內不可重複。")]
    public string stateName = "New State";

    [Tooltip("這個狀態在做什麼。只用於編輯器分類與匯入時對照，不影響讀取。")]
    public UnitStateBehaviour behaviour = UnitStateBehaviour.Idle;

    [Tooltip("這個狀態要播放的 AnimationClip（Unity .anim）。留空 = 這個狀態不換動畫，維持前一段。")]
    public AnimationClip clip;

    [Tooltip("播放時是否循環（待機 / 走路 = 勾選；攻擊 / 受擊 / 死亡 = 取消）。runtime 依此決定播完是否重來。")]
    public bool loop = true;

    [Tooltip("播放速度倍率（1 = 原速）。")]
    [Min(0.01f)] public float speed = 1f;

    [Tooltip("（唯讀參考）從生物設定表匯入時記下的原始動畫名稱，供編輯器自動配對已烘焙的 .anim 用。")]
    public string sourceClipName = "";

    [Tooltip("在編輯器清單上的顏色標示，方便一眼分辨狀態群組。不影響讀取。")]
    public Color editorColor = new Color(0.45f, 0.62f, 0.85f);
}
