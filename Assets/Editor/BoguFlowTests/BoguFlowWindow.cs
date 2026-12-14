/*
 * @Author: your name
 * @Description: Unity 编辑器中一键运行波咕自动通关测试并查看报告
 * @Date: 2026-12-14 16:05:40
 */
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Route = Bogu.EditorTests.BoguFlowRunner.Route;

namespace Bogu.EditorTests
{
    // 表现层，菜单和面板共用同一个任务，关闭窗口仍可再次打开查看进度。
    internal sealed class BoguFlowWindow : EditorWindow
    {
        // 当前编辑器进程只允许一个测试运行。
        static BoguFlowRunner runner;
        // 任务结束后由编辑器主线程解除监听。
        static Task task;
        // 显示等待时长，复制和导入期间也提供可见反馈。
        static double started;
        // 面板中的路线选择独立于“一键通关测试”全选入口。
        [SerializeField] bool endingA = true, endingB = true, retry = true;
        // 报告可以滚动和复制。
        Vector2 scroll;
        // 在域重载后从项目日志目录找回最后一次报告。
        string previousPath, previousReport;
        // 以任务句柄控制按钮状态，防止重复启动。
        static bool Busy => task != null;
        // 所有路径均从当前 Unity 工程解析。
        static string Root => Directory.GetParent(Application.dataPath).FullName;

        // 从菜单直接启动三条路线。
        [MenuItem("Tools/波咕/一键通关测试", false, 20)]
        static void RunAll()
        {
            var window = Open();
            if (Busy) return;
            window.endingA = window.endingB = window.retry = true;
            window.StartSelected();
        }

        // 允许只打开窗口，配置单条路线或查看已有日志。
        [MenuItem("Tools/波咕/通关测试面板", false, 21)]
        static void ShowPanel() => Open();

        // 复用编辑器窗口，测试期间保持停止入口可达。
        static BoguFlowWindow Open()
        {
            var window = GetWindow<BoguFlowWindow>("波咕通关测试");
            window.minSize = new Vector2(410, 390);
            window.Show();
            return window;
        }

        // 仅在窗口打开且没有当前任务时读取上次结果。
        void OnEnable()
        {
            if (runner != null) return;
            string folder = Path.Combine(Root, "Logs", "BoguFlowTests");
            if (!Directory.Exists(folder)) return;
            previousPath = Directory.GetDirectories(folder).Where(p => File.Exists(Path.Combine(p, "Report.txt")))
                .OrderByDescending(Directory.GetLastWriteTimeUtc).FirstOrDefault();
            if (previousPath != null) previousReport = File.ReadAllText(Path.Combine(previousPath, "Report.txt"));
        }

