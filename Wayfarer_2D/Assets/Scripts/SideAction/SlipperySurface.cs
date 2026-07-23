using UnityEngine;

/// <summary>
/// 滑面（冰面）標記組件：掛在地形物件上，玩家站在其上時由 PlayerController2D 讀取並套用手感。
///
/// 冰面的核心是「低摩擦滑行（動量保留）」，而不是單純把速度數值放大：
///   - 起步 / 推進保持較高反應（accelerationMultiplier 接近 1）→ 輕觸方向鍵就能讓物件滑動起來。
///   - 放開方向鍵 / 轉身時的摩擦大幅降低（slideFrictionMultiplier 接近 0）→ 動量保留、長距離滑行。
/// 這樣「輕微移動就會導致滑行」，而不是只反映在最高速度的加乘上。
/// 可調整倍率做出不同滑度的表面（薄冰 / 厚冰 / 油漬地板等）。
/// </summary>
public class SlipperySurface : MonoBehaviour
{
    [Tooltip("滑行摩擦倍率（越小越滑）：放開方向鍵或急轉身時的減速倍率。接近 0 → 幾乎不減速、長距離滑行。")]
    [Range(0f, 1f)] public float slideFrictionMultiplier = 0.06f;

    [Tooltip("推進反應倍率：起步 / 加速的加速度倍率。保持較高（接近 1）讓輕觸方向鍵就能推動物件滑行；設 1 = 與地面一樣好起步。")]
    [Range(0.1f, 1f)] public float accelerationMultiplier = 0.8f;

    [Tooltip("最高速度倍率（冰面上滑行略快於一般地面）。設 1 = 與地面相同。")]
    [Min(0.1f)] public float speedMultiplier = 1.1f;
}
