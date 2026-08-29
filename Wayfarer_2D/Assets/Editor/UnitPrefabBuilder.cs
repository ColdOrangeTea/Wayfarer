using Assets.Scripts.SideAction;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// 生物 Prefab 產生器：把一份生物設定表（UnitDefinition）變成可直接放進場景的 Prefab。
/// 此工具是由 A_Good_Ink 使用 AI 生成的工具。
///
/// 做什麼 / 產出：
///   Assets/Prefabs/SideAction/Units/&lt;生物名稱&gt;.prefab
///   階層（根物件原點 = 腳底，方便直接對齊地面）：
///     &lt;生物名稱&gt;   Rigidbody2D + CapsuleCollider2D + Damageable + UnitBrain
///     ├ Visual        SpriteRenderer + SpriteSequenceAnimator（或 Animator）
///     ├ AttackHitbox  UnitAttackHitbox（能力判定，形狀 / 傷害由施放中的招式決定）
///     └ GroundCheck   著地判定點
///   並自動補齊專案 Layer：Ground / OneWayPlatform（沿用 SideActionSetupTool 的實作）。
///
/// 使用方式：由生物編輯器（Tools → SideAction → 生物編輯器）的「產出與檢查」分頁呼叫。
///
/// 可重複執行：Prefab 已存在時就地更新（補齊缺少的子物件與組件、重寫參數），
///             存回同一路徑，GUID 不變、引用不會斷，也不會刪掉使用者自己加的子物件。
/// </summary>
public static class UnitPrefabBuilder
{
    public const string PrefabDir = "Assets/Prefabs/SideAction/Units";

    private const string GroundLayerName = "Ground";
    private const string OneWayLayerName = "OneWayPlatform";

    public const string VisualChildName = "Visual";
    public const string HitboxChildName = "AttackHitbox";
    public const string GroundCheckChildName = "GroundCheck";

    private const int VisualSortingOrder = 5;
    private const float GroundCheckRadius = 0.14f;

    /// <summary>這份設定表預設的 Prefab 路徑。</summary>
    public static string DefaultPrefabPath(UnitDefinition unit)
    {
        string safeName = SanitizeFileName(unit != null ? unit.displayName : "Unit");
        return PrefabDir + "/" + safeName + ".prefab";
    }

    /// <summary>把不能用在檔名的字元換成底線（中文名稱可以直接當檔名，Unity 支援）。</summary>
    public static string SanitizeFileName(string raw)
    {
        if (string.IsNullOrEmpty(raw)) return "Unit";

        foreach (char invalid in System.IO.Path.GetInvalidFileNameChars())
            raw = raw.Replace(invalid, '_');

        return raw.Trim();
    }

