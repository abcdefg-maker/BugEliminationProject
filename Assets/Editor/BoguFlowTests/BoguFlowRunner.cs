/*
 * @Author: your name
 * @Description: 在独立工程中构建并运行波咕通关测试，管理子进程和测试产物
 * @Date: 2026-12-14 16:03:00
 */
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace Bogu.EditorTests
{
    // 桥接层，每个实例只负责一次测试，后台线程只使用 .NET 接口。
    internal sealed class BoguFlowRunner
    {
        // 路线编号也用于选取对应的测试参数和报告断言。
        internal enum Route { EndingA, EndingB, Retry }

        // 每轮新建标识，分别用于临时目录和测试版存档。
        readonly string id = "Run" + Guid.NewGuid().ToString("N");
        // 固定在主线程捕获的编辑器路径和源工程路径。
        readonly string editor, source;
        // 独立目录内的工程、构建文件和测试产物。
        readonly string scratch, project, bundle;
        // 每轮日志位于原工程的 Logs 目录，结束后保留。
        internal readonly string Output;
        // 测试开始时冻结路线选择。
        readonly Route[] routes;
        // 面板读取当前阶段和可供复制的报告。
        internal volatile string Status = "正在准备测试";
        // 完成各路线后更新报告，读取者始终取得完整字符串。
        internal volatile string Summary = "";
        // 当前测试结果，流程异常、断言失败或运行时错误均会阻止通过。
        internal volatile bool Passed;
        // 用户停止、脚本重载或编辑器退出时通知后台线程。
        volatile bool cancelled;

        // 固定测试运行所需的路径，正式项目仅接收日志。
        internal BoguFlowRunner(string root, string applicationPath, Route[] selected)
        {
            editor = applicationPath;
            source = root;
            routes = selected;
            scratch = Path.Combine(Path.GetTempPath(), "BoguFlow-" + id);
            project = Path.Combine(scratch, "Project");
            Output = Path.Combine(root, "Logs", "BoguFlowTests", DateTime.Now.ToString("yyyyMMdd-HHmmss") + "-" + id.Substring(3, 6));
#if UNITY_EDITOR_OSX
            if (editor.EndsWith(".app", StringComparison.Ordinal))
                editor = Path.Combine(editor, "Contents", "MacOS", "Unity");
            bundle = Path.Combine(scratch, id + ".app");
#elif UNITY_EDITOR_WIN
            bundle = Path.Combine(scratch, id + ".exe");
#else
            bundle = Path.Combine(scratch, id + ".x86_64");
#endif
        }

        // 只中止本次测试启动的进程。
        internal void Cancel() => cancelled = true;

        // 文件复制、构建、各路线之间都可以响应停止请求。
        void CheckStop()
        {
            if (cancelled) throw new OperationCanceledException();
        }

        // 一个构建由多条路线共用，每条路线独立进程、日志和新存档。
        internal void Run()
        {
            var report = new StringBuilder();
            bool owned = false;
            try
            {
                if (routes.Length == 0) throw new InvalidOperationException("No routes selected.");
                Directory.CreateDirectory(Output);
                if (Directory.Exists(scratch)) throw new IOException("Test directory already exists.");
                Directory.CreateDirectory(scratch);
                owned = true;
                Status = "正在复制磁盘上的工程";
                PrepareProject();
                Status = "正在导入副本并构建测试版";
                string log = Path.Combine(Output, "Build.log");
                int code = Execute(editor, "-batchmode -nographics -quit -projectPath " + Quote(project) +
                    " -executeMethod BoguFlowCheck.BuildCheck -qaId " + id + " -bundle " + Quote(bundle), log, 900);
                string build = File.ReadLines(log).LastOrDefault(s => s.StartsWith("[CHECK_BUILD] Succeeded errors=0 "));
                if (code != 0 || build == null)
                    throw new InvalidOperationException("Test build failed (exit " + code + "). See Build.log.");
                report.AppendLine("测试版构建成功    警告 " + BoguFlowReport.Count(build, "warnings"));
                bool ok = true;
                for (int i = 0; i < routes.Length; i++)
                {
                    CheckStop();
                    var route = routes[i];
                    Status = $"第 {i + 1}/{routes.Length} 轮    {BoguFlowReport.Title(route)}";
                    string path = Path.Combine(Output, route + ".log");
                    string args = route == Route.EndingA ? "-flow A -replay yes" :
                        route == Route.EndingB ? "-flow B -bad yes" : "-flow B -death yes";
                    string player = bundle;
#if UNITY_EDITOR_OSX
                    player = Directory.GetFiles(Path.Combine(bundle, "Contents", "MacOS")).Single();
                    args += " -force-metal";
#endif
                    code = Execute(player, args + " -qaId " + id + " -screen-fullscreen 0 -screen-width 1920 -screen-height 1080" +
                        " -noaudio", path, 240);
                    CheckStop();
                    // 已通关的路线也要核对日志和额外行为，失败后继续其余独立路线。
                    ok &= BoguFlowReport.Append(report, route, path, code);
                    Summary = report.ToString();
                }
                Status = ok ? "全部所选检查通过" : "测试结束，有异常";
                Passed = ok;
            }
            catch (OperationCanceledException)
            {
                Status = "测试已停止";
            }
            catch (Exception e)
            {
                Status = "测试中断";
                report.AppendLine(e.ToString());
            }
            finally
            {
                // 只回收本实例新建的临时目录。出现清理问题时保留路径供核对。
                try
                {
                    if (owned && (File.GetAttributes(scratch) & FileAttributes.ReparsePoint) == 0)
                        Directory.Delete(scratch, true);
                }
                catch (Exception e)
                {
                    report.AppendLine("临时目录清理失败 " + scratch + "\n" + e.Message);
                    Passed = false;
                    Status = "测试结束，临时目录未清理";
                }
                Summary = Status + "\n" + report;
                try { File.WriteAllText(Path.Combine(Output, "Report.txt"), Summary, Encoding.UTF8); }
                catch (Exception e)
                {
                    Passed = false;
                    Status = "报告写入失败";
                    Summary += "\n" + e.Message;
                }
            }
        }

        // 仅复制工程输入，避免复制缓存、文件链接或向源工程写入脚本。
        void CopyTree(string from, string to)
        {
            CheckStop();
            if ((File.GetAttributes(from) & FileAttributes.ReparsePoint) != 0)
                throw new IOException("Linked test input is unsupported: " + from);
            Directory.CreateDirectory(to);
            foreach (var entry in Directory.EnumerateFileSystemEntries(from))
            {
                CheckStop();
                string dest = Path.Combine(to, Path.GetFileName(entry));
                var attributes = File.GetAttributes(entry);
                if ((attributes & FileAttributes.ReparsePoint) != 0)
                    throw new IOException("Linked test input is unsupported: " + entry);
                if ((attributes & FileAttributes.Directory) != 0) CopyTree(entry, dest);
                else File.Copy(entry, dest);
            }
        }

        // 在临时工程首次导入前隔离应用标识，模板仅在此处变成可编译代码。
        void PrepareProject()
        {
            foreach (string name in new[] { "Assets", "Packages", "ProjectSettings" })
                CopyTree(Path.Combine(source, name), Path.Combine(project, name));

            string settings = Path.Combine(project, "ProjectSettings", "ProjectSettings.asset");
            string yaml = File.ReadAllText(settings);
            // 锁定唯一的序列化字段，格式不匹配时终止本次测试。
            void Replace(string key, string value)
            {
                var pattern = new Regex("(?m)^(" + key + @":[ \t]*)[^\r\n]*");
                if (pattern.Matches(yaml).Count != 1)
                    throw new InvalidDataException("Expected one player setting: " + key);
                yaml = pattern.Replace(yaml, m => m.Groups[1].Value + value);
            }
            Replace("  companyName", "BoguFlowQA");
            Replace("  productName", id);
            Replace(@"  applicationIdentifier:\r?\n    Standalone", "local.boguflow." + id.ToLowerInvariant());
            File.WriteAllText(settings, yaml, new UTF8Encoding(false));

            var assets = Path.Combine(project, "Assets");
            string template = Path.Combine(assets, "Editor", "BoguFlowTests", "BoguFlowCheck.cs.txt");
            using (var stream = new FileStream(Path.Combine(assets, "BoguFlowCheck.cs"), FileMode.CreateNew))
            using (var writer = new StreamWriter(stream))
            {
                writer.WriteLine("#define BOGU_FLOW_SANDBOX");
                writer.Write(File.ReadAllText(template));
            }
        }

        // 通过参数直接启动进程，支持带空格和中文的路径。
        static string Quote(string value) => "\"" + value.Replace("\"", "\\\"") + "\"";

        // 后台轮询进程，停止或超时均先等子进程退出，再清理本轮文件。
        int Execute(string program, string args, string log, int limitSeconds)
        {
            CheckStop();
            var start = new ProcessStartInfo(program, args + " -logFile " + Quote(log))
            {
                WorkingDirectory = scratch,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            using (var child = Process.Start(start))
            {
                if (child == null) throw new InvalidOperationException("Failed to start " + program);
                var timer = Stopwatch.StartNew();
                while (!child.WaitForExit(150))
                {
                    if (!cancelled && timer.Elapsed.TotalSeconds < limitSeconds) continue;
                    if (!child.HasExited) child.Kill();
                    if (!child.WaitForExit(5000)) throw new TimeoutException("Failed to stop " + program);
                    CheckStop();
                    throw new TimeoutException("Timeout waiting for " + log);
                }
                CheckStop();
                return child.ExitCode;
            }
        }
    }
}
