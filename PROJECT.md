# unity-bridge

> 从 003 抽出的 Unity 编辑器文件信箱桥 + 编译判据 + 抓屏截图。不依赖网络、端口、token。

## 目标

把「让脚本 / AI 控制 Unity 编辑器」做成独立、可移植的插件：
写一个 JSON 到 `Library/DshUnityMcp/`，编辑器在下一帧读到并执行，结果写回另一个 JSON。

## 状态（2026-12-11）

- `UnityPlugin/UnityBridge.cs` 剥离完成：原 1161 行 → 698 行，26 个通用动作，游戏专属类引用 0（已核）
- 未做真实编译验证（本机缺 Unity 程序集）；进编辑器后看 `Library/DshUnityMcp/compile.json` 的 `errorCount`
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
