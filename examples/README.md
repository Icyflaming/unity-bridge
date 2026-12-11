# examples

## MinimalProbe.cs

一个最小探针示例：注册自己的运行时查询，桥会自动发现它。

把文件放到任意 Unity 工程的 `Assets/Editor/` 下（和 `UnityBridge.cs` 同级），等编译完成：

```bash
node cli/bridge-client.mjs probe --project "E:/your/project"
# probes: near, models, state, minimal

node cli/bridge-client.mjs probe --cmd minimal --path hello --project "E:/your/project"
# ✓ minimal
```

`MinimalProbe` 只做一件事：把 `--path` 传进来的字符串原样回显，用来确认"探针注册 → 参数传递 → 回包"整条链路是通的。

## 验证安装

装好桥之后，按顺序跑：

```bash
# 1. 桥活了吗
node cli/bridge-client.mjs ping --project "E:/your/project"

# 2. 编辑器状态
node cli/bridge-client.mjs status --project "E:/your/project"

# 3. 有哪些探针
node cli/bridge-client.mjs probe --project "E:/your/project"

# 4. 场景层级（落盘到 Logs/unity-hierarchy.json）
node cli/bridge-client.mjs hierarchy --project "E:/your/project"

# 5. 有没有脏资源
node cli/bridge-client.mjs dirty --project "E:/your/project"
```

五条全绿（退出码 0）说明桥工作正常。