        // 不自动保存场景，也不切换当前编辑器的运行模式。
        static string BlockReason()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling ||
                EditorApplication.isUpdating || BuildPipeline.isBuildingPlayer)
                return "请等编辑器空闲并退出播放模式后再启动。";
            for (int i = 0; i < SceneManager.sceneCount; i++)
                if (SceneManager.GetSceneAt(i).isDirty)
                    return "有未保存的场景。请先保存要测试的内容，再点击开始。";
            if (PrefabStageUtility.GetCurrentPrefabStage()?.scene.isDirty == true)
                return "当前预制体有未保存的更改，请先保存再测试。";
            return "";
        }

        // 冻结选择和工程路径，耗时工作交给后台线程。
        void StartSelected()
        {
            if (Busy || BlockReason().Length != 0) return;
            var selected = new List<Route>();
            if (endingA) selected.Add(Route.EndingA);
            if (endingB) selected.Add(Route.EndingB);
            if (retry) selected.Add(Route.Retry);
            if (selected.Count == 0) return;

            scroll = Vector2.zero;
            started = EditorApplication.timeSinceStartup;
            runner = new BoguFlowRunner(Root, EditorApplication.applicationPath, selected.ToArray());
            AssemblyReloadEvents.beforeAssemblyReload += StopBeforeUnload;
            EditorApplication.quitting += StopBeforeUnload;
            EditorApplication.update += Poll;
            task = Task.Run(runner.Run);
        }

        // 在主线程收尾，窗口被关闭也能在控制台找到报告。
        static void Poll()
        {
            if (!task.IsCompleted) return;
            Unsubscribe();
            string message = "[BoguFlow] " + (runner.Passed ? "Passed" : "Stopped or issues detected") +
                             ". Report folder: " + runner.Output;
            if (runner.Passed) Debug.Log(message);
            else Debug.LogWarning(message);
            if (HasOpenInstances<BoguFlowWindow>()) GetWindow<BoguFlowWindow>().Repaint();
        }

        // 重载前给后台线程一个有界时间退出，避免留下正在运行的测试玩家。
        static void StopBeforeUnload()
        {
            runner.Cancel();
            if (!task.Wait(6000)) Debug.LogWarning("[BoguFlow] Cleanup pending for " + runner.Output);
            Unsubscribe();
        }

        // 只在测试执行期间注册编辑器回调。
        static void Unsubscribe()
        {
            EditorApplication.update -= Poll;
            AssemblyReloadEvents.beforeAssemblyReload -= StopBeforeUnload;
            EditorApplication.quitting -= StopBeforeUnload;
            task = null;
        }

        // 运行时按编辑器的低频刷新节奏更新进度。
        void OnInspectorUpdate()
        {
            if (Busy) Repaint();
        }

        // 展示测试范围、运行状态、结果以及可打开的原始日志位置。
        void OnGUI()
        {
            GUILayout.Space(8);
            GUILayout.Label("波咕清除计划  /  自动通关", EditorStyles.boldLabel);
            EditorGUILayout.HelpBox("读取已保存的工程，在独立副本中构建并启动测试窗口。每条路线使用新进度，原工程和正式存档保持不变。脚本重载会停止测试。", MessageType.Info);
            string blocked = Busy ? "" : BlockReason();
            if (blocked.Length > 0) EditorGUILayout.HelpBox(blocked, MessageType.Warning);
            using (new EditorGUI.DisabledScope(Busy))
            {
                endingA = EditorGUILayout.ToggleLeft(BoguFlowReport.Title(Route.EndingA), endingA);
                endingB = EditorGUILayout.ToggleLeft(BoguFlowReport.Title(Route.EndingB), endingB);
                retry = EditorGUILayout.ToggleLeft(BoguFlowReport.Title(Route.Retry), retry);
            }
            GUILayout.Space(5);
            if (Busy)
            {
                int seconds = (int)(EditorApplication.timeSinceStartup - started);
                GUILayout.Label($"{runner.Status}…    {seconds / 60:D2}:{seconds % 60:D2}", EditorStyles.boldLabel);
                if (GUILayout.Button("停止本次测试", GUILayout.Height(28))) runner.Cancel();
            }
            else
            {
                using (new EditorGUI.DisabledScope(blocked.Length > 0 || !(endingA || endingB || retry)))
                    if (GUILayout.Button("开始所选测试", GUILayout.Height(28))) StartSelected();
            }

            GUILayout.Space(6);
            var folder = runner?.Output ?? previousPath;
            var summary = runner?.Summary ?? previousReport;
            using (new EditorGUILayout.HorizontalScope())
            {
                GUILayout.Label(runner == null ? "上次报告" : "本次报告", EditorStyles.boldLabel);
                GUILayout.FlexibleSpace();
                using (new EditorGUI.DisabledScope(string.IsNullOrEmpty(summary)))
                    if (GUILayout.Button("复制报告")) EditorGUIUtility.systemCopyBuffer = summary;
                using (new EditorGUI.DisabledScope(!Directory.Exists(folder)))
                    if (GUILayout.Button("查看日志"))
                    {
                        string file = Path.Combine(folder, Busy ? "Build.log" : "Report.txt");
                        EditorUtility.RevealInFinder(File.Exists(file) ? file : folder);
                    }
            }
            scroll = EditorGUILayout.BeginScrollView(scroll);
            if (!string.IsNullOrEmpty(summary))
                GUILayout.Label(summary, EditorStyles.wordWrappedLabel);
            else
                GUILayout.Label(Busy ? "构建和测试期间可继续使用编辑器。" : "尚无报告。", EditorStyles.miniLabel);
            EditorGUILayout.EndScrollView();
        }
    }
}
