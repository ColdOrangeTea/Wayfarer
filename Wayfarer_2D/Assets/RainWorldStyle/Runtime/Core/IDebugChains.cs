using UnityEngine;

namespace ProcAnim.Core
{
    /// <summary>
    /// 供 debug 疊圖讀取「鏈狀結構」以正確畫出質點與約束連線。
    /// 一個物件可含多條鏈（例如草叢一株一條），避免把不同鏈的點連錯。
    /// 純唯讀，僅供視覺化。
    /// </summary>
    public interface IDebugChains
    {
        /// <summary>鏈的數量。</summary>
        int ChainCount { get; }
        /// <summary>第 chain 條鏈的質點數。</summary>
        int GetChainPointCount(int chain);
        /// <summary>第 chain 條鏈第 localIndex 個質點的世界座標。</summary>
        Vector3 GetChainPoint(int chain, int localIndex);
    }
}
