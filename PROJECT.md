# unity-bridge

> 从 003 抽出的 Unity 编辑器文件信箱桥 + 编译判据 + 抓屏截图。不依赖网络、端口、token。

## 目标

把「让脚本 / AI 控制 Unity 编辑器」做成独立、可移植的插件：
写一个 JSON 到 `Library/DshUnityMcp/`，编辑器在下一帧读到并执行，结果写回另一个 JSON。

## 状态（2026-12-11）

- **已发布**：https://github.com/Icyflaming/unity-bridge（Public）
- 探针扩展点：`IUnityBridgeProbe` + `probe` 动作。内置 `near`（Player 周围）/ `models`（网格统计）/ `state`（场景规模），用户放任意 Editor 目录即自动注册
- `UnityPlugin/UnityBridge.cs` 剥离完成：原 1161 行 → 757 行，27 个通用动作，游戏专属类引用 0（已核）
- `click` 里遗留的 `GameObject.Find("ClickMe")` 已改成按名字找 / 找第一个，不再硬编码
- `focus-and-snap.ps1` 未随包发布（依赖 003 的 `win32.cs` 且硬编码 DSH python 路径）
- **已验证（2026-12-11）**：无头编译 `exit=0`、零 `error CS`，`Assembly-CSharp-Editor.dll` 含全部 5 个类型；GUI 编辑器实跑 `ping`/`status`/`probe`/`dirty`/`hierarchy` 全部成功
- 未验证：`play`/`stop`/`shot`/`click`/`press` 需要 Play Mode 的动作
- `click` / `press` 依赖 `com.unity.ugui`（Unity 标配，但裸项目可能没有）
- 来源：`E:\unitywork\003` 只读复制，003 未改动

## 入口

- `UnityPlugin/UnityBridge.cs` — 编辑器侧，复制到目标项目 `Assets/Editor/`
- `cli/bridge-client.mjs` — 客户端
- `cli/compile-state.mjs` — 编译状态唯一判据
- `cli/screen-snap.py` — 抓桌面截图

## 下一步

1. 等 UnityBridge.cs 通用化完成，验证文件里不再出现任何游戏类名
2. 自测：在 003 的工程副本上跑 `ping` / `play` / `shot`，确认通用动作可用
3. 发 GitHub，写 README 英文版
