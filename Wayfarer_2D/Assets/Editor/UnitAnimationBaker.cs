using System.Collections.Generic;
using Assets.Scripts.SideAction;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

/// <summary>
/// 生物動畫烘焙器：把生物設定表裡的 2D 序列圖烘焙成 Unity 的 .anim 動畫檔與 AnimatorController，
/// 並依「動畫索引」自動接好 Any State 轉場，讓 UnitBrain 可以直接用整數參數切換動畫狀態。
/// 此工具是由 A_Good_Ink 使用 AI 生成的工具。
///
/// 做什麼 / 產出：
///   Assets/Animations/SideAction/&lt;生物名稱&gt;/&lt;生物名稱&gt;_&lt;動畫名稱&gt;.anim（每段動畫一個）
///   Assets/Animations/SideAction/&lt;生物名稱&gt;/&lt;生物名稱&gt;.controller
///     - 每段動畫一個 Animator 狀態
///     - 一個整數參數 UnitClip（值 = 動畫在設定表清單中的索引）
///     - Any State → 各狀態的轉場，條件為 UnitClip Equals 該動畫的索引
///
/// 使用方式：生物編輯器（Tools → SideAction → 生物編輯器）的「動畫」分頁 → 烘焙成 AnimatorController。
///   烘焙完把設定表的「動畫播放方式」改成 AnimatorController，再重新產生 Prefab 即可。
///
/// 可重複執行：.anim 與 .controller 都是就地更新（同一路徑，GUID 不變，Prefab 上的引用不會斷）；
///             Controller 內的狀態與轉場每次重建，所以請不要手動在裡面加狀態，改用設定表的動畫清單。
/// </summary>
public static class UnitAnimationBaker
{
    private const string AnimationRoot = "Assets/Animations/SideAction";
    private const float StateColumnSpacing = 260f;
    private const float StateRowSpacing = 70f;
    private const int StatesPerColumn = 8;

    /// <summary>這份設定表的動畫資料夾。</summary>
    public static string AnimationDir(UnitDefinition unit)
    {
        return AnimationRoot + "/" + UnitPrefabBuilder.SanitizeFileName(unit != null ? unit.displayName : "Unit");
    }

    /// <summary>這份設定表的 AnimatorController 路徑。</summary>
    public static string ControllerPath(UnitDefinition unit)
    {
        string safeName = UnitPrefabBuilder.SanitizeFileName(unit != null ? unit.displayName : "Unit");
        return AnimationDir(unit) + "/" + safeName + ".controller";
    }

    /// <summary>單段動畫的 .anim 路徑。</summary>
    public static string ClipPath(UnitDefinition unit, string clipName)
    {
        string safeName = UnitPrefabBuilder.SanitizeFileName(unit != null ? unit.displayName : "Unit");
        return AnimationDir(unit) + "/" + safeName + "_" + UnitPrefabBuilder.SanitizeFileName(clipName) + ".anim";
    }

    /// <summary>
    /// 烘焙：把所有「已填序列圖」的動畫做成 .anim，並重建 AnimatorController 的狀態與轉場。
    /// </summary>
    /// <param name="unit">生物設定表。</param>
    /// <param name="bakedClipCount">實際烘焙出幾段動畫。</param>
    /// <returns>產出的 AnimatorController；失敗時回傳 null。</returns>
    public static AnimatorController Bake(UnitDefinition unit, out int bakedClipCount)
    {
        bakedClipCount = 0;

        if (unit == null)
        {
            Debug.LogWarning("[UnitAnimationBaker] 沒有指定生物設定表，烘焙已取消。");
            return null;
        }

        if (unit.animationClips == null || unit.animationClips.Count == 0)
        {
            Debug.LogWarning("[UnitAnimationBaker] 「" + unit.displayName + "」還沒有任何動畫欄位，烘焙已取消。");
            return null;
        }

        SideActionSetupTool.EnsureFolder(AnimationDir(unit));

        // ---- 每段有序列圖的動畫烘成一個 .anim ----
        var clipByName = new Dictionary<string, AnimationClip>();
        foreach (var definitionClip in unit.animationClips)
        {
            if (definitionClip == null || string.IsNullOrEmpty(definitionClip.clipName)) continue;
            if (!definitionClip.HasFrames) continue; // 還沒填圖的動畫不做，避免產生空檔案

            var clip = BakeClip(unit, definitionClip);
            if (clip == null) continue;

            clipByName[definitionClip.clipName] = clip;
            bakedClipCount++;
        }

        if (bakedClipCount == 0)
        {
            Debug.LogWarning("[UnitAnimationBaker] 「" + unit.displayName +
                "」的動畫清單裡沒有任何已填序列圖的動畫，沒有東西可以烘焙。");
            return null;
        }

        var controller = BuildController(unit, clipByName);

        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
        return controller;
    }

    #region .anim

