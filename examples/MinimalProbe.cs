using System.Text;
using UnityEditor;
using UnityEngine;

namespace DshUnityMcp
{
    /// <summary>
    /// 最小探针示例。放到任意工程的 Assets/Editor/ 下即可被桥自动发现：
    ///
    ///   node cli/bridge-client.mjs probe                      → 列出它
    ///   node cli/bridge-client.mjs probe --cmd minimal --path hi  → 回显 hi
    ///
    /// 它存在的意义是验证「注册 → 参数 → 回包」整条链路，不是实际功能。
    /// 换成你自己的逻辑时只改 Run() 即可。
    /// </summary>
    public class MinimalProbe : IUnityBridgeProbe
    {
        public string Name { get { return "minimal"; } }

        public string Run(string arg, int limit)
        {
            var sb = new StringBuilder();
            sb.Append("echo=").Append(string.IsNullOrEmpty(arg) ? "(empty)" : arg);
            sb.Append(" limit=").Append(limit);
            sb.Append(" scene=").Append(UnityEngine.SceneManagement.SceneManager.GetActiveScene().name);
            sb.Append(" playing=").Append(EditorApplication.isPlaying);
            return sb.ToString();
        }
    }
}
