using UnityEngine;

namespace ProcAnim.Core
{
    /// <summary>
    /// 質點鏈的可覆寫參數集（ScriptableObject preset）。
    /// 生物身上的 Verlet 鏈可共用同一份 preset，方便統一調校；Prefab Variant 也常只換這份 preset。
    /// 建立方式：Project 視窗右鍵 → Create → ProcAnim → Chain Preset。
    /// </summary>
    [CreateAssetMenu(fileName = "ChainPreset", menuName = "ProcAnim/Chain Preset", order = 0)]
    public sealed class ChainPreset : ScriptableObject
    {
        [Header("質量")]
        [Tooltip("每個質點的質量（越大越不易被風/外力推動）。")]
        [Range(0.01f, 10f)] public float mass = 1f;

        [Header("積分")]
        [Tooltip("Verlet 阻尼（速度保留比例）。越接近 1 越飄、越接近 0 越黏滯；建議 0.90~0.99。")]
        [Range(0.5f, 1f)] public float damping = 0.98f;

        [Tooltip("重力加速度（世界座標）。2D 表現通常只給 y 分量。")]
        public Vector3 gravity = new Vector3(0f, -9.81f, 0f);

        [Header("約束求解")]
        [Tooltip("每個 tick 的 Gauss-Seidel 鬆弛迭代次數。越多越硬挺、越穩定，但越耗效能；建議 4~12。")]
        [Range(1, 20)] public int iterations = 8;

        [Tooltip("彎曲剛性（0~1）。0＝像觸手一樣軟，1＝像樹枝一樣挺。")]
        [Range(0f, 1f)] public float bendStiffness = 0.3f;

        [Tooltip("最大彎折角（度）。<=0 表示關閉角度限制；用來避免鏈條自我打結。")]
        [Range(0f, 180f)] public float maxBendAngle = 0f;

        [Header("環境影響")]
        [Tooltip("風場對本鏈的影響權重（0＝無視風，1＝完全受風）。")]
        [Range(0f, 4f)] public float windInfluence = 1f;

        [Tooltip("空氣拖曳係數，額外壓抑高速抖動。")]
        [Range(0f, 4f)] public float drag = 0.1f;

        [Header("地形碰撞")]
        [Tooltip("每個質點的碰撞半徑（做地形推出用）。")]
        [Range(0f, 1f)] public float collisionRadius = 0.05f;

        [Tooltip("接觸地面時的切向摩擦（0＝無摩擦滑動，1＝立刻停住）。")]
        [Range(0f, 1f)] public float friction = 0.4f;

        /// <summary>取得單一質點的反質量（invMass）。質量為 0 或負時視為固定點（invMass=0）。</summary>
        public float InverseMass => mass > 0f ? 1f / mass : 0f;
    }
}
