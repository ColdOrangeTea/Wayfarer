using UnityEditor;
using UnityEngine;

/// <summary>
/// 把「玩家格檔（Block）」所需的組件與引用補到 Player Prefab 上的一鍵工具。
/// 此工具是由 A_Good_Ink 使用 AI 生成的工具。
///
/// 做什麼 / 產出：
///   - 在 Assets/Prefabs/SideAction/Player.prefab 的根物件補上（缺才補、已有就沿用）：
///       Damageable   —— 玩家的受擊入口。敵人攻擊要先進到這裡，格檔才攔得到。
///                       新加入時預設「無敵」（有受擊回饋但不會死），要正式吃傷害請自行取消勾選。
///       PlayerBlock  —— 格檔判定與被彈飛的處理（防禦扇形預設 180 度，方向跟著方向鍵轉）。
///   - 建立子物件 BlockVisual（格檔中顯示的護盾片，平時隱藏；格檔時會繞著角色轉到防禦方向）。
///   - 回填引用：PlayerBlock 的 config / controller / blockVisual，
///               PlayerController2D 的 block（格檔中移動變慢、不能衝刺）。
///
/// 使用方式：Unity 選單 → Tools → SideAction → 設定玩家格檔 (Setup Player Block)
/// 操作：按住 I 或 V 格檔（按鍵可在 PlayerConfig 的「按鍵設定」更改）。
///
/// 可重複執行：就地載入更新既有 Prefab（GUID 不變，引用不會斷），
///             已存在的組件與其調參一律保留，只補齊缺少的部分。
/// </summary>
public static class PlayerBlockSetupTool
{
    private const string PlayerPrefabPath = "Assets/Prefabs/SideAction/Player.prefab";
    private const string ConfigPath = "Assets/Data/SideAction/PlayerConfig.asset";

    private const string BodyChildName = "Body";           // 受擊閃爍用的外觀子物件
    private const string BlockVisualName = "BlockVisual";  // 格檔中顯示的護盾片

    private static readonly Color BlockColor = new Color(0.45f, 0.85f, 1.00f, 0.55f);
    private static readonly Vector2 BlockVisualSize = new Vector2(0.26f, 1.45f);
    private static readonly Vector3 BlockVisualLocalPos = new Vector3(0.6f, 0f, 0f);
    private const int BlockVisualSortingOrder = 12;

    [MenuItem("Tools/SideAction/設定玩家格檔 (Setup Player Block)")]
    public static void Setup()
    {
        var config = AssetDatabase.LoadAssetAtPath<PlayerConfigData>(ConfigPath);
        if (config == null)
        {
            EditorUtility.DisplayDialog("玩家格檔",
                "找不到玩家參數設定表：" + ConfigPath + "\n\n" +
                "請先執行 Tools → SideAction → Generate Side Action Sample 產生設定表後再試。", "OK");
            return;
        }

        var root = PrefabUtility.LoadPrefabContents(PlayerPrefabPath);
        if (root == null)
        {
            EditorUtility.DisplayDialog("玩家格檔",
                "找不到 Player Prefab：" + PlayerPrefabPath + "\n\n" +
                "請先執行 Tools → SideAction → Generate Side Action Sample 產生玩家 Prefab 後再試。", "OK");
            return;
        }

        try
        {
            Apply(root, config);
            PrefabUtility.SaveAsPrefabAsset(root, PlayerPrefabPath);
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(root);
        }

        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();

        EditorUtility.DisplayDialog("玩家格檔",
            "設定完成！\n\n" +
            "已套用到：" + PlayerPrefabPath + "\n" +
            "　- Damageable（受擊入口；新加入時預設無敵，可自行取消勾選）\n" +
            "　- PlayerBlock（格檔判定 + 被彈飛）\n" +
            "　- 子物件 " + BlockVisualName + "（格檔中顯示的護盾片）\n\n" +
            "操作：按住 " + config.blockKey + " 或 " + config.blockKeyAlt + " 格檔，\n" +
            "　　　格檔中按方向鍵可把 " + config.blockArcAngle + " 度的防禦扇形轉到任意方向（可同時按兩鍵取斜向）。\n" +
            "擋下扇形內的攻擊 → 不受傷，改為隨力道往斜上方彈飛。\n\n" +
            "角度、彈飛力道等參數在 " + ConfigPath + " 的「格檔」區塊調整；\n" +
            "選取場景中的玩家可看到格檔扇形的 Gizmo 預覽。", "OK");
    }

