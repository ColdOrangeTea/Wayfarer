using UnityEditor;
using UnityEngine;
using ProcAnim.Core;
using ProcAnim.Demo;

namespace ProcAnim.EditorTools
{
    /// <summary>
    /// 在 Scene 視窗畫出鏈的物理質點與約束連線（play mode 時有資料）。
    /// 此工具是由 A_Good_Ink 使用 AI 生成的工具。補足 <see cref="ProcAnimDebugOverlay"/> 只在 Game 視窗畫 GL 的不足。
    ///
    /// 使用方式：選取含 <see cref="IDebugChains"/> 的物件（如 GrassField），進 play mode 即可在 Scene 視窗看到疊圖。
    /// 可重複執行：純顯示，不產生任何資產。
    /// </summary>
    public static class ChainGizmoDrawer
    {
        [DrawGizmo(GizmoType.Selected | GizmoType.NonSelected)]
        private static void DrawGrass(GrassField grass, GizmoType type)
        {
            if (!Application.isPlaying) return;
            DrawChains(grass as IDebugChains);
        }

        private static void DrawChains(IDebugChains dc)
        {
            if (dc == null) return;
            int chains = dc.ChainCount;
            for (int c = 0; c < chains; c++)
            {
                int pc = dc.GetChainPointCount(c);
                Vector3 prev = Vector3.zero;
                for (int i = 0; i < pc; i++)
                {
                    Vector3 p = dc.GetChainPoint(c, i);
                    Gizmos.color = i == 0 ? Color.red : Color.yellow;
                    Gizmos.DrawSphere(p, 0.02f);
                    if (i > 0)
                    {
                        Gizmos.color = new Color(0.2f, 0.9f, 1f, 0.5f);
                        Gizmos.DrawLine(prev, p);
                    }
                    prev = p;
                }
            }
        }
    }
}
