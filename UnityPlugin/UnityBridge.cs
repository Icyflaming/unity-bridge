using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using UnityEditor;
using UnityEditor.Compilation;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

// DSH ⇄ 团结编辑器 文件信箱桥（自建，替代 mcp-unity，不依赖网络/端口/token）
//
// 协议（目录 Library/DshUnityMcp）：
//   请求 {id}.request.json      {"id":"32位hex","action":"menu","args":{...},"delayMs":0,"expires":<ms>}
//   响应 {id}.response.json     {"id":"...","ok":true,"action":"...","message":"...","file":"...","count":N,
//                                "version":"2022.3.62t8","scene":"Assets/...","isPlaying":false,...}
// 谁在跑：编辑器 update 循环里每 0.25s 扫一次；编译中/导入中跳过，避免打断。
//
// 动作一览（客户端 tools/diag/unity-bridge.mjs 里有同样的命令名）：
//   ping                 编辑器状态
//   ready / status       编译稳定（≥1s）后的就绪 / 状态查询
//   play / stop / pause  播放模式（pause 是切换）
//   shot                 截图到 args.path（必须在播放模式）
//   menu                 执行菜单项 args.path（等价 mcp 的 execute_menu_item）
//   hierarchy            场景层级 dump 到 Logs/unity-hierarchy.json
//   console              日志（info/warning/error/exception）dump 到 Logs/unity-console.log
//   scene                args.mode = load|additive|save|new，args.path
//   recompile            强制重编脚本
//   compile              AssetDatabase.Refresh（改了脚本后必须调一次才会重编）
//   save / close         存盘 / 存盘后退出编辑器
//   dirty / savedirty / reimport / cleardirty   脏资源排查
//   exec                 反射调用无参静态方法（arg = "Type.Method"）
//   logs / errors        非 info 日志环 / 最近 error 环
//   click / press        触发按钮 onClick（press 按 GameObject 名字找）
//   launch / http        由编辑器（沙箱外）拉起进程 / 下载 URL 到磁盘
//
// 通用版说明（2026-12-11）：原文件把「通用编辑器控制」和「某个特定游戏的运行时探针」
// （武器面板 / 背包 / 理智 / 对话 / 雕像摆位 / 刷怪等）混在一个类里。那些探针引用了
// 只存在于该游戏的类，搬进任意别的 Unity 项目必然编译失败，已整段删除；
// 这里只保留不依赖游戏代码的编辑器能力。
namespace DshUnityMcp
{
    // 2026-12-06 归并：原来拆成 ProjectBridge + DiagBridge 两个类、两个目录、两个轮询者，
    // 实际只有一个是活的，另一个的坑（请求被谁删掉、改完编译没生效）比收益大，于是合并成一个类。
    // 协议见 docs/playbooks/unity-bridge.md：Library/DshUnityMcp/<id>.request.json → <id>.response.json。
    // 编译结果另由 OnAssemblyCompiled 落盘：Library/DshUnityMcp/compile.json（最新一次，带文件/行/列）
    // 和 Logs/compile.log（每次一行，事后翻历史）。
    [InitializeOnLoad]
    public static class DshUnityBridge
    {
        // ---------- 数据结构 ----------
        [Serializable] public class Args
        {
            public string path;
            public string mode;
            public string level;
            public string cmd;
            public string url;
            public int limit;
            public bool clear;
        }

        [Serializable] public class Request
        {
            public string id;
            public string action;
            public string arg;          // native menu/exec 用（字符串）
            public Args args;           // 其余动作用（对象）
            public int delayMs;
            public long expires;
        }

        [Serializable] public class Reply
        {
            // 两套字段名并存：老客户端读 ok，tools/mcp/ubridge.mjs 读 success。合并后一份回包两边都认。
            public string id;
            public string action;
            public bool ok;
            public bool success;
            public string message;
            public string file;
            public int count;
            public int pid;
            public string version;
            public string scene;
            public bool isPlaying;
            public bool isCompiling;
            public bool isPaused;
            public string data;         // native 动作的结构化回包（JSON 字符串）
        }

        [Serializable] public class LogEntry
        {
            public string time;
            public string level;
            public string message;
            public string stack;
        }

        [Serializable] public class Node
        {
            public string name;
            public bool active;
            public string tag;
            public int layer;
            public int depth;
            public string path;
            public List<string> components = new List<string>();
        }