    /// <summary>
    /// 把格檔所需的組件與引用補到玩家物件上（Prefab 內容或場景實例皆可）。
    /// 缺才補、已有就沿用（不覆蓋使用者的調參），供本工具與 SideActionSetupTool 共用。
    /// </summary>
    /// <param name="root">玩家根物件（掛著 PlayerController2D 的那一層）。</param>
    /// <param name="config">玩家參數設定表。</param>
    public static void Apply(GameObject root, PlayerConfigData config)
    {
        if (root == null)
        {
            Debug.LogWarning("[PlayerBlockSetupTool] 傳入的玩家物件為 null，格檔設定已略過。");
            return;
        }

        var controller = root.GetComponent<PlayerController2D>();
        if (controller == null)
            Debug.LogWarning("[PlayerBlockSetupTool] " + root.name + " 沒有 PlayerController2D，" +
                "格檔仍會掛上，但移動減速 / 禁止衝刺與面向判定不會生效。");

        EnsureDamageable(root);
        SpriteRenderer blockVisual = EnsureBlockVisual(root.transform);
        var block = EnsurePlayerBlock(root, config, controller, blockVisual);

        // 控制器回填格檔引用（格檔中移動變慢、不能衝刺）
        if (controller != null)
        {
            var so = new SerializedObject(controller);
            var prop = so.FindProperty("block");
            if (prop != null)
            {
                prop.objectReferenceValue = block;
                so.ApplyModifiedPropertiesWithoutUndo();
            }
        }
    }

    /// <summary>
    /// 確保玩家有 Damageable（敵人攻擊的入口，格檔靠它攔截）。
    /// 新加入時預設「無敵」——維持現有的不會死行為，只多了受擊回饋與格檔攔截；
    /// 要讓玩家真的吃傷害請自行取消勾選。已存在則完全不動使用者的設定。
    /// </summary>
    private static void EnsureDamageable(GameObject root)
    {
        if (root.GetComponent<Damageable>() != null) return;

        var damageable = root.AddComponent<Damageable>();
        var so = new SerializedObject(damageable);

        var invincible = so.FindProperty("invincible");
        if (invincible != null) invincible.boolValue = true;

        var deactivate = so.FindProperty("deactivateOnDeath");
        if (deactivate != null) deactivate.boolValue = false; // 玩家死亡演出交給後續系統，不直接隱藏

        // 只讓身體閃色（不指定會連護盾片 / 揮砍框一起閃）
        var body = root.transform.Find(BodyChildName);
        var bodySprite = body != null ? body.GetComponent<SpriteRenderer>() : null;
        var spriteProp = so.FindProperty("spriteRenderer");
        if (spriteProp != null && bodySprite != null) spriteProp.objectReferenceValue = bodySprite;

        so.ApplyModifiedPropertiesWithoutUndo();
    }

    /// <summary>確保有格檔視覺子物件（護盾片；平時隱藏，格檔期間由 PlayerBlock 開啟）。</summary>
    private static SpriteRenderer EnsureBlockVisual(Transform parent)
    {
        var existing = parent.Find(BlockVisualName);
        if (existing != null)
        {
            var sr = existing.GetComponent<SpriteRenderer>();
            if (sr == null) sr = existing.gameObject.AddComponent<SpriteRenderer>();
            sr.enabled = false; // 平時隱藏（其餘外觀設定保留使用者調整）
            return sr;
        }

        var go = new GameObject(BlockVisualName, typeof(SpriteRenderer));
        go.transform.SetParent(parent, false);
        go.transform.localPosition = BlockVisualLocalPos;

        var renderer = go.GetComponent<SpriteRenderer>();
        var uiSprite = AssetDatabase.GetBuiltinExtraResource<Sprite>("UI/Skin/UISprite.psd"); // 有邊框，可 Sliced
        if (uiSprite != null)
        {
            renderer.sprite = uiSprite;
            renderer.drawMode = SpriteDrawMode.Sliced;
            renderer.size = BlockVisualSize;
        }
        else
        {
            Debug.LogWarning("[PlayerBlockSetupTool] 讀不到內建 UISprite，護盾片沒有圖案（格檔仍可正常運作）。");
        }
        renderer.color = BlockColor;
        renderer.sortingOrder = BlockVisualSortingOrder;
        renderer.enabled = false; // 平時隱藏，格檔時由 PlayerBlock 開啟

        return renderer;
    }

    /// <summary>確保有 PlayerBlock 並回填引用（缺就補、有就沿用，保 GUID）。</summary>
    private static PlayerBlock EnsurePlayerBlock(GameObject root, PlayerConfigData config,
        PlayerController2D controller, SpriteRenderer blockVisual)
    {
        var block = root.GetComponent<PlayerBlock>();
        if (block == null) block = root.AddComponent<PlayerBlock>();

        var so = new SerializedObject(block);
        SetReference(so, "config", config);
        SetReference(so, "controller", controller);
        SetReference(so, "blockVisual", blockVisual);
        so.ApplyModifiedPropertiesWithoutUndo();

        return block;
    }

    private static void SetReference(SerializedObject so, string propertyName, Object value)
    {
        var prop = so.FindProperty(propertyName);
        if (prop != null) prop.objectReferenceValue = value;
    }
}
