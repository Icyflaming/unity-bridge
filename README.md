# unity-bridge

中文 | [English](README.en.md)

Unity / 团结引擎编辑器的**文件信箱桥**。不依赖网络、端口、token，AI 或脚本可以直接控制编辑器：进 Play、截图、读日志、跑菜单、刷编译。

## 为什么不是 MCP

主流方案（mcp-unity 之类）要开 TCP 端口、配 token、维持连接。这套桥反过来：**两边只读写一个文件夹**。

```
<Project>/Library/DshUnityMcp/<id>.request.json    ← 客户端写
<Project>/Library/DshUnityMcp/<id>.response.json   ← 编辑器回
```

好处：
- 不需要端口，不占防火墙，跨机器/远程桌面都能用
- 编辑器崩溃/重启不会留下坏连接
- 编译器 busy 时自动跳过，不会把请求塞进半编译状态

![architecture](docs/architecture.svg)

## 和 unity-verify 的区别

两者互补，不是替代关系：

| | [unity-verify](https://github.com/Icyflaming/unity-verify) | unity-bridge |
|---|---|---|
| 需要编辑器 | 不需要 | **需要** |
| 使用时机 | 提交前 / CI | 运行中 / 交互调试 |
| 查什么 | 静态资产与引用（`.meta`、PNG、场景 guid） | 实时状态（播放、截图、日志、脏资源） |
| 输出 | 退出码 + 报告 | JSON 回包 + 落盘文件 |

典型组合：CI 里用 `unity-verify` 挡坏提交，本机调试时用 `unity-bridge` 让 AI 或脚本看见编辑器里正在发生什么。

## 组成

| 文件 | 作用 |
|---|---|
| `UnityPlugin/UnityBridge.cs` | 编辑器侧插件，放 `Assets/Editor/` |
| `cli/bridge-client.mjs` | 客户端：`send()` 函数 + 命令行 |
| `cli/compile-state.mjs` | 编译状态的唯一判据 |
| `cli/screen-snap.py` | 抓桌面截图 + 亮度/红像素统计 |

## 安装

1. 把 `UnityPlugin/UnityBridge.cs` 复制到 `<YourProject>/Assets/Editor/`
2. 回到编辑器等它编译完
3. `node cli/bridge-client.mjs ping`

## 用法

```bash
# 指定工程（否则用当前目录）
node cli/bridge-client.mjs ping --project "E:/your/unity/project"

node cli/bridge-client.mjs play
node cli/bridge-client.mjs shot --path Logs/ui.png --delay 1500
node cli/bridge-client.mjs console --level error --limit 100
node cli/bridge-client.mjs hierarchy
node cli/bridge-client.mjs menu --path "Tools/Your Tool/Build"
node cli/bridge-client.mjs compile
```

作为模块：

```js
import { send } from './cli/bridge-client.mjs'
const r = await send('ping', {}, { project: 'E:/your/unity/project' })
```

## 可用动作

完整说明见 [docs/ACTIONS.md](docs/ACTIONS.md)。分组概览：

- **状态**：`ping` `ready` `status` `save` `close`
- **编译**：`compile` `recompile`
- **播放模式**：`play` `stop` `pause`
- **日志**：`logs` `console` `errors`
- **场景/层级**：`hierarchy` `scene`
- **截图**：`shot`
- **菜单/代码**：`menu` `exec`
- **脏资源**：`dirty` `savedirty` `reimport` `cleardirty`
- **UI 交互**：`click` `press`
- **探针**：`probe`（列出/执行自定义探针；内置 `near` `models` `state`）
- **沙箱逃逸**：`launch` `http`（借编辑器之手拉起进程 / 下载文件）

## 编译状态：为什么不能只看一个文件

`compile-state.mjs` 存在的理由：

- **只看 `compile.json` 会错**：编译失败后把文件改回去，Unity 不会再编一次（源码与上次成功产物一致），`compile.json` 停在 FAIL，但当前源码其实是好的。
- **只看时间戳会错**：一次失败的编译不改 dll，于是"没编过"和"编失败"在时间戳上长得一模一样。

判据是两者合起来：**上次编译成功，或源码不比 dll 新**。

```js
import { compileVerdict } from './cli/compile-state.mjs'
const v = compileVerdict('E:/your/unity/project', 'E:/your/unity/project/Library/DshUnityMcp')
// v.ok / v.reason
```

## 截图：为什么抓桌面而不是 ScreenCapture

### 两种截图

`shot` 动作（`ScreenCapture`）在 Play Mode 下抓 Game View，产出像这样（1131×748，实测）：

![shot example](docs/shot-example.png)

`screen-snap.py` 则抓整个桌面。原因很实际：`ScreenCapture` / OnGUI 计数这类"检测手段"和用户看到的画面**不是一回事**——实测 `ScreenCapture` 里连 depth=0 的 IMGUI 都不出现。抓屏 = 人眼看到的东西。

```bash
python cli/screen-snap.py Logs/shots 40 1.0
```

输出 `shot_00.png ...` + `summary.csv`（每个时间点的平均亮度、红色像素数、红色包围盒）。

## 已知限制

- 需要编辑器**开着**（桥跑在 `EditorApplication.update` 里）
- 打开模态对话框期间不响应
- `shot` 只在 Play Mode 下有意义

## License

MIT