        [Serializable] public class HierarchyDump
        {
            public string scene;
            public int total;
            // 拍平成数组：JsonUtility 序列化嵌套超过 10 层会被截断，而且扁平的更好 grep
            public List<Node> nodes = new List<Node>();
        }

        // ---------- 状态 ----------
        // 归并后本类就是唯一的桥：自己轮询 Library/DshUnityMcp。
        // Root 与老 ProjectBridge 共用 Library/DshUnityMcp，留下旧目录只为兼容残留脚本。
        static readonly string Root = Path.GetFullPath(Path.Combine(Application.dataPath, "../Library/DshUnityMcp"));
        static readonly List<LogEntry> logs = new List<LogEntry>();
        const int LogCap = 500;
        const string BridgeVersion = "2026-12-11 generic-1";

        static double next;
        static double executeAt = -1;
        static Request scheduled;

        // 编译/导入稳定时长的锚点（ready/status 要等它 ≥1s 才回，避免"刚编完"的假状态）
        static double stableSince;

        static DshUnityBridge()
        {
            try
            {
                Directory.CreateDirectory(Root);
                File.WriteAllText(Path.Combine(Root, "hello.txt"),
                    "bridge v2 " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " pid=" + System.Diagnostics.Process.GetCurrentProcess().Id);
            }
            catch { }
            Application.logMessageReceived += OnLog;
            CompilationPipeline.assemblyCompilationFinished += OnAssemblyCompiled;
            EditorApplication.update += Update;
        }

        // 编译结果**一结束就落盘**：不用轮询、不用刮 Editor.log，带文件名/行号/列号。
        // 客户端读 Library/DshUnityMcp/compile.json 就是最新一次（含报错），ubridge compile-status 走这条路。
        static void OnAssemblyCompiled(string assemblyPath, CompilerMessage[] messages)
        {
            try
            {
                var errs = new List<string>();
                int warn = 0;
                foreach (var m in messages)
                {
                    if (m.type == CompilerMessageType.Error)
                    {
                        if (errs.Count < 50)
                            errs.Add("{\"file\":" + J(m.file) + ",\"line\":" + m.line + ",\"column\":" + m.column
                                + ",\"message\":" + J(m.message) + "}");
                    }
                    else if (m.type == CompilerMessageType.Warning) warn++;
                }

                string asm = Path.GetFileNameWithoutExtension(assemblyPath ?? "");
                var sb = new StringBuilder();
                sb.Append("{\"ts\":").Append(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds())
                  .Append(",\"time\":").Append(J(DateTime.Now.ToString("HH:mm:ss.fff")))
                  .Append(",\"assembly\":").Append(J(asm))
                  .Append(",\"ok\":").Append(B(errs.Count == 0))
                  .Append(",\"errorCount\":").Append(errs.Count)
                  .Append(",\"warningCount\":").Append(warn)
                  .Append(",\"pid\":").Append(System.Diagnostics.Process.GetCurrentProcess().Id)
                  .Append(",\"errors\":[").Append(string.Join(",", errs.ToArray())).Append("]}");

                try
                {
                    Directory.CreateDirectory(Root);
                    string target = Path.Combine(Root, "compile.json");
                    string tmp = target + ".tmp";
                    File.WriteAllText(tmp, sb.ToString());
                    // File.Move 在目标已存在时会抛 IOException（.NET Framework）——2026-12-06 踩过：
                    // 第一次写成功，之后每次都被 catch 吞掉，compile.json 永远停在第一次的结果。
                    if (File.Exists(target)) File.Delete(target);
                    File.Move(tmp, target);
                }
                catch { }

                // 追加一行到 Logs/compile.log，给"事后翻历史"用（compile.json 只留最新一次）
                try
                {
                    string logDir = Path.GetFullPath(Path.Combine(Application.dataPath, "../Logs"));
                    Directory.CreateDirectory(logDir);
                    string head = errs.Count == 0
                        ? DateTime.Now.ToString("HH:mm:ss.fff") + "  OK   " + asm + "  warn=" + warn
                        : DateTime.Now.ToString("HH:mm:ss.fff") + "  FAIL " + asm + "  err=" + errs.Count
                          + "  warn=" + warn + "  " + FirstError(messages);
                    File.AppendAllText(Path.Combine(logDir, "compile.log"), head + "\n");
                }
                catch { }
            }
            catch { /* 编译回调里绝不能抛 */ }
        }