    /// <summary>
    /// 產生（或就地更新）這份設定表的 Prefab。
    /// </summary>
    /// <param name="unit">生物設定表。</param>
    /// <param name="prefabPath">輸出路徑；留空時使用預設路徑。</param>
    /// <returns>產出的 Prefab 資產；失敗時回傳 null。</returns>
    public static GameObject BuildOrUpdate(UnitDefinition unit, string prefabPath = null)
    {
        if (unit == null)
        {
            Debug.LogWarning("[UnitPrefabBuilder] 沒有指定生物設定表，Prefab 產生已取消。");
            return null;
        }

        if (string.IsNullOrEmpty(prefabPath)) prefabPath = DefaultPrefabPath(unit);
        SideActionSetupTool.EnsureFolder(System.IO.Path.GetDirectoryName(prefabPath).Replace('\\', '/'));

        int groundLayer = SideActionSetupTool.EnsureLayer(GroundLayerName);
        int oneWayLayer = SideActionSetupTool.EnsureLayer(OneWayLayerName);
        int groundMask = (1 << groundLayer) | (1 << oneWayLayer);

        GameObject existing = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
        GameObject result;

        if (existing != null)
        {
            // 就地更新：保留使用者自己加的子物件與組件，只補齊 / 重寫本工具負責的部分
            GameObject contents = PrefabUtility.LoadPrefabContents(prefabPath);
            if (contents == null)
            {
                Debug.LogWarning("[UnitPrefabBuilder] 載入既有 Prefab 失敗：" + prefabPath);
                return null;
            }

            try
            {
                Configure(contents, unit, groundMask);
                result = PrefabUtility.SaveAsPrefabAsset(contents, prefabPath);
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(contents);
            }
        }
        else
        {
            var root = new GameObject(SanitizeFileName(unit.displayName));
            try
            {
                Configure(root, unit, groundMask);
                result = PrefabUtility.SaveAsPrefabAsset(root, prefabPath);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        if (result == null)
            Debug.LogWarning("[UnitPrefabBuilder] Prefab 儲存失敗：" + prefabPath + "，請確認資料夾權限或 Console 其他錯誤訊息。");

        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
        return result;
    }

    /// <summary>把 Prefab 放進目前開啟的場景（放在 Scene 視窗目前看的位置）。</summary>
    public static GameObject PlaceInScene(GameObject prefab)
    {
        if (prefab == null)
        {
            Debug.LogWarning("[UnitPrefabBuilder] 沒有 Prefab 可以放進場景。");
            return null;
        }

        Scene scene = SceneManager.GetActiveScene();
        if (!scene.IsValid())
        {
            EditorUtility.DisplayDialog("生物編輯器", "找不到已開啟的場景，請先開啟要放置的場景再執行。", "OK");
            return null;
        }

        Vector3 position = Vector3.zero;
        var view = SceneView.lastActiveSceneView;
        if (view != null) position = view.pivot;
        position.z = 0f;

        var instance = (GameObject)PrefabUtility.InstantiatePrefab(prefab, scene);
        instance.transform.position = position;
        Undo.RegisterCreatedObjectUndo(instance, "Place Unit");

        EditorSceneManager.MarkSceneDirty(scene);
        Selection.activeGameObject = instance;
        return instance;
    }

    #region 階層組裝

    /// <summary>補齊物件階層與組件，並把設定表的數值寫進去（可重複執行）。</summary>
    private static void Configure(GameObject root, UnitDefinition unit, int groundMask)
    {
        root.name = SanitizeFileName(unit.displayName);

        // ---- 剛體 ----
        var rigidbody = EnsureComponent<Rigidbody2D>(root);
        rigidbody.gravityScale = unit.locomotion == UnitLocomotionMode.Flyer ? 0f : unit.gravityScale;
        rigidbody.freezeRotation = true;
        rigidbody.interpolation = RigidbodyInterpolation2D.Interpolate;
        rigidbody.collisionDetectionMode = CollisionDetectionMode2D.Continuous;
        rigidbody.bodyType = unit.locomotion == UnitLocomotionMode.Stationary
            ? RigidbodyType2D.Kinematic   // 砲台不會被撞飛
            : RigidbodyType2D.Dynamic;

        // ---- 身體碰撞體（原點在腳底，所以往上偏移半身高）----
        var capsule = EnsureComponent<CapsuleCollider2D>(root);
        capsule.direction = CapsuleDirection2D.Vertical;
        capsule.size = unit.bodySize;
        capsule.offset = new Vector2(0f, unit.bodySize.y * 0.5f);

        // ---- 外觀 ----
        var visual = EnsureChild(root.transform, VisualChildName);
        var renderer = EnsureComponent<SpriteRenderer>(visual.gameObject);
        renderer.sortingOrder = VisualSortingOrder;
        ApplyVisual(unit, visual, renderer);

        SpriteSequenceAnimator spriteAnimator = null;
        Animator unityAnimator = null;
        UnitStateAnimationBinder stateAnimBinder = null;

        if (unit.animationMode == UnitAnimationMode.SpriteSequence)
        {
            spriteAnimator = EnsureComponent<SpriteSequenceAnimator>(visual.gameObject);
            var animatorSO = new SerializedObject(spriteAnimator);
            animatorSO.FindProperty("spriteRenderer").objectReferenceValue = renderer;
            animatorSO.FindProperty("defaultClipName").stringValue = unit.defaultClipName;
            animatorSO.FindProperty("useUnscaledTime").boolValue = false;
            animatorSO.FindProperty("clips").arraySize = 0; // 動畫一律由設定表提供
            animatorSO.ApplyModifiedPropertiesWithoutUndo();
        }
        else if (unit.animationMode == UnitAnimationMode.StateAnimationSet)
        {
            // 狀態動畫對應表：掛一個沒有 Controller 的 Animator，由 Binder 用 Playables 直接餵 clip
            unityAnimator = EnsureComponent<Animator>(visual.gameObject);
            unityAnimator.applyRootMotion = false;
            unityAnimator.runtimeAnimatorController = null;

            stateAnimBinder = EnsureComponent<UnitStateAnimationBinder>(visual.gameObject);
            var binderSO = new SerializedObject(stateAnimBinder);
            binderSO.FindProperty("animationSet").objectReferenceValue = unit.stateAnimationSet;
            binderSO.FindProperty("animator").objectReferenceValue = unityAnimator;
            binderSO.FindProperty("playDefaultOnEnable").boolValue = false; // 由 UnitBrain 依狀態機驅動
            binderSO.ApplyModifiedPropertiesWithoutUndo();

            if (unit.stateAnimationSet == null)
                Debug.LogWarning("[UnitPrefabBuilder] 「" + unit.displayName +
                    "」的動畫方式是「狀態動畫對應表」，但設定表還沒指定對應表。\n" +
                    "請用 Tools → SideAction → 狀態機動畫編輯器 產生一份並指定到設定表的 stateAnimationSet。");
        }
        else
        {
            unityAnimator = EnsureComponent<Animator>(visual.gameObject);
            unityAnimator.applyRootMotion = false;

            var controller = AssetDatabase.LoadAssetAtPath<RuntimeAnimatorController>(
                UnitAnimationBaker.ControllerPath(unit));
            if (controller != null) unityAnimator.runtimeAnimatorController = controller;
            else Debug.LogWarning("[UnitPrefabBuilder] 找不到已烘焙的 AnimatorController：" +
                UnitAnimationBaker.ControllerPath(unit) + "\n請先在生物編輯器的「動畫」分頁按「烘焙成 AnimatorController」。");
        }

        // ---- 能力判定 ----
        var hitboxChild = EnsureChild(root.transform, HitboxChildName);
        hitboxChild.localPosition = Vector3.zero; // 位置由施放中的能力決定，這裡固定在腳底原點
        var hitbox = EnsureComponent<UnitAttackHitbox>(hitboxChild.gameObject);
        var hitboxSO = new SerializedObject(hitbox);
        hitboxSO.FindProperty("origin").objectReferenceValue = root.transform;
        hitboxSO.FindProperty("hitLayer").intValue = ~0;
        hitboxSO.FindProperty("drawGizmos").boolValue = true;
        hitboxSO.ApplyModifiedPropertiesWithoutUndo();

        // ---- 著地判定點 ----
        var groundCheck = EnsureChild(root.transform, GroundCheckChildName);
        groundCheck.localPosition = new Vector3(0f, 0.06f, 0f);

        // ---- 生命 ----
        var damageable = EnsureComponent<Damageable>(root);
        var damageableSO = new SerializedObject(damageable);
        damageableSO.FindProperty("maxHp").intValue = Mathf.Max(unit.maxHp, 1);
        damageableSO.FindProperty("invincible").boolValue = unit.invincible;
        damageableSO.FindProperty("deactivateOnDeath").boolValue = false; // 死亡演出由 UnitBrain 接手
        damageableSO.FindProperty("spriteRenderer").objectReferenceValue = renderer;
        damageableSO.FindProperty("flashColor").colorValue = new Color(1f, 0.85f, 0.8f);
        damageableSO.FindProperty("flashDuration").floatValue = 0.12f;
        damageableSO.ApplyModifiedPropertiesWithoutUndo();

        // ---- 控制器 ----
        var brain = EnsureComponent<UnitBrain>(root);
        var brainSO = new SerializedObject(brain);
        brainSO.FindProperty("definition").objectReferenceValue = unit;
        brainSO.FindProperty("body").objectReferenceValue = rigidbody;
        brainSO.FindProperty("bodyCollider").objectReferenceValue = capsule;
        brainSO.FindProperty("spriteAnimator").objectReferenceValue = spriteAnimator;
        brainSO.FindProperty("unityAnimator").objectReferenceValue = unityAnimator;
        brainSO.FindProperty("stateAnimBinder").objectReferenceValue = stateAnimBinder;
        brainSO.FindProperty("damageable").objectReferenceValue = damageable;
        brainSO.FindProperty("attackHitbox").objectReferenceValue = hitbox;
        brainSO.FindProperty("groundCheck").objectReferenceValue = groundCheck;
        brainSO.FindProperty("groundCheckRadius").floatValue = GroundCheckRadius;
        brainSO.FindProperty("target").objectReferenceValue = null;  // 場景物件存不進 Prefab，改用自動尋找
        brainSO.FindProperty("leader").objectReferenceValue = null;
        brainSO.FindProperty("autoFindTarget").boolValue = true;
        brainSO.FindProperty("groundLayer").intValue = groundMask;
        brainSO.FindProperty("drawGizmos").boolValue = true;
        brainSO.ApplyModifiedPropertiesWithoutUndo();
    }

    /// <summary>顯示物件：已經有序列圖就用第一格並依顯示高度縮放，否則畫一個依種類上色的佔位方塊。</summary>
    private static void ApplyVisual(UnitDefinition unit, Transform visual, SpriteRenderer renderer)
    {
        Sprite representative = FindRepresentativeFrame(unit);

        if (representative != null)
        {
            renderer.drawMode = SpriteDrawMode.Simple;
            renderer.sprite = representative;
            renderer.color = Color.white;

            float nativeHeight = representative.rect.height / Mathf.Max(representative.pixelsPerUnit, 0.0001f);
            float scale = nativeHeight > 0.0001f ? unit.visualHeight / nativeHeight : 1f;
            visual.localScale = new Vector3(scale, scale, 1f);
            // 圖的樞紐在中心時，站在地面上的角色中心高度 = 顯示高度的一半（根物件原點 = 腳底）
            visual.localPosition = new Vector3(0f, unit.visualHeight * 0.5f, 0f);
            return;
        }

        renderer.sprite = AssetDatabase.GetBuiltinExtraResource<Sprite>("UI/Skin/UISprite.psd"); // 有邊框，可 Sliced
        renderer.drawMode = SpriteDrawMode.Sliced;
        renderer.size = new Vector2(unit.bodySize.x * 1.2f, unit.visualHeight);
        renderer.color = PlaceholderColor(unit.kind);
        visual.localScale = Vector3.one;
        visual.localPosition = new Vector3(0f, unit.visualHeight * 0.5f, 0f);
    }

    /// <summary>代表圖：優先用預設動畫的第一格，沒有就用第一段有內容的動畫的第一格。</summary>
    private static Sprite FindRepresentativeFrame(UnitDefinition unit)
    {
        var defaultClip = unit.FindClip(unit.defaultClipName);
        if (defaultClip != null && defaultClip.HasFrames && defaultClip.frames[0] != null) return defaultClip.frames[0];

        if (unit.animationClips == null) return null;
        foreach (var clip in unit.animationClips)
        {
            if (clip == null || !clip.HasFrames) continue;
            foreach (var frame in clip.frames)
                if (frame != null) return frame;
        }
        return null;
    }

    /// <summary>佔位外觀的顏色：不同種類一眼分得出來。</summary>
    private static Color PlaceholderColor(UnitKind kind)
    {
        switch (kind)
        {
            case UnitKind.Flying: return new Color(0.45f, 0.75f, 0.95f);
            case UnitKind.Ally: return new Color(0.45f, 0.85f, 0.55f);
            case UnitKind.Boss: return new Color(0.9f, 0.35f, 0.35f);
            case UnitKind.Beast: return new Color(0.8f, 0.6f, 0.35f);
            case UnitKind.Critter: return new Color(0.85f, 0.8f, 0.4f);
            case UnitKind.Turret: return new Color(0.6f, 0.6f, 0.65f);
            default: return new Color(0.62f, 0.42f, 0.85f);
        }
    }

    private static T EnsureComponent<T>(GameObject target) where T : Component
    {
        var component = target.GetComponent<T>();
        return component != null ? component : target.AddComponent<T>();
    }

    private static Transform EnsureChild(Transform parent, string childName)
    {
        var child = parent.Find(childName);
        if (child != null) return child;

        var created = new GameObject(childName);
        created.transform.SetParent(parent, false);
        return created.transform;
    }

    #endregion
}
