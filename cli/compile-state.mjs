/**
 * 编译状态的**唯一判据来源**。ubridge / watch-compile / regress 都从这里拿，别再各写一份。
 *
 * 为什么不能只看 compile.json：编译失败后把文件删掉或改回去，Unity 不会再编一次
 * （源码与上次成功产物一致），compile.json 会停在 FAIL，但当前源码其实是好的。
 * 为什么不能只看时间戳：一次失败的编译不改 dll，而"没编过"和"编失败"在时间戳上长得一模一样。
 * 两个合起来才判得准：verdict = 上次编译成功 或 源码不比 dll 新。
 */
import { readdirSync, readFileSync, statSync } from 'node:fs'
import path from 'node:path'

const SKIP_DIRS = new Set(['Library', 'Temp', 'obj', '.git'])

/** 递归找最新的匹配文件（默认 .cs），跳过 Library/Temp/obj */
export function newestFile(dir, filter, out = { file: '', ms: 0 }) {
  let entries
  try { entries = readdirSync(dir, { withFileTypes: true }) } catch { return out }
  for (const e of entries) {
    const full = path.join(dir, e.name)
    if (e.isDirectory()) {
      if (!SKIP_DIRS.has(e.name)) newestFile(full, filter, out)
      continue
    }
    if (!filter(e.name)) continue
    try {
      const ms = statSync(full).mtimeMs
      if (ms > out.ms) { out.ms = ms; out.file = full }
    } catch { /* ignore */ }
  }
  return out
}

/** 最新 .cs 的 mtime vs 最新 Assembly-CSharp*.dll 的 mtime */
export function compileState(projectPath) {
  const src = newestFile(path.join(projectPath, 'Assets'), (n) => n.endsWith('.cs'))
  const asmDir = path.join(projectPath, 'Library', 'ScriptAssemblies')
  let built = { file: '', ms: 0 }
  try {
    for (const n of readdirSync(asmDir)) {
      if (!/^Assembly-CSharp.*\.dll$/.test(n)) continue
      const ms = statSync(path.join(asmDir, n)).mtimeMs
      if (ms > built.ms) built = { file: n, ms }
    }
  } catch { /* 还没编过 */ }
  return { src, built, stale: src.ms > built.ms + 1000 }
}

/** 编辑器在 CompilationPipeline.assemblyCompilationFinished 里落盘的最新一次结果 */
export function readCompileJson(bridgeDir) {
  try {
    return JSON.parse(readFileSync(path.join(bridgeDir, 'compile.json'), 'utf8').replace(/^\uFEFF/, ''))
  } catch {
    return null
  }
}

/** 一句话结论：当前源码能不能用 + 为什么 */
export function compileVerdict(projectPath, bridgeDir) {
  const cj = readCompileJson(bridgeDir)
  const st = compileState(projectPath)
  const ok = cj ? cj.ok || !st.stale : !st.stale
  let reason
  if (!cj) reason = st.stale ? `没有 compile.json，且 ${path.relative(projectPath, st.src.file)} 比 dll 新` : '没有 compile.json（编辑器没编过）'
  else if (cj.ok) reason = `${cj.assembly} 编译通过${cj.warningCount ? `，${cj.warningCount} 个警告` : ''}`
  else if (!st.stale) reason = `${cj.assembly} 源码已与上次成功构建一致（compile.json 记的那次失败已不在源码树里）`
  else reason = `${cj.assembly} 编译失败：${cj.errorCount} 个错误`
  return { ok, reason, compile: cj, state: st }
}

/** CompilerMessage.message 自带 "Assets\\x.cs(4,36): error CS1525: " 前缀，去掉 */
export function cleanMessage(message) {
  return String(message || '').replace(/^.*?\.cs\(\d+,\d+\):\s*/, '')
}