        static string FirstError(CompilerMessage[] messages)
        {
            foreach (var m in messages)
                if (m.type == CompilerMessageType.Error)
                    return Path.GetFileName(m.file) + ":" + m.line + " " + m.message;
            return "";
        }

        static void OnLog(string condition, string stackTrace, LogType type)
        {
            var e = new LogEntry
            {
                time = DateTime.Now.ToString("HH:mm:ss.fff"),
                level = LevelName(type),
                message = condition,
                stack = type == LogType.Log ? "" : stackTrace,
            };
            logs.Add(e);
            if (logs.Count > LogCap) logs.RemoveAt(0);
        }

        static string LevelName(LogType t)
        {
            switch (t)
            {
                case LogType.Error: return "error";
                case LogType.Assert: return "assert";
                case LogType.Warning: return "warning";
                case LogType.Exception: return "exception";
                default: return "info";
            }
        }

        // ---------- 主循环 ----------
        static void Update()
        {
            if (scheduled != null)
            {
                if (EditorApplication.timeSinceStartup >= executeAt)
                {
                    Request req = scheduled;
                    scheduled = null;
                    RunSafely(req);
                }
                return;
            }

            bool busy = EditorApplication.isCompiling || EditorApplication.isUpdating;
            if (busy) { stableSince = 0; return; }
            if (stableSince == 0) stableSince = EditorApplication.timeSinceStartup;

            if (EditorApplication.timeSinceStartup < next) return;
            next = EditorApplication.timeSinceStartup + 0.25;
            if (!Directory.Exists(Root)) return;

            foreach (string file in Directory.GetFiles(Root, "*.request.json"))
            {
                Request request = null;
                try { request = JsonUtility.FromJson<Request>(File.ReadAllText(file)); } catch { }
                if (request == null || string.IsNullOrEmpty(request.id)) { try { File.Delete(file); } catch { } continue; }
                if (Path.GetFileName(file) != request.id + ".request.json") { try { File.Delete(file); } catch { } continue; }
                if (request.expires > 0 && request.expires < DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()) { try { File.Delete(file); } catch { } continue; }

                // ready/status 要等编译/导入稳定 1 秒以上；其它动作照常执行（请求文件留着，下一跳再来）
                if ((request.action == "ready" || request.action == "status")
                    && EditorApplication.timeSinceStartup - stableSince < 1.0) continue;

                try { File.Delete(file); } catch { }

                if (request.delayMs > 0)
                {
                    scheduled = request;
                    executeAt = EditorApplication.timeSinceStartup + request.delayMs / 1000.0;
                    return;
                }
                RunSafely(request);
            }
        }

        static void RunSafely(Request request)
        {
            try { Run(request); }
            catch (Exception e) { Write(request.id, request.action, false, e.GetType().Name + ": " + e.Message, null, 0); }
        }

