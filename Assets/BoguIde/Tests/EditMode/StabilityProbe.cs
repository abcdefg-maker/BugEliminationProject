/*
 * @Author: your name
 * @Description: 持续运行真实会话，测量批处理编辑器或隔离 Mono 进程的耗时和内存
 * @Date: 2026-12-15 12:02:00
 */
#if UNITY_EDITOR || BOGU_SOAK
using System;
using System.Diagnostics;
using System.Linq;
using Bogu.Ide.CLanguage;
using Bogu.Ide.Core;
#if UNITY_EDITOR
using UnityEditor;
using UnityEngine;
using UnityEngine.Profiling;
using Debug = UnityEngine.Debug;
#endif

namespace Bogu.Ide.Tests.Editor
{
    // 只在手动指定 -executeMethod 时启动，不增加日常测试耗时。
    public static class StabilityProbe
    {
        private static readonly Stopwatch Elapsed = new Stopwatch();
        private static IdeSession session;
        private static int cycles, reports, reopens;
        private static long peakBytes;
        private static double nextSample, longestCycle;

        private static bool done, quick;

#if BOGU_SOAK
        // 离线测试仅链接已冻结的纯运行时程序集和编译器库，不需要 Unity 进程。
        public static int Main(string[] args)
        {
            bool smoke = args.Length == 1 && args[0] == "smoke";
            bool profile = args.Length == 1 && args[0] == "profile";
            quick = smoke || profile;
            using (session = new IdeSession(DemoProject.Create(), new CLanguageBackend(), new MemoryDraftStore()))
            {
                Log($"IDE Mono probe started at {DateTime.Now:O} pid={Process.GetCurrentProcess().Id} smoke={smoke} profile={profile}");
                Elapsed.Restart();
                while (!done)
                {
                    Advance();
                    if (smoke && cycles == 22) break;
                    // 预热一百轮，之后每五百轮执行一次完整回收，避免统计未回收的短命对象。
                    if (profile && cycles >= 100 && (cycles - 100) % 500 == 0)
                    {
                        GC.Collect();
                        GC.WaitForPendingFinalizers();
                        GC.Collect();
                        long live = GC.GetTotalMemory(true);
                        Log($"IDE live sample cycles={cycles} reopens={reopens} managedBytes={live} residentBytes={Bytes()}");
                        if (cycles == 5100) break;
                    }
                    if (!quick) System.Threading.Thread.Sleep(100);
                }
                Log($"IDE Mono probe completed at {DateTime.Now:O} cycles={cycles} reopens={reopens}");
            }
            return 0;
        }

        private static void Log(string message) => Console.WriteLine(message);
        private static long Bytes()
        {
            using (var process = Process.GetCurrentProcess()) return process.WorkingSet64;
        }
#else
        private static void Log(string message) => Debug.Log(message);
        private static long Bytes() => Profiler.GetTotalAllocatedMemoryLong();

        public static void Run()
        {
            if (!Application.isBatchMode || session != null)
                throw new InvalidOperationException("Use an isolated batch editor for the stability probe.");
            session = new IdeSession(DemoProject.Create(), new CLanguageBackend(), new MemoryDraftStore());
            cycles = reports = reopens = 0;
            peakBytes = 0;
            nextSample = longestCycle = 0;
            Elapsed.Restart();
            done = quick = false;
            EditorApplication.update += Advance;
            Log("IDE stability probe started. Duration is 1800 seconds.");
        }
#endif

        // 以真实时间间隔执行，避免为了累积时长而持续占据主线程。
        private static void Advance()
        {
            double seconds = Elapsed.Elapsed.TotalSeconds;
            if (done || !quick && seconds < nextSample) return;
            try
            {
                // 多次运行后重建一次会话，交替覆盖热编译与重新加载。
                if (cycles > 0 && cycles % 20 == 0)
                {
                    if (!session.Close()) throw new InvalidOperationException("Close failed.");
                    session.Reopen();
                    if (session.IsClosed || session.ConsoleText.Length != 0)
                        throw new InvalidOperationException("Reopen retained console state.");
                    ++reopens;
                }
                int count = 3 + cycles % 16;
                session.BatchSize = count;
                session.Run();
                if ((cycles & 1) == 0)
                {
                    session.Minimize();
                    session.Advance(.5);
                    if (session.MarkedCount != 0)
                        throw new InvalidOperationException("A minimized run produced side effects.");
                    session.Restore();
                }
                for (int frame = 0; frame < 512 && session.IsRunning; ++frame) session.Advance(.05);
                if (session.IsRunning || session.Diagnostics.Any(d => !d.Warning) ||
                    !session.Marks.SequenceEqual(Enumerable.Range(1, count - 2)))
                    throw new InvalidOperationException("Unexpected C execution result at cycle " + cycles);
                ++cycles;
                longestCycle = Math.Max(longestCycle, 1000 * (Elapsed.Elapsed.TotalSeconds - seconds));
                nextSample = Elapsed.Elapsed.TotalSeconds + .5;
                long bytes = Bytes();
                peakBytes = Math.Max(peakBytes, bytes);
#if BOGU_SOAK
                if (bytes > 512L * 1024 * 1024)
                    throw new InsufficientMemoryException("Process memory exceeded the stability probe limit.");
#endif
                if (GC.GetTotalMemory(false) > 192L * 1024 * 1024)
                    throw new InsufficientMemoryException("Managed memory exceeded the stability probe limit.");
                if (seconds >= 60 * reports)
                {
                    Log($"IDE stability sample seconds={seconds:F1} cycles={cycles} reopens={reopens} " +
                        $"maxCycleMs={longestCycle:F2} peakBytes={peakBytes} allocatedBytes={bytes} " +
                        $"managedBytes={GC.GetTotalMemory(false)}");
                    ++reports;
                }
                if (seconds >= 1800)
                {
                    if (cycles < 1800) throw new TimeoutException("Too few completed stability cycles.");
                    Log($"IDE stability passed seconds={seconds:F1} cycles={cycles} reopens={reopens}");
                    done = true;
#if UNITY_EDITOR
                    Finish(0);
#endif
                }
            }
            catch (Exception error)
            {
                Log("IDE stability failure: " + error);
#if BOGU_SOAK
                throw;
#else
                Finish(1);
#endif
            }
        }

        #if UNITY_EDITOR
        private static void Finish(int code)
        {
            EditorApplication.update -= Advance;
            Elapsed.Stop();
            session.Dispose();
            session = null;
            EditorApplication.Exit(code);
        }
        #endif
    }
}
#endif
