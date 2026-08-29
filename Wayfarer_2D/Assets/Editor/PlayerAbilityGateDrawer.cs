using Assets.Scripts.SideAction;
using UnityEditor;
using UnityEngine;

/// <summary>
/// PlayerAbilityGate（能力功能開關）的自訂 Inspector 繪製。
/// 此工具是由 A_Good_Ink 使用 AI 生成的工具。
///
/// 做什麼：把「可用性」下拉選單和能力名稱畫在同一行；只有選「條件解鎖」時，
///   才多顯示一行「條件代號 (Unlock ID)」欄位，避免啟用 / 停用時出現用不到的欄位，Inspector 更乾淨。
/// 位置：Assets/Editor/（只在編輯器內執行）。
///
/// 可重複執行：純繪製邏輯，不產生任何資產。
/// </summary>
[CustomPropertyDrawer(typeof(PlayerAbilityGate))]
public class PlayerAbilityGateDrawer : PropertyDrawer
{
    private const int ConditionalIndex = (int)AbilityAvailability.LockedUntilCondition;

    public override float GetPropertyHeight(SerializedProperty property, GUIContent label)
    {
        float line = EditorGUIUtility.singleLineHeight;
        var availability = property.FindPropertyRelative("availability");
        bool conditional = availability != null && availability.enumValueIndex == ConditionalIndex;
        return conditional ? line * 2f + EditorGUIUtility.standardVerticalSpacing : line;
    }

    public override void OnGUI(Rect position, SerializedProperty property, GUIContent label)
    {
        EditorGUI.BeginProperty(position, label, property);

        var availability = property.FindPropertyRelative("availability");
        var conditionId = property.FindPropertyRelative("unlockConditionId");
        float line = EditorGUIUtility.singleLineHeight;

        // 第一行：能力名稱 + 可用性下拉（啟用 / 停用 / 條件解鎖）
        Rect firstLine = new Rect(position.x, position.y, position.width, line);
        if (availability != null)
            EditorGUI.PropertyField(firstLine, availability, label);

        // 只有「條件解鎖」才顯示條件代號欄位
        if (availability != null && availability.enumValueIndex == ConditionalIndex && conditionId != null)
        {
            Rect secondLine = new Rect(position.x,
                position.y + line + EditorGUIUtility.standardVerticalSpacing, position.width, line);

            EditorGUI.indentLevel++;
            EditorGUI.PropertyField(secondLine, conditionId,
                new GUIContent("條件代號 (Unlock ID)",
                    "runtime 呼叫 PlayerAbilities.UnlockByCondition(此代號) 即解鎖此能力；" +
                    "可對應劇情旗標、道具、成就。留空則只能由程式直接 Unlock(能力)。"));
            EditorGUI.indentLevel--;
        }

        EditorGUI.EndProperty();
    }
}