        static void Run(Request request)
        {
            Args a = request.args ?? new Args();
            int n;

            switch (request.action)
            {
                case "ping":
                    Write(request.id, request.action, true, "pong", null, logs.Count);
                    break;

                // ---- 编辑器生命周期 ----
                case "ready":
                {
                    var sc = SceneManager.GetActiveScene();
                    WriteData(request.id, request.action, true, "ready",
                        "{\"pid\":" + System.Diagnostics.Process.GetCurrentProcess().Id
                        + ",\"scene\":" + J(sc.name) + ",\"path\":" + J(sc.path) + "}");
                    break;
                }

                case "status":
                {
                    var sc = SceneManager.GetActiveScene();
                    WriteData(request.id, request.action, true, "status",
                        "{\"compiling\":" + B(EditorApplication.isCompiling)
                        + ",\"updating\":" + B(EditorApplication.isUpdating)
                        + ",\"playing\":" + B(EditorApplication.isPlaying)
                        + ",\"scene\":" + J(sc.name) + ",\"path\":" + J(sc.path) + "}");
                    break;
                }

                case "recompile":
                    AssetDatabase.Refresh(ImportAssetOptions.ForceUpdate);
                    CompilationPipeline.RequestScriptCompilation();
                    WriteData(request.id, request.action, true, "recompile requested", "");
                    break;

                case "exec":
                    InvokeStatic(request.arg);
                    WriteData(request.id, request.action, true, "exec ok: " + request.arg, "");
                    break;

                case "logs":
                {
                    var picked = new List<string>();
                    for (int i = logs.Count - 1; i >= 0 && picked.Count < 400; i--)
                    {
                        if (logs[i].level == "info") continue;
                        picked.Add("[" + logs[i].level + "] " + logs[i].message);
                    }
                    picked.Reverse();
                    WriteData(request.id, request.action, true, "logs", string.Join("\n", picked.ToArray()));
                    break;
                }

                case "save":
                    SaveAll();
                    WriteData(request.id, request.action, true, "Saved.", "");
                    break;

                case "close":
                    SaveAll();
                    WriteData(request.id, request.action, true, "Saved; normal exit requested.", "");
                    EditorApplication.delayCall += () =>
                    {
                        if (EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling) return;
                        for (int i = 0; i < EditorSceneManager.sceneCount; i++)
                            if (EditorSceneManager.GetSceneAt(i).isDirty) return;
                        AssetDatabase.SaveAssets();
                        EditorApplication.Exit(0);
                    };
                    break;

                case "play":
                    if (!EditorApplication.isPlaying) EditorApplication.isPlaying = true;
                    Write(request.id, request.action, true, "play requested", null, 0);
                    break;

                case "stop":
                    if (EditorApplication.isPlaying) EditorApplication.isPlaying = false;
                    Write(request.id, request.action, true, "stop requested", null, 0);
                    break;

                case "pause":
                    EditorApplication.isPaused = !EditorApplication.isPaused;
                    Write(request.id, request.action, true, "paused=" + EditorApplication.isPaused, null, 0);
                    break;

                case "menu":
                {
                    string menuPath = string.IsNullOrEmpty(a.path) ? request.arg : a.path;
                    if (string.IsNullOrEmpty(menuPath)) { Write(request.id, request.action, false, "args.path 必填", null, 0); break; }
                    bool ok = EditorApplication.ExecuteMenuItem(menuPath);
                    Write(request.id, request.action, ok, ok ? "executed: " + menuPath : "菜单不存在或被禁用: " + menuPath, null, 0);
                    break;
                }

                case "hierarchy":
                {
                    string file = DumpHierarchy();
                    Write(request.id, request.action, true, "hierarchy dumped", file, LastDumpCount);
                    break;
                }

                case "console":
                {
                    string file = DumpConsole(a.level, a.limit <= 0 ? 200 : a.limit);
                    Write(request.id, request.action, true, "console dumped", file, LastDumpCount);
                    if (a.clear) logs.Clear();
                    break;
                }

                case "shot":
                {
                    if (!EditorApplication.isPlaying) { Write(request.id, request.action, false, "不在播放模式", null, 0); break; }
                    string path = string.IsNullOrEmpty(a.path)
                        ? Path.GetFullPath(Path.Combine(Application.dataPath, "../Logs/shot.png")) : a.path;
                    string dir = Path.GetDirectoryName(path);
                    if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                    ScreenCapture.CaptureScreenshot(path);
                    Write(request.id, request.action, true, "shot -> " + path, path, 0);
                    break;
                }

                case "scene":
                {
                    if (a.mode == "save")
                    {
                        if (EditorApplication.isPlaying) { Write(request.id, request.action, false, "播放模式下不能存场景", null, 0); break; }
                        bool saved = string.IsNullOrEmpty(a.path)
                            ? EditorSceneManager.SaveOpenScenes()
                            : EditorSceneManager.SaveScene(SceneManager.GetActiveScene(), a.path);
                        Write(request.id, request.action, saved, saved ? "scene saved" : "scene save failed", a.path, 0);
                        break;
                    }
                    if (a.mode == "load" || a.mode == "additive")
                    {
                        if (EditorApplication.isPlaying) { Write(request.id, request.action, false, "播放模式下不能加载场景", null, 0); break; }
                        if (string.IsNullOrEmpty(a.path) || !File.Exists(Path.GetFullPath(a.path))) { Write(request.id, request.action, false, "场景文件不存在: " + a.path, null, 0); break; }
                        var mode = a.mode == "additive" ? OpenSceneMode.Additive : OpenSceneMode.Single;
                        EditorSceneManager.OpenScene(a.path, mode);
                        Write(request.id, request.action, true, "scene loaded: " + a.path, a.path, 0);
                        break;
                    }
                    if (a.mode == "new")
                    {
                        var s = EditorSceneManager.NewScene(NewSceneSetup.DefaultGameObjects, NewSceneMode.Single);
                        string path = a.path ?? "Assets/Scenes/New.unity";
                        bool saved = EditorSceneManager.SaveScene(s, path);
                        Write(request.id, request.action, saved, saved ? "scene created: " + path : "scene create failed", path, 0);
                        break;
                    }
                    Write(request.id, request.action, false, "args.mode 必须是 load/additive/save/new", null, 0);
                    break;
                }

                case "launch":
                {
                    // 由编辑器（在 DSH 沙箱之外）拉起浏览器等长驻进程。
                    // 为什么要绕这一道：DSH 的 pwsh 跑在作业对象里，子进程会被连带杀掉，
                    // Edge 的多进程架构直接起不来（crashpad OpenProcess 拒绝访问）。
                    if (string.IsNullOrEmpty(a.path) || !File.Exists(a.path))
                    {
                        Write(request.id, request.action, false, "可执行文件不存在: " + a.path, null, 0);
                        break;
                    }
                    var psi = new System.Diagnostics.ProcessStartInfo
                    {
                        FileName = a.path,
                        Arguments = a.cmd ?? "",
                        UseShellExecute = false,
                        CreateNoWindow = true,
                        WorkingDirectory = Path.GetDirectoryName(a.path),
                    };
                    var proc = System.Diagnostics.Process.Start(psi);
                    Write(request.id, request.action, true,
                        "launched pid=" + (proc != null ? proc.Id.ToString() : "?"), null, 0);
                    break;
                }

                case "http":
                {
                    // 由编辑器（沙箱外）取网络资源并落盘。DSH 的 pwsh 出不去（代理 403），
                    // 编辑器自己的 UnityWebRequest 走系统代理，能不能通要实测。
                    if (string.IsNullOrEmpty(a.url)) { Write(request.id, request.action, false, "args.url 必填", null, 0); break; }
                    string outPath = string.IsNullOrEmpty(a.path)
                        ? Path.GetFullPath(Path.Combine(Application.dataPath, "../Logs/http-out.bin")) : a.path;
                    try
                    {
                        var udir = Path.GetDirectoryName(outPath);
                        if (!string.IsNullOrEmpty(udir)) Directory.CreateDirectory(udir);
                        using (var req = UnityEngine.Networking.UnityWebRequest.Get(a.url))
                        {
                            req.timeout = Math.Max(5, a.limit > 0 ? a.limit : 30);
                            req.downloadHandler = new UnityEngine.Networking.DownloadHandlerFile(outPath);
                            var op = req.SendWebRequest();
                            var deadline = DateTime.UtcNow.AddSeconds(req.timeout + 5);
                            while (!op.isDone && DateTime.UtcNow < deadline) System.Threading.Thread.Sleep(20);
                            if (!op.isDone) { Write(request.id, request.action, false, "超时: " + a.url, null, 0); break; }
                            bool ok = req.result == UnityEngine.Networking.UnityWebRequest.Result.Success;
                            long size = File.Exists(outPath) ? new FileInfo(outPath).Length : 0;
                            Write(request.id, request.action, ok,
                                (ok ? "http " + req.responseCode : "http FAIL " + req.responseCode + " " + req.error) + " bytes=" + size,
                                outPath, (int)size);
                        }
                    }
                    catch (Exception e) { Write(request.id, request.action, false, "http 异常: " + e.Message, null, 0); }
                    break;
                }

                case "compile":
                    AssetDatabase.Refresh(ImportAssetOptions.ForceUpdate);
                    Write(request.id, request.action, true, "refresh requested", null, 0);
                    break;

                case "dirty":
                {
                    var d = DirtyPaths();
                    Write(request.id, request.action, true, d.Count == 0 ? "clean" : string.Join(" | ", d), null, d.Count);
                    break;
                }

                case "savedirty":
                {
                    AssetDatabase.SaveAssets();
                    var left = new List<string>();
                    n = 0;
                    foreach (var path in DirtyPaths())
                    {
                        try
                        {
                            var obj = AssetDatabase.LoadAssetAtPath<UnityEngine.Object>(path);
                            if (obj != null) { AssetDatabase.SaveAssetIfDirty(obj); n++; }
                        }
                        catch (Exception e) { left.Add("FAIL " + path + " :: " + e.Message); continue; }
                        if (DirtyPaths().Contains(path)) left.Add("STILL " + path);
                    }
                    Write(request.id, request.action, true,
                        "attempted=" + n + " " + (left.Count == 0 ? "allClean" : string.Join(" | ", left)), null, left.Count);
                    break;
                }

                case "reimport":
                {
                    var before = DirtyPaths();
                    foreach (string p in before) AssetDatabase.ImportAsset(p, ImportAssetOptions.ForceUpdate);
                    AssetDatabase.Refresh(ImportAssetOptions.ForceUpdate);
                    var after = DirtyPaths();
                    Write(request.id, request.action, true,
                        "reimported=" + before.Count + " left=" + after.Count + (after.Count == 0 ? " allClean" : " | " + string.Join(" | ", after)),
                        null, after.Count);
                    break;
                }

                case "cleardirty":
                {
                    var cleared = DirtyPaths();
                    foreach (string p in cleared)
                    {
                        var obj = AssetDatabase.LoadAssetAtPath<UnityEngine.Object>(p);
                        if (obj != null) EditorUtility.ClearDirty(obj);
                    }
                    Write(request.id, request.action, true,
                        cleared.Count == 0 ? "nothing dirty" : "cleared=" + cleared.Count + " | " + string.Join(" | ", cleared), null, cleared.Count);
                    break;
                }

                case "click":
                {
                    // 不硬编码任何 GameObject 名：args.path 给了就按名字找，
                    // 没给就点场景里第一个可交互 Button。
                    var btns = UnityEngine.Object.FindObjectsOfType<UnityEngine.UI.Button>(true);
                    UnityEngine.UI.Button hit = null;
                    string want = a.path ?? "";
                    for (int i = 0; i < btns.Length; i++)
                    {
                        if (btns[i] == null) continue;
                        if (string.IsNullOrEmpty(want) || btns[i].gameObject.name == want) { hit = btns[i]; break; }
                    }
                    if (hit == null)
                    {
                        Write(request.id, request.action, false,
                            string.IsNullOrEmpty(want) ? "no button found" : "找不到按钮: " + want, null, 0);
                        break;
                    }
                    hit.onClick.Invoke();
                    Write(request.id, request.action, true, "invoked " + hit.gameObject.name, null, 0);
                    break;
                }

                case "errors":
                {
                    var errs = new List<string>();
                    for (int i = logs.Count - 1; i >= 0 && errs.Count < 20; i--)
                        if (logs[i].level == "error" || logs[i].level == "exception" || logs[i].level == "assert")
                            errs.Add("[" + logs[i].time + "] " + logs[i].message);
                    Write(request.id, request.action, true, errs.Count == 0 ? "no errors" : string.Join(" | ", errs), null, errs.Count);
                    break;
                }

                // press: 按 GameObject 名字找一个 Button 并触发 onClick（等价于"玩家点了它"）
                case "press":
                {
                    string want = string.IsNullOrEmpty(a.path) ? "" : a.path;
                    var btns = UnityEngine.Object.FindObjectsOfType<UnityEngine.UI.Button>(true);
                    UnityEngine.UI.Button hit = null;
                    for (int i = 0; i < btns.Length; i++)
                        if (btns[i] != null && btns[i].gameObject.name == want) { hit = btns[i]; break; }
                    if (hit == null) { Write(request.id, request.action, false, "找不到按钮: " + want, null, 0); break; }
                    hit.onClick.Invoke();
                    Write(request.id, request.action, true, "invoked " + hit.gameObject.name, null, 0);
                    break;
                }

                // probe: 分发到已注册的探针（见 UnityBridgeProbe.cs）。
                // 不带 --cmd 时列出所有探针，方便发现可用能力。
                case "probe":
                {
                    var map = Probes();
                    string want = !string.IsNullOrEmpty(a.cmd) ? a.cmd
                        : (!string.IsNullOrEmpty(a.path) ? a.path : request.arg);
                    if (string.IsNullOrEmpty(want))
                    {
                        Write(request.id, request.action, true,
                            "probes: " + string.Join(", ", new List<string>(map.Keys).ToArray()), null, map.Count);
                        break;
                    }
                    IUnityBridgeProbe probe;
                    if (!map.TryGetValue(want, out probe))
                    {
                        Write(request.id, request.action, false, "unknown probe: " + want, null, 0);
                        break;
                    }
                    string outp;
                    try { outp = probe.Run(a.path, a.limit); }
                    catch (Exception e) { Write(request.id, request.action, false, "probe failed: " + e.Message, null, 0); break; }
                    WriteData(request.id, request.action, true, want,
                        "{\"probe\":" + J(want) + ",\"result\":" + J(outp) + "}");
                    break;
                }

                default:
                    Write(request.id, request.action, false, "unknown action: " + request.action, null, 0);
                    break;
            }
        }