    /// <summary>把一段序列圖做成 AnimationClip（已存在就就地更新，GUID 不變）。</summary>
    private static AnimationClip BakeClip(UnitDefinition unit, SpriteSequenceClip source)
    {
        string path = ClipPath(unit, source.clipName);
        var clip = AssetDatabase.LoadAssetAtPath<AnimationClip>(path);
        bool isNew = clip == null;

        if (isNew) clip = new AnimationClip();

        clip.frameRate = Mathf.Max(source.frameRate, 0.1f);

        // 序列圖動畫 = 對 Visual 上 SpriteRenderer 的 m_Sprite 做 PPtr 曲線
        // （path 留空 = 動畫與 SpriteRenderer 在同一個物件上，本工具產生的 Prefab 就是這樣擺）
        var binding = EditorCurveBinding.PPtrCurve(string.Empty, typeof(SpriteRenderer), "m_Sprite");

        float step = 1f / Mathf.Max(source.frameRate, 0.1f);
        var keys = new List<ObjectReferenceKeyframe>();

        for (int i = 0; i < source.frames.Length; i++)
        {
            if (source.frames[i] == null) continue;
            keys.Add(new ObjectReferenceKeyframe { time = i * step, value = source.frames[i] });
        }

        if (keys.Count == 0)
        {
            Debug.LogWarning("[UnitAnimationBaker] 動畫「" + source.clipName + "」的每一格都是空的，已略過。");
            return null;
        }

        // 補一格結尾（讓最後一格也有完整的顯示時間，總長度 = 幀數 ÷ 幀率）
        keys.Add(new ObjectReferenceKeyframe
        {
            time = source.frames.Length * step,
            value = keys[keys.Count - 1].value,
        });

        AnimationUtility.SetObjectReferenceCurve(clip, binding, keys.ToArray());

        var settings = AnimationUtility.GetAnimationClipSettings(clip);
        settings.loopTime = source.loop;
        AnimationUtility.SetAnimationClipSettings(clip, settings);

        if (isNew) AssetDatabase.CreateAsset(clip, path);
        else EditorUtility.SetDirty(clip);

        return clip;
    }

    #endregion

    #region AnimatorController

    /// <summary>建立 / 重建 AnimatorController：每段動畫一個狀態，Any State 依 UnitClip 索引轉過去。</summary>
    private static AnimatorController BuildController(UnitDefinition unit, Dictionary<string, AnimationClip> clips)
    {
        string path = ControllerPath(unit);
        var controller = AssetDatabase.LoadAssetAtPath<AnimatorController>(path);

        if (controller == null)
        {
            controller = AnimatorController.CreateAnimatorControllerAtPath(path);
            if (controller == null)
            {
                Debug.LogWarning("[UnitAnimationBaker] 建立 AnimatorController 失敗：" + path);
                return null;
            }
        }

        EnsureIntParameter(controller, UnitBrain.AnimatorClipParameter);

        var stateMachine = controller.layers[0].stateMachine;

        // 先清掉舊的轉場與狀態再重建（狀態內容完全由設定表決定）
        foreach (var transition in stateMachine.anyStateTransitions)
            stateMachine.RemoveAnyStateTransition(transition);

        foreach (var child in stateMachine.states)
            stateMachine.RemoveState(child.state);

        AnimatorState defaultState = null;
        int placed = 0;

        // 索引必須與設定表的動畫清單一致：UnitBrain 用 GetClipIndex(名稱) 設定 UnitClip
        for (int index = 0; index < unit.animationClips.Count; index++)
        {
            var definitionClip = unit.animationClips[index];
            if (definitionClip == null || string.IsNullOrEmpty(definitionClip.clipName)) continue;
            if (!clips.TryGetValue(definitionClip.clipName, out var motion) || motion == null) continue;

            Vector3 position = new Vector3(
                260f + (placed / StatesPerColumn) * StateColumnSpacing,
                (placed % StatesPerColumn) * StateRowSpacing,
                0f);

            var state = stateMachine.AddState(definitionClip.clipName, position);
            state.motion = motion;
            state.writeDefaultValues = false;
            placed++;

            var anyTransition = stateMachine.AddAnyStateTransition(state);
            anyTransition.hasExitTime = false;
            anyTransition.duration = 0f;          // 序列圖動畫用硬切，不做混合
            anyTransition.canTransitionToSelf = false;
            anyTransition.AddCondition(AnimatorConditionMode.Equals, index, UnitBrain.AnimatorClipParameter);

            if (defaultState == null || definitionClip.clipName == unit.defaultClipName) defaultState = state;
        }

        if (defaultState != null) stateMachine.defaultState = defaultState;

        EditorUtility.SetDirty(controller);
        return controller;
    }

    private static void EnsureIntParameter(AnimatorController controller, string parameterName)
    {
        foreach (var parameter in controller.parameters)
        {
            if (parameter.name != parameterName) continue;
            if (parameter.type == AnimatorControllerParameterType.Int) return;

            controller.RemoveParameter(parameter); // 型別不對就換掉
            break;
        }

        controller.AddParameter(parameterName, AnimatorControllerParameterType.Int);
    }

    #endregion
}
