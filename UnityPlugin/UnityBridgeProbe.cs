using System;
using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace DshUnityMcp
{
    /// <summary>
    /// 探针扩展点。桥不认识你的游戏，但你可以注册自己的运行时查询。
    ///
    /// 用法：在任意 Editor 目录下放一个实现此接口的类，它会被自动发现：
    ///
    ///     public class MySanityProbe : IUnityBridgeProbe
    ///     {
    ///         public string Name { get { return "sanity"; } }
    ///         public string Run(string arg, int limit)
    ///         {
    ///             return "sanity=" + PlayerSanity.Instance.Value;
    ///         }
    ///     }
    ///
    /// 然后：node cli/bridge-client.mjs probe --cmd sanity
    /// 不带 --cmd 时列出所有已注册探针。
    /// </summary>
    public interface IUnityBridgeProbe
    {
        /// 命令行里用的名字，全局唯一
        string Name { get; }

        /// arg 来自 --path，limit 来自 --limit（0 表示未指定）
        string Run(string arg, int limit);
    }

    // ===================== 内置通用探针 =====================
    // 这三个不依赖任何游戏类型，任何项目都能用。

    /// 玩家（Player tag）周围有什么。
    public class NearProbe : IUnityBridgeProbe
    {
        public string Name { get { return "near"; } }

        public string Run(string arg, int limit)
        {
            var player = GameObject.FindGameObjectWithTag("Player");
            if (player == null) return "no object tagged Player (set a tag in the scene first)";

            float radius = limit > 0 ? limit : 8f;
            var sb = new StringBuilder();
            int n = 0;
            foreach (var t in UnityEngine.Object.FindObjectsOfType<Transform>())
            {
                if (t == null || t == player.transform) continue;
                float d = Vector3.Distance(player.transform.position, t.position);
                if (d > radius) continue;
                if (n++ >= 200) { sb.Append("... (capped at 200)\n"); break; }
                sb.Append(t.name).Append(" dist=").Append(d.ToString("0.0")).Append('\n');
            }
            return sb.Length == 0 ? "nothing within " + radius + "m" : sb.ToString();
        }
    }

    /// 场景里用到了哪些网格，各多少次。
    public class ModelsProbe : IUnityBridgeProbe
    {
        public string Name { get { return "models"; } }

        public string Run(string arg, int limit)
        {
            var counts = new Dictionary<string, int>();
            foreach (var mf in UnityEngine.Object.FindObjectsOfType<MeshFilter>())
            {
                if (mf == null || mf.sharedMesh == null) continue;
                string k = mf.sharedMesh.name;
                counts[k] = counts.ContainsKey(k) ? counts[k] + 1 : 1;
            }

            var sb = new StringBuilder();
            int n = 0;
            int cap = limit > 0 ? limit : 100;
            foreach (var kv in counts)
            {
                if (n++ >= cap) { sb.Append("... (capped at ").Append(cap).Append(")\n"); break; }
                sb.Append(kv.Key).Append(" x").Append(kv.Value).Append('\n');
            }
            return sb.Length == 0 ? "no mesh filters in the active scene" : sb.ToString();
        }
    }

    /// 场景规模与编辑器状态，不含任何游戏逻辑。
    public class StateProbe : IUnityBridgeProbe
    {
        public string Name { get { return "state"; } }

        public string Run(string arg, int limit)
        {
            var sc = SceneManager.GetActiveScene();
            int roots = sc.GetRootGameObjects().Length;
            int total = 0;
            int active = 0;
            foreach (var t in UnityEngine.Object.FindObjectsOfType<Transform>())
            {
                if (t == null) continue;
                total++;
                if (t.gameObject.activeInHierarchy) active++;
            }
            return "scene=" + sc.name
                + " roots=" + roots
                + " transforms=" + total
                + " active=" + active
                + " playing=" + EditorApplication.isPlaying
                + " paused=" + EditorApplication.isPaused;
        }
    }
}