        // ---------- 探针注册 ----------
        // 反射扫描所有程序集里实现 IUnityBridgeProbe 的类，首次调用时建表。
        // 内置的三个（near/models/state）在 UnityBridgeProbe.cs 里；用户自己的探针
        // 放任意 Editor 目录下即可，不需要改桥的源码。
        static Dictionary<string, IUnityBridgeProbe> probes;

        static Dictionary<string, IUnityBridgeProbe> Probes()
        {
            if (probes != null) return probes;
            probes = new Dictionary<string, IUnityBridgeProbe>();
            foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
            {
                Type[] types;
                try { types = asm.GetTypes(); } catch { continue; }
                foreach (var t in types)
                {
                    try
                    {
                        if (t == null || t.IsAbstract || t.IsInterface) continue;
                        if (!typeof(IUnityBridgeProbe).IsAssignableFrom(t)) continue;
                        var p = (IUnityBridgeProbe)Activator.CreateInstance(t);
                        if (p != null && !string.IsNullOrEmpty(p.Name)) probes[p.Name] = p;
                    }
                    catch { /* 单个探针构造失败不能拖垮整张表 */ }
                }
            }
            return probes;
        }

        // ---------- 辅助 ----------
        static int LastDumpCount;

        static List<string> DirtyPaths()
        {
            var list = new List<string>();
            foreach (var a in Resources.FindObjectsOfTypeAll<UnityEngine.Object>())
            {
                if (a == null || !EditorUtility.IsPersistent(a)) continue;
                string p = AssetDatabase.GetAssetPath(a);
                if (string.IsNullOrEmpty(p) || !p.StartsWith("Assets/")) continue;
                if (EditorUtility.IsDirty(a)) list.Add(p);
            }
            list.Sort();
            return list;
        }

