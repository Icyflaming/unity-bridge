// unity-bridge 客户端：向编辑器发一条请求，等它回包。
//
// 作为命令用：
//   node cli/bridge-client.mjs ping
//   node cli/bridge-client.mjs play | stop | pause
//   node cli/bridge-client.mjs shot --path Logs/ui.png [--delay 1500]
//   node cli/bridge-client.mjs menu --path "Tools/Your Tool/Build"
//   node cli/bridge-client.mjs hierarchy            → Logs/unity-hierarchy.json
//   node cli/bridge-client.mjs console --level error --limit 200
//   node cli/bridge-client.mjs scene --mode load --path Assets/Scenes/Foo.unity
//   node cli/bridge-client.mjs compile              （改完 .cs 必须调一次才会重编）
//   node cli/bridge-client.mjs dirty | savedirty | reimport | cleardirty
//
// 作为模块用：
//   import { send } from './bridge-client.mjs'
//   const r = await send('ping')
//
// 项目定位（任选其一）：
//   --project <path>           命令行参数
//   UNITY_PROJECT=<path>       环境变量
//   UNITY_BRIDGE_DIR=<path>    直接指定信箱目录（最优先）
//   否则用当前工作目录
//
// 退出码：0 成功；3 编辑器回 ok=false；2 超时/编辑器没开
import fs from 'node:fs'
import path from 'node:path'
import crypto from 'node:crypto'
import { fileURLToPath } from 'node:url'

/** 信箱目录：Library/DshUnityMcp，位于 Unity 工程根下。 */
export function bridgeDir(projectPath) {
  if (process.env.UNITY_BRIDGE_DIR) return process.env.UNITY_BRIDGE_DIR
  const project = projectPath || process.env.UNITY_PROJECT || process.cwd()
  return path.join(project, 'Library', 'DshUnityMcp')
}

/** 发一条请求，等编辑器回包。超时抛错。 */
export async function send(action, args = {}, opts = {}) {
  const { timeout = 20000, delayMs = 0, project } = opts
  const dir = bridgeDir(project)
  fs.mkdirSync(dir, { recursive: true })
  if (delayMs > 0) await new Promise((r) => setTimeout(r, delayMs))

  const id = crypto.randomUUID().replaceAll('-', '')
  const reqFile = path.join(dir, id + '.request.json')
  const respFile = path.join(dir, id + '.response.json')

  // 先写 .tmp 再 rename：编辑器可能正好扫到半截文件
  fs.writeFileSync(reqFile + '.tmp', JSON.stringify({
    id,
    action,
    arg: args && typeof args.path === 'string' ? args.path : '',
    args: args || {},
    expires: Date.now() + timeout,
  }))
  fs.renameSync(reqFile + '.tmp', reqFile)

  const deadline = Date.now() + timeout
  while (Date.now() < deadline) {
    if (fs.existsSync(respFile)) {
      let reply = null
      try { reply = JSON.parse(fs.readFileSync(respFile, 'utf8')) } catch { }
      if (reply) {
        try { fs.unlinkSync(respFile) } catch { }
        let data = {}
        try { data = JSON.parse(reply.data || '{}') } catch { data = {} }
        return {
          ok: !!reply.success,
          action: data.action || action,
          message: reply.message || '',
          file: reply.file || data.file || '',
          count: reply.count || data.count || 0,
          version: reply.version || data.version || '',
          scene: reply.scene || data.scene || '',
          isPlaying: typeof reply.isPlaying === 'boolean' ? reply.isPlaying : !!data.playing,
          isCompiling: typeof reply.isCompiling === 'boolean' ? reply.isCompiling : !!data.compiling,
          isPaused: !!reply.isPaused,
        }
      }
    }
    await new Promise((r) => setTimeout(r, 200))
  }
  try { fs.unlinkSync(reqFile) } catch { }
  throw new Error(`超时 ${timeout}ms：编辑器没响应（在编译？有模态框？）`)
}

const isMain = process.argv[1] && path.resolve(process.argv[1]) === fileURLToPath(import.meta.url)

if (isMain) {
  const argv = process.argv.slice(2)
  const action = (argv[0] ?? 'ping').toLowerCase()
  const flag = (name, dflt = '') => {
    const i = argv.indexOf('--' + name)
    return i >= 0 && argv[i + 1] !== undefined && !argv[i + 1].startsWith('--') ? argv[i + 1] : dflt
  }
  const has = (name) => argv.includes('--' + name)
  const timeout = Number(flag('timeout', '20000')) || 20000
  const project = flag('project', '') || undefined

  const args = {
    path: flag('path', ''),
    mode: flag('mode', ''),
    level: flag('level', ''),
    cmd: flag('cmd', ''),
    url: flag('url', ''),
    limit: Number(flag('limit', '0')) || 0,
    clear: has('clear'),
  }

  try {
    const reply = await send(action, args, { timeout, delayMs: Number(flag('delay', '0')) || 0, project })
    if (has('raw')) console.log(JSON.stringify(reply, null, 2))
    else {
      console.log(`${reply.ok ? '✓' : '✗'} ${reply.action}: ${reply.message}${reply.file ? '  → ' + reply.file : ''}${reply.count ? '  (n=' + reply.count + ')' : ''}`)
      console.log(`  unity ${reply.version} · scene ${reply.scene || '(unsaved)'} · playing=${reply.isPlaying} compiling=${reply.isCompiling} paused=${reply.isPaused}`)
    }
    process.exit(reply.ok ? 0 : 3)
  } catch (e) {
    console.error('✗ ' + e.message)
    process.exit(2)
  }
}
