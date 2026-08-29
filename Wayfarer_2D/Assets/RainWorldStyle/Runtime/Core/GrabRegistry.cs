using System.Collections.Generic;
using UnityEngine;

namespace ProcAnim.Core
{
    /// <summary>
    /// 可被滑鼠抓取／甩動的物理物件（一組質點）。這是物理層 API，供 debug 工具驗證外觀延遲與約束穩定性。
    /// </summary>
    public interface IGrabbable
    {
        /// <summary>可抓取的質點數。</summary>
        int PointCount { get; }
        /// <summary>所屬平面 z（供把螢幕座標投到正確平面）。</summary>
        float LayerZ { get; }
        /// <summary>取得質點目前世界座標。</summary>
        Vector3 GetPoint(int index);
        /// <summary>抓住某質點。</summary>
        void Grab(int index);
        /// <summary>把抓住的質點拖到新世界座標。</summary>
        void DragTo(int index, Vector3 worldPos);
        /// <summary>釋放某質點。</summary>
        void Release(int index);
    }

    /// <summary>
    /// 全域可抓取物件註冊表。生物／草叢在啟用時登記自己，debug 工具據此找出最靠近滑鼠的質點。
    /// </summary>
    public static class GrabRegistry
    {
        private static readonly List<IGrabbable> targets = new List<IGrabbable>(64);

        /// <summary>目前登記的可抓取物件（唯讀）。</summary>
        public static IReadOnlyList<IGrabbable> Targets => targets;

        /// <summary>登記一個可抓取物件。</summary>
        public static void Register(IGrabbable t)
        {
            if (t != null && !targets.Contains(t)) targets.Add(t);
        }

        /// <summary>取消登記。</summary>
        public static void Unregister(IGrabbable t)
        {
            targets.Remove(t);
        }

        /// <summary>
        /// 在所有登記物件中找出離 <paramref name="worldPos"/> 最近、且在 <paramref name="maxDistance"/> 內的質點。
        /// </summary>
        /// <returns>找到回傳 true，並輸出物件與質點索引。</returns>
        public static bool FindNearest(Vector3 worldPos, float maxDistance, out IGrabbable target, out int index)
        {
            target = null;
            index = -1;
            float best = maxDistance * maxDistance;
            for (int t = 0; t < targets.Count; t++)
            {
                IGrabbable g = targets[t];
                int c = g.PointCount;
                for (int i = 0; i < c; i++)
                {
                    Vector3 p = g.GetPoint(i);
                    p.z = worldPos.z;
                    float d = (p - worldPos).sqrMagnitude;
                    if (d < best)
                    {
                        best = d;
                        target = g;
                        index = i;
                    }
                }
            }
            return target != null;
        }
    }
}