        static string DumpHierarchy()
        {
            LastDumpCount = 0;
            var scene = SceneManager.GetActiveScene();
            var dump = new HierarchyDump { scene = scene.path };
            var roots = scene.GetRootGameObjects();
            foreach (var go in roots) Collect(go, 0, dump.nodes);
            dump.total = dump.nodes.Count;
            string file = Path.GetFullPath(Path.Combine(Application.dataPath, "../Logs/unity-hierarchy.json"));
            Directory.CreateDirectory(Path.GetDirectoryName(file));
            File.WriteAllText(file, JsonUtility.ToJson(dump, true));
            LastDumpCount = dump.total;
            return file;
        }

        static void Collect(GameObject go, int depth, List<Node> nodes)
        {
            var node = new Node
            {
                name = go.name,
                active = go.activeSelf,
                tag = go.tag,
                layer = go.layer,
                depth = depth,
                path = GetPath(go),
            };
            foreach (var c in go.GetComponents<Component>())
                node.components.Add(c == null ? "null" : c.GetType().Name);
            nodes.Add(node);
            if (depth >= 12) return;
            for (int i = 0; i < go.transform.childCount; i++)
                Collect(go.transform.GetChild(i).gameObject, depth + 1, nodes);
        }

        static string GetPath(GameObject go)
        {
            var sb = new StringBuilder(go.name);
            var t = go.transform.parent;
            while (t != null) { sb.Insert(0, t.name + "/"); t = t.parent; }
            return sb.ToString();
        }

