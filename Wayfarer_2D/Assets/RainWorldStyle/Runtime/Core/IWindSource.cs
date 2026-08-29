using UnityEngine;

namespace ProcAnim.Core
{
    /// <summary>
    /// 風場取樣抽象。放在 Core 是為了讓 <see cref="VerletChain"/> 不必反向依賴 Environment 的具體型別，
    /// 由 <c>ProcAnim.Environment.WindField</c> 實作。
    /// </summary>
    public interface IWindSource
    {
        /// <summary>
        /// 取樣某位置、某時間點的風力向量（世界座標，單位可視為加速度貢獻）。
        /// </summary>
        /// <param name="worldPos">取樣位置。</param>
        /// <param name="time">模擬時間（秒），用固定步的 SimTime 以維持決定性。</param>
        Vector3 Sample(Vector3 worldPos, float time);
    }
}
