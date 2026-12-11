# 动作参考

所有动作由 `cli/bridge-client.mjs` 发出：

```bash
node cli/bridge-client.mjs <action> [--path x] [--mode x] [--level x] [--limit n] [--cmd x] [--url x] [--clear] [--project 工程路径]
```

返回统一字段：`ok` `action` `message` `file` `count` `version` `scene` `isPlaying` `isCompiling` `isPaused`

---

## 状态

| 动作 | 做什么 | 参数 | 返回 |
|---|---|---|---|
| `ping` | 探活。编辑器在不在、桥有没有加载 | — | `pong` + 当前日志条数 |
| `ready` | 等编译/导入稳定 ≥1s 后回，带 pid 和当前场景 | — | `scene` `path` `pid` |
| `status` | 当前是否在编译/导入/播放 | — | `compiling` `updating` `playing` `scene` |
| `save` | `SaveAll()`：保存所有打开的场景与资源 | — | — |
| `close` | 保存后请求编辑器退出。**会等播放模式结束、编译结束、场景不脏才退** | — | — |

`ready` 和 `status` 会等到 `EditorApplication.isCompiling/isUpdating` 为假且稳定 1 秒，避免拿到"刚编完"的假状态。

## 编译

| 动作 | 做什么 | 注意 |
|---|---|---|
| `compile` | `AssetDatabase.Refresh(ForceUpdate)` | **改完 .cs 必须调一次**，否则编辑器不会重编 |
| `recompile` | Refresh + `CompilationPipeline.RequestScriptCompilation()` | 更彻底，会主动请求重编 |

编译结果由 `OnAssemblyCompiled` 自动落盘：`Library/DshUnityMcp/compile.json`（最新一次，带文件/行/列/错误数）和 `Logs/compile.log`（每次一行，可翻历史）。

## 播放模式

| 动作 | 做什么 | 注意 |
|---|---|---|
| `play` | 进入 Play Mode | 已在播放则不动 |
| `stop` | 退出 Play Mode | — |
| `pause` | **切换**暂停（不是设为暂停） | 返回值里带 `paused=true/false` |

## 日志

| 动作 | 做什么 | 参数 |
|---|---|---|
| `logs` | 取最近的**非 info** 日志（error/warning/assert/exception），最多 400 条 | — |
| `console` | 把日志 dump 到 `Logs/unity-console.log`，可按级别过滤 | `--level error` `--limit 200` `--clear`（dump 后清空） |
| `errors` | 最近 20 条 error/exception/assert 摘要 | — |

编辑器侧只保留 500 条环形缓冲。`logs` 故意跳过 info，否则会被大量 Debug.Log 淹没。

## 场景与层级

| 动作 | 做什么 | 参数 |
|---|---|---|
| `hierarchy` | 当前场景层级 dump 到 `Logs/unity-hierarchy.json`（最多 12 层，扁平数组） | — |
| `scene` | 场景操作 | `--mode load\|additive\|save\|new` `--path Assets/...` |

`scene` 的限制：
- 播放模式下**不能** load/additive/save
- `load` 要求文件真实存在（会先 `File.Exists`）
- `new` 不给 path 时落到 `Assets/Scenes/New.unity`

`hierarchy` 不用嵌套 JSON，因为 `JsonUtility` 嵌套超过 10 层会被截断；扁平结构也更好 grep。

## 截图

| 动作 | 做什么 | 参数 |
|---|---|---|
| `shot` | `ScreenCapture.CaptureScreenshot` 存 PNG | `--path Logs/ui.png` `--delay 1500` |

**只在 Play Mode 下有效**，不在播放模式直接返回 `ok=false`。

⚠️ `ScreenCapture` 拍的和人眼看到的不完全一样（实测 IMGUI depth=0 的不出现）。要看"人眼看到的东西"用 `cli/screen-snap.py` 抓桌面。

## 菜单与代码

| 动作 | 做什么 | 参数 |
|---|---|---|
| `menu` | `EditorApplication.ExecuteMenuItem(path)` | `--path "Tools/Your Tool/Build"` |
| `exec` | 反射调用静态方法 | `--path "Namespace.Class.Method"` |

`menu` 返回 `ok=false` 通常意味着菜单路径写错，或该菜单项当前被禁用。

## 脏资源排查

| 动作 | 做什么 |
|---|---|
| `dirty` | 列出 `Assets/` 下 IsPersistent 且 IsDirty 的资源 |
| `savedirty` | 逐个 `SaveAssetIfDirty`，报告还剩哪些没存下去 |
| `reimport` | 对脏资源强制 `ImportAsset`，再 Refresh |
| `cleardirty` | 清除脏标记（**不保存**） |

这组动作解决的是"编辑器关不掉，因为某个资源是脏的，但你不知道是哪个"。

## UI 交互

| 动作 | 做什么 | 参数 |
|---|---|---|
| `click` | 触发 Button 的 `onClick` | `--path 按钮名`；不给则点场景里第一个 Button |
| `press` | 按 GameObject 名字找 Button 并触发 | `--path 按钮名`（必填） |

依赖 `com.unity.ugui`。两个动作行为接近，`click` 允许不指定名字。

## 沙箱逃逸

这两个动作不控制 Unity，而是**借编辑器的手做 DSH/pwsh 做不到的事**。

| 动作 | 做什么 | 为什么需要 |
|---|---|---|
| `launch` | 从编辑器进程拉起一个可执行文件 | DSH 的 pwsh 跑在作业对象里，子进程会被连带杀掉（Edge 多进程架构起不来） |
| `http` | 用 `UnityWebRequest` 下载 URL 到磁盘 | DSH 的 pwsh 出不去（代理 403），编辑器走系统代理 |

`launch` 参数：`--path <exe>` `--cmd "参数"`。返回 `launched pid=...`，**不跟踪子进程存活**。
`http` 参数：`--url` `--path <落盘路径>` `--limit <超时秒>`。成功返回 `bytes=N`。

---

## 探针（probe）

桥不认识你的游戏，但你可以注册自己的运行时查询。

| 动作 | 做什么 |
|---|---|
| `probe` | 不带参数：列出所有已注册探针；`--cmd <名字>`：执行指定探针 |

内置三个，不依赖任何游戏类型：

| 探针 | 做什么 |
|---|---|
| `near` | 列出 `Player` tag 物体周围的对象及距离。`--limit 8` 指定半径（米，默认 8） |
| `models` | 列出场景里用到的网格及数量。`--limit 100` 限制输出条数 |
| `state` | 场景规模（根对象 / Transform 总数 / 活动数）+ 编辑器状态，不含游戏逻辑 |

### 注册自己的探针

在任意 `Editor` 目录下放一个实现 `IUnityBridgeProbe` 的类，桥启动后自动发现：

```csharp
public class SanityProbe : IUnityBridgeProbe
{
    public string Name { get { return "sanity"; } }
    public string Run(string arg, int limit)
    {
        return "sanity=" + PlayerSanity.Instance.Value;
    }
}
```

```bash
node cli/bridge-client.mjs probe --cmd sanity
```

不需要改桥的源码，也不需要任何注册表。单个探针构造失败不会拖垮其它探针。

---

## 未知动作

返回 `ok=false` + `unknown action: xxx`，不会崩。