        static string DumpConsole(string level, int limit)
        {
            var picked = new List<LogEntry>();
            for (int i = logs.Count - 1; i >= 0 && picked.Count < limit; i--)
            {
                if (!string.IsNullOrEmpty(level) && logs[i].level != level) continue;
                picked.Add(logs[i]);
            }
            picked.Reverse();
            LastDumpCount = picked.Count;

            string file = Path.GetFullPath(Path.Combine(Application.dataPath, "../Logs/unity-console.log"));
            Directory.CreateDirectory(Path.GetDirectoryName(file));
            var sb = new StringBuilder();
            foreach (var e in picked)
            {
                sb.Append('[').Append(e.time).Append("] [").Append(e.level).Append("] ").Append(e.message).Append('\n');
                if (!string.IsNullOrEmpty(e.stack)) sb.Append("    ").Append(e.stack.Replace("\n", "\n    ")).Append('\n');
            }
            File.WriteAllText(file, sb.ToString());
            return file;
        }

        // ---------- 原 ProjectBridge 的辅助 ----------
        static string B(bool v) { return v ? "true" : "false"; }

        static string J(string s)
        {
            if (s == null) return "null";
            var sb = new StringBuilder("\"");
            foreach (var c in s)
            {
                if (c == '"' || c == '\\') sb.Append('\\').Append(c);
                else if (c == '\n') sb.Append("\\n");
                else if (c == '\r') sb.Append("\\r");
                else if (c == '\t') sb.Append("\\t");
                else sb.Append(c);
            }
            return sb.Append('"').ToString();
        }

