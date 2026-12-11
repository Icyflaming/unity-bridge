# unity-bridge

A **file-mailbox bridge** for the Unity / Tuanjie editor. No ports, no tokens, no sockets — scripts or AI agents control the editor by reading and writing JSON files.

[中文](README.md) | English

![architecture](docs/architecture.svg)

## Why not MCP

The usual approach (mcp-unity and friends) opens a TCP port, configures a token, and maintains a connection. This bridge does the opposite: **both sides just read and write one folder**.

```
<Project>/Library/DshUnityMcp/<id>.request.json    ← client writes
<Project>/Library/DshUnityMcp/<id>.response.json   ← editor replies
```

Advantages:
- No port, no firewall rule, works over remote desktop
- An editor crash or restart leaves no broken connection behind
- Requests are skipped while the compiler is busy, so nothing lands in a half-compiled state

## Relationship to unity-verify

They complement each other:

| | [unity-verify](https://github.com/Icyflaming/unity-verify) | unity-bridge |
|---|---|---|
| Editor required | No | **Yes** |
| When | Pre-commit / CI | During a session / interactive debugging |
| Checks | Static assets and references (`.meta`, PNG, scene guids) | Live state (play mode, screenshots, logs, dirty assets) |
| Output | Exit code + report | JSON reply + files on disk |

Typical combo: `unity-verify` blocks bad commits in CI, `unity-bridge` lets your tooling see what the running editor is doing.

## Components

| File | Role |
|---|---|
| `UnityPlugin/UnityBridge.cs` | Editor-side plugin. Drop into `Assets/Editor/` |
| `UnityPlugin/UnityBridgeProbe.cs` | Probe interface + built-in `near` / `models` / `state` |
| `cli/bridge-client.mjs` | Client: `send()` plus a CLI |
| `cli/compile-state.mjs` | Single source of truth for compile status |
| `cli/screen-snap.py` | Desktop screenshot + brightness / red-pixel statistics |
| `install.ps1` | One-command install into a project |

## Install

```powershell
.\install.ps1 -Project "E:\your\unity\project"
```

Or copy `UnityPlugin/*.cs` into `<Project>/Assets/Editor/` by hand, then:

```bash
node cli/bridge-client.mjs ping --project "E:/your/unity/project"
```

If `Library/DshUnityMcp/hello.txt` appears, the bridge is alive.

## Usage

```bash
node cli/bridge-client.mjs play
node cli/bridge-client.mjs shot --path Logs/ui.png --delay 1500
node cli/bridge-client.mjs console --level error --limit 100
node cli/bridge-client.mjs hierarchy
node cli/bridge-client.mjs menu --path "Tools/Your Tool/Build"
node cli/bridge-client.mjs compile
```

As a module:

```js
import { send } from './cli/bridge-client.mjs'
const r = await send('ping', {}, { project: 'E:/your/unity/project' })
```

Project is resolved from, in order: `--project`, `UNITY_PROJECT`, `UNITY_BRIDGE_DIR`, then the current directory.

## Actions

Full reference: [docs/ACTIONS.md](docs/ACTIONS.md). Groups:

- **state**: `ping` `ready` `status` `save` `close`
- **compile**: `compile` `recompile`
- **play mode**: `play` `stop` `pause`
- **logs**: `logs` `console` `errors`
- **scene**: `hierarchy` `scene`
- **screenshot**: `shot`
- **menu/code**: `menu` `exec`
- **dirty assets**: `dirty` `savedirty` `reimport` `cleardirty`
- **UI**: `click` `press`
- **probes**: `probe` (custom runtime queries; built-in `near` `models` `state`)
- **escape hatch**: `launch` `http` (start a process / download a file from inside the editor)

## Compile status: why one file is not enough

Why `compile-state.mjs` exists:

- **`compile.json` alone lies.** After a failed compile, if you revert the file, Unity does not compile again (the source matches the last successful build). `compile.json` stays at FAIL while the current source is fine.
- **Timestamps alone lie.** A failed compile does not touch the dll, so "never compiled" and "compile failed" look identical.

The verdict needs both: **the last compile succeeded, or the source is not newer than the dll**.

## Screenshots: why grab the desktop

`screen-snap.py` captures the whole desktop instead of calling `ScreenCapture`. The reason is practical: `ScreenCapture` and OnGUI counters do not show the same thing a user sees — in testing, IMGUI at depth 0 does not appear in `ScreenCapture` at all. Grabbing the screen is what the user actually sees.

```bash
python cli/screen-snap.py Logs/shots 40 1.0
```

Outputs `shot_00.png ...` plus `summary.csv` with per-frame brightness, red-pixel count and the red bounding box.

## Probes

The bridge knows nothing about your game. Register your own runtime queries by placing a class anywhere under an `Editor` folder:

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

No source changes to the bridge, no registry. A probe that fails to construct is caught and does not break the others.

## Known limits

- The editor must be **open** (the bridge runs inside `EditorApplication.update`)
- Modal dialogs block it
- `shot` only means something in Play Mode
- `click` / `press` require `com.unity.ugui`

## License

MIT
