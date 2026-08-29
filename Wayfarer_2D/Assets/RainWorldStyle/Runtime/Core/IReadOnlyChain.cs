using System;
using UnityEngine;

namespace ProcAnim.Core
{
    /// <summary>
    /// 物理／外觀分離的「唯讀界線」。外觀層（ChainRenderer、CosmeticFollower、StrandSpawner…）
    /// 只能透過本介面讀取物理鏈的狀態，永遠拿不到可寫入的參考，因此無法回寫物理層。
    ///
    /// 回傳型別刻意全部是 <see cref="ReadOnlySpan{T}"/> 或值型別：
    ///   - ReadOnlySpan 讓外觀層連陣列元素都改不動；
    ///   - 值型別的插值結果是複本，改了也影響不到物理資料。
    /// 具體的寫入 API（AddForce / SetPin / Grab…）只存在於 <see cref="VerletChain"/> 具體類別上，
    /// 不在此介面，所以只要外觀類別的欄位型別是 IReadOnlyChain，就從編譯期保證零回寫。
    /// </summary>
    public interface IReadOnlyChain
    {
        /// <summary>鏈上質點數量。</summary>
        int Count { get; }

        /// <summary>本鏈所屬的 2D 圖層 z 值（外觀依此做前後遮擋，每層 -0.01f 遞增）。</summary>
        float LayerZ { get; }

        /// <summary>目前這個物理 tick 的質點位置（唯讀視圖）。</summary>
        ReadOnlySpan<Vector3> Points { get; }

        /// <summary>上一個物理 tick 的質點位置（唯讀視圖），供外觀層以 Alpha 做插值。</summary>
        ReadOnlySpan<Vector3> PrevPoints { get; }

        /// <summary>
        /// 取得第 <paramref name="index"/> 個質點在「上一 tick 與這一 tick 之間」的插值位置。
        /// </summary>
        /// <param name="index">質點索引。</param>
        /// <param name="alpha">0＝上一 tick，1＝這一 tick，由 <see cref="FixedStepDriver.Alpha"/> 提供。</param>
        /// <returns>插值後的世界座標（複本，不影響物理層）。</returns>
        Vector3 SampleInterpolated(int index, float alpha);
    }
}