        static void SaveAll()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) throw new Exception("Stop Play mode before saving or closing.");
            for (int i = 0; i < EditorSceneManager.sceneCount; i++)
            {
                var scene = EditorSceneManager.GetSceneAt(i);
                if (scene.isLoaded && string.IsNullOrEmpty(scene.path)) throw new Exception("Unnamed scene: save it to an explicit path in the editor first.");
            }
            if (PrefabStageUtility.GetCurrentPrefabStage() != null) throw new Exception("Exit Prefab Mode before saving or closing.");
            if (!EditorSceneManager.SaveOpenScenes()) throw new Exception("Saving scenes failed; editor remains open.");
            AssetDatabase.SaveAssets();
            foreach (var asset in Resources.FindObjectsOfTypeAll<UnityEngine.Object>())
                if (asset != null && EditorUtility.IsPersistent(asset) && EditorUtility.IsDirty(asset) && AssetDatabase.GetAssetPath(asset).StartsWith("Assets/", StringComparison.Ordinal))
                    throw new Exception("An asset remains dirty: " + AssetDatabase.GetAssetPath(asset) + " (" + asset.name + "); editor remains open.");
            for (int i = 0; i < EditorSceneManager.sceneCount; i++)
                if (EditorSceneManager.GetSceneAt(i).isDirty) throw new Exception("A scene remains dirty; editor remains open.");
        }

        // 反射执行静态无参方法（exec 用）。找不到就抛，错误原样带回客户端。
        static void InvokeStatic(string path)
        {
            if (string.IsNullOrEmpty(path)) throw new Exception("exec 需要 arg（Type.Method）");
            int dot = path.LastIndexOf('.');
            if (dot <= 0) throw new Exception("exec 的 arg 要写成 Type.Method");
            string typeName = path.Substring(0, dot);
            string methodName = path.Substring(dot + 1);

            Type found = null;
            foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                try { found = assembly.GetType(typeName, false); } catch { found = null; }
                if (found == null)
                {
                    Type[] types;
                    try { types = assembly.GetTypes(); } catch { types = new Type[0]; }
                    foreach (var t in types) { if (t.Name == typeName) { found = t; break; } }
                }
                if (found != null) break;
            }
            if (found == null) throw new Exception("找不到类型: " + typeName);
            var method = found.GetMethod(methodName, BindingFlags.Public | BindingFlags.Static | BindingFlags.FlattenHierarchy);
            if (method == null) throw new Exception("找不到静态方法: " + path);
            if (method.GetParameters().Length != 0) throw new Exception("只支持无参静态方法: " + path);
            try { method.Invoke(null, null); }
            catch (TargetInvocationException inner) { throw new Exception(inner.InnerException != null ? inner.InnerException.Message : inner.Message); }
        }

        static void Write(string id, string action, bool ok, string message, string file, int count)
        {
            Emit(new Reply
            {
                id = id,
                action = action ?? "",
                ok = ok,
                success = ok,
                message = message ?? "",
                file = file ?? "",
                count = count,
            });
        }

        // native 动作用这个：回包带结构化 data（JSON 字符串）
        static void WriteData(string id, string action, bool ok, string message, string data)
        {
            Emit(new Reply
            {
                id = id,
                action = action ?? "",
                ok = ok,
                success = ok,
                message = message ?? "",
                data = data ?? "",
            });
        }

        static void Emit(Reply reply)
        {
            reply.pid = System.Diagnostics.Process.GetCurrentProcess().Id;
            reply.version = Application.unityVersion;
            reply.scene = SceneManager.GetActiveScene().path;
            reply.isPlaying = EditorApplication.isPlaying;
            reply.isCompiling = EditorApplication.isCompiling;
            reply.isPaused = EditorApplication.isPaused;
            string target = Path.Combine(Root, reply.id + ".response.json");
            try
            {
                Directory.CreateDirectory(Root);
                File.WriteAllText(target + ".tmp", JsonUtility.ToJson(reply));
                File.Move(target + ".tmp", target);
            }
            catch { }
        }
    }
}
