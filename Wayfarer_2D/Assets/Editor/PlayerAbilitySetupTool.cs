using System.Text;
using Assets.Scripts.SideAction;
using UnityEditor;
using UnityEngine;

/// <summary>
/// 把「玩家能力開關（PlayerAbilities）」所需的組件與引用補到玩家 Prefab 上的套用函式庫。
/// 此工具是由 A_Good_Ink 使用 AI 生成的工具。
///
/// 做什麼 / 產出：
///   - 在 Assets/Prefabs/SideAction/Player.prefab 的根物件補上（缺才補、已有就沿用）：
///       PlayerAbilities —— 能力開關的 runtime 判定中樞，讀取設定表內每個能力的
///                          「啟用 / 停用 / 條件解鎖」，各能力腳本動作前都會先問它。
///   - 回填引用：PlayerAbilities 的 config / controller。
///   - 另提供能力開關總覽字串（BuildAbilitySummary），供工具視窗顯示目前的能力組合。
///
/// 說明：能力的「啟用 / 停用 / 條件解鎖」是資料，存在 PlayerConfig 設定表的「能力開關」區塊，
///       請直接在該資產的 Inspector 調整（不同角色可各自建立一份設定表擁有獨一無二的能力）。
///       本工具只負責把 PlayerAbilities 組件掛上並接好引用，不覆寫既有的能力開關值。
///
/// 本檔「沒有」任何選單項目 —— 玩家操作相關的設定全部集中在
///   Unity 選單 → Tools → SideAction → 角色操作設定工具 (Player Control Setup Window)
///   （視窗實作在 Assets/Editor/PlayerControlSetupWindow.cs）
/// 本類別只提供該視窗與 SideActionSetupTool 呼叫的 Apply() 與能力總覽字串。
///
/// 可重複執行：就地載入更新既有 Prefab（GUID 不變，引用不會斷），
///             已存在的 PlayerAbilities 與設定表的能力開關值一律保留。
/// </summary>
public static class PlayerAbilitySetupTool
{
    /// <summary>
    /// 把 PlayerAbilities 組件與引用補到玩家物件上（Prefab 內容或場景實例皆可）。
    /// 缺才補、已有就沿用（不覆蓋能力開關值），供本工具與 SideActionSetupTool 共用。
    /// </summary>
    /// <param name="root">玩家根物件（掛著 PlayerController2D 的那一層）。</param>
    /// <param name="config">玩家參數設定表。</param>
    public static void Apply(GameObject root, PlayerConfigData config)
    {
        if (root == null)
        {
            Debug.LogWarning("[PlayerAbilitySetupTool] 傳入的玩家物件為 null，能力開關設定已略過。");
            return;
        }

        var controller = root.GetComponent<PlayerController2D>();
        if (controller == null)
            Debug.LogWarning("[PlayerAbilitySetupTool] " + root.name + " 沒有 PlayerController2D，" +
                "PlayerAbilities 仍會掛上，但控制器端的移動 / 跳躍 / 衝刺 / 爬牆開關需要控制器才會生效。");

        var abilities = root.GetComponent<PlayerAbilities>();
        if (abilities == null) abilities = root.AddComponent<PlayerAbilities>();

        var so = new SerializedObject(abilities);
        SetReference(so, "config", config);
        SetReference(so, "controller", controller);
        so.ApplyModifiedPropertiesWithoutUndo();
    }

    /// <summary>組出目前每個能力的可用性文字（供工具視窗 / 對話框列出）。</summary>
    public static string BuildAbilitySummary(PlayerConfigData config)
    {
        var sb = new StringBuilder();
        foreach (PlayerAbility ability in System.Enum.GetValues(typeof(PlayerAbility)))
        {
            var gate = config.GetAbilityGate(ability);
            sb.Append("　- ").Append(AbilityLabel(ability)).Append("：")
              .Append(AvailabilityLabel(gate.availability));
            if (gate.IsConditional && !string.IsNullOrEmpty(gate.unlockConditionId))
                sb.Append("（條件代號：").Append(gate.unlockConditionId).Append("）");
            sb.Append('\n');
        }
        return sb.ToString();
    }

    /// <summary>能力的中文名稱。</summary>
    public static string AbilityLabel(PlayerAbility ability)
    {
        switch (ability)
        {
            case PlayerAbility.Move: return "基本移動";
            case PlayerAbility.Jump: return "跳躍";
            case PlayerAbility.Crouch: return "趴下";
            case PlayerAbility.Dash: return "衝刺";
            case PlayerAbility.WallInteract: return "爬牆";
            case PlayerAbility.MeleeAttack: return "近戰攻擊";
            case PlayerAbility.Throw: return "投擲";
            case PlayerAbility.Block: return "格擋";
            case PlayerAbility.Grab: return "抓取丟出";
            default: return ability.ToString();
        }
    }

    /// <summary>可用性的中文名稱。</summary>
    public static string AvailabilityLabel(AbilityAvailability availability)
    {
        switch (availability)
        {
            case AbilityAvailability.Enabled: return "啟用";
            case AbilityAvailability.Disabled: return "停用";
            case AbilityAvailability.LockedUntilCondition: return "條件解鎖";
            default: return availability.ToString();
        }
    }

    private static void SetReference(SerializedObject so, string propertyName, Object value)
    {
        var prop = so.FindProperty(propertyName);
        if (prop != null) prop.objectReferenceValue = value;
    }
}
