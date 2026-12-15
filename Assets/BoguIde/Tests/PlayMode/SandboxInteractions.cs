/*
 * @Author: your name
 * @Description: 加载已保存的独立 IDE 场景，通过屏幕射线、指针事件及键盘输入验证可见工作区
 * @Date: 2026-12-15 12:09:00
 */
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Bogu.Ide.Core;
using Bogu.Ide.Entry;
using Bogu.Ide.UnityUI;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.Profiling;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
#if UNITY_EDITOR
using UnityEditor.SceneManagement;
#endif

namespace Bogu.Ide.Tests.Play
{
    public sealed class SandboxInteractions
    {
        private const string Path = "Assets/BoguIde/Scenes/IdeSandbox.unity";
        private const string Main = "src/main.c";
        private IdeHost host;
        private IdeView view;
        private EventSystem events;
        private Scene scene;
        private ArchiveSubmission ownedGateway;
        private readonly List<RaycastResult> hits = new List<RaycastResult>();
        private IdeSession Session => host.Session;
        private ArchiveStage Archive => (ArchiveStage)view.stage;

        // 批处理走场景原本的 Start。交互式测试也只使用内存草稿，避免读取玩家的独立存档。
        private void Loaded(Scene loaded, LoadSceneMode mode)
        {
            if (loaded.path != Path) return;
            scene = loaded;
            host = scene.GetRootGameObjects().SelectMany(g => g.GetComponentsInChildren<IdeHost>(true)).Single();
            events = scene.GetRootGameObjects().SelectMany(g => g.GetComponentsInChildren<EventSystem>(true)).Single();
            if (Application.isBatchMode) return;
            var store = new MemoryDraftStore();
            var project = DemoProject.Create();
            ownedGateway = new ArchiveSubmission(project, IdeHost.CreateRunner(), store, true);
            host.Open(project, store, ownedGateway);
        }

        [UnitySetUp]
        public IEnumerator LoadSandbox()
        {
            SceneManager.sceneLoaded += Loaded;
            var settings = new LoadSceneParameters(LoadSceneMode.Additive);
#if UNITY_EDITOR
            yield return EditorSceneManager.LoadSceneAsyncInPlayMode(Path, settings);
#else
            yield return SceneManager.LoadSceneAsync(Path, settings);
#endif
            SceneManager.sceneLoaded -= Loaded;
            yield return null;
            Assert.IsNotNull(host, "The saved IDE scene must contain exactly one host.");
            Assert.IsNotNull(Session);
            Assert.AreSame(events, EventSystem.current);
            Assert.IsTrue(events.isActiveAndEnabled);
            view = host.GetComponent<IdeView>();
            Assert.IsTrue(view.window.gameObject.activeInHierarchy);
            Assert.IsTrue(view.stage is ArchiveStage);
            StringAssert.Contains("main.c", Visible(view.mainPath));
            StringAssert.Contains("load_batch", Visible(view.source));
        }

        [UnityTearDown]
        public IEnumerator UnloadSandbox()
        {
            SceneManager.sceneLoaded -= Loaded;
            if (scene.IsValid() && scene.isLoaded) yield return SceneManager.UnloadSceneAsync(scene);
            ownedGateway?.Dispose();
            ownedGateway = null;
            hits.Clear();
        }

        private static string Visible(IdePanel panel) =>
            string.Join("\n", panel.rows.Where(row => row.gameObject.activeInHierarchy)
                .Select(row => string.Concat(row.runs.Select(run => run.text))));

        private void ClickLabel(IdePanel panel, string text)
        {
            string context = Visible(panel);
            foreach (var line in panel.rows.Where(row => row.gameObject.activeInHierarchy))
            {
                foreach (var run in line.runs)
                {
                    if (run.text == null || !run.text.Contains(text)) continue;
                    var anchor = line.rectTransform.anchoredPosition;
                    Click(panel.X + anchor.x + run.x + 3, panel.Y - anchor.y + run.y);
                    return;
                }
            }
            Assert.Fail($"Missing label {text}\n{context}");
        }

        private Vector2 ScreenPoint(float x, float y)
        {
            var panel = view.window.gameObject.activeSelf ? view.window : view.desktop;
            return RectTransformUtility.WorldToScreenPoint(null, panel.TransformPoint(new Vector3(x - 480, 270 - y, 0)));
        }

        // 射线首命中必须落在 IDE 的有效事件链上，不能直接调用按钮回调绕过遮挡。
        private PointerEventData Pointer(float x, float y, int count = 1,
            PointerEventData.InputButton button = PointerEventData.InputButton.Left)
        {
            Canvas.ForceUpdateCanvases();
            var point = ScreenPoint(x, y);
            var data = new PointerEventData(events)
            {
                position = point, pressPosition = point, button = button, clickCount = count,
                clickTime = Time.unscaledTime, eligibleForClick = true
            };
            hits.Clear();
            events.RaycastAll(data, hits);
            Assert.IsNotEmpty(hits, $"No raycast hit at ({x},{y}) on {Screen.width}x{Screen.height}.");
            data.pointerPressRaycast = data.pointerCurrentRaycast = hits[0];
            Assert.AreEqual(host.gameObject, ExecuteEvents.GetEventHandler<IPointerClickHandler>(hits[0].gameObject),
                $"Blocked by {hits[0].gameObject.name} at ({x},{y}).");
            return data;
        }

        private void Click(float x, float y, int count = 1,
            PointerEventData.InputButton button = PointerEventData.InputButton.Left)
        {
            var data = Pointer(x, y, count, button);
            var hit = data.pointerPressRaycast.gameObject;
            data.pointerPress = ExecuteEvents.ExecuteHierarchy(hit, data, ExecuteEvents.pointerDownHandler);
            Assert.AreEqual(host.gameObject, data.pointerPress);
            ExecuteEvents.Execute(data.pointerPress, data, ExecuteEvents.pointerUpHandler);
            Assert.IsTrue(ExecuteEvents.Execute(data.pointerPress, data, ExecuteEvents.pointerClickHandler));
        }

        private void Drag(int x, int y, int endX, int endY)
        {
            var data = Pointer(x, y);
            var hit = data.pointerPressRaycast.gameObject;
            data.pointerPress = ExecuteEvents.ExecuteHierarchy(hit, data, ExecuteEvents.pointerDownHandler);
            data.pointerDrag = ExecuteEvents.GetEventHandler<IDragHandler>(hit);
            data.position = ScreenPoint(endX, endY);
            data.delta = data.position - data.pressPosition;
            data.dragging = true;
            Assert.IsTrue(ExecuteEvents.Execute(data.pointerDrag, data, ExecuteEvents.beginDragHandler));
            Assert.IsTrue(ExecuteEvents.Execute(data.pointerDrag, data, ExecuteEvents.dragHandler));
            ExecuteEvents.Execute(data.pointerPress, data, ExecuteEvents.pointerUpHandler);
            Assert.IsTrue(ExecuteEvents.Execute(data.pointerDrag, data, ExecuteEvents.endDragHandler));
        }

        // 键盘走视图的 KeyDown 入口，不使用系统剪贴板。
        private void Key(KeyCode key, EventModifiers modifiers = EventModifiers.None, char text = '\0')
        {
            var e = new Event { type = EventType.KeyDown, keyCode = key, modifiers = modifiers, character = text };
            Assert.IsTrue(view.HandleKey(e), "Unhandled key " + key);
        }

        private void Type(string text)
        {
            foreach (char c in text) Key(KeyCode.None, text: c);
        }

        private IEnumerator Until(Func<bool> condition)
        {
            double deadline = Time.realtimeSinceStartupAsDouble + 15;
            while (!condition() && Time.realtimeSinceStartupAsDouble < deadline) yield return null;
            Assert.IsTrue(condition(), Session.Status + "\n" + Session.Message + "\n" + Session.ConsoleText);
            yield return null;
        }

        private void AssertMarks(params int[] expected)
        {
            CollectionAssert.AreEqual(expected, Session.Marks);
            var visible = Enumerable.Range(0, Archive.seals.Count).Where(i => Archive.seals[i].gameObject.activeInHierarchy);
            CollectionAssert.AreEqual(expected, visible);
            Assert.AreEqual(Archive.actors.localScale.x, Archive.actors.localScale.y, .0001f);
        }

        [UnityTest]
        public IEnumerator T01_RunFromReadmeThenRepairBothLoopBoundsAndRerun()
        {
            Click(560, 53);
            StringAssert.Contains("README.md", Visible(view.mainPath));
            Click(775, 53);
            Assert.IsTrue(Session.IsRunning, Session.ConsoleText);
            yield return Until(() => !Session.IsRunning);
            AssertMarks(1, 2, 3);
            Click(280, 53);
            Click(721, 53);
            Assert.IsTrue(Session.Editing);
            Click(470, 234, 2);
            Assert.AreEqual(1, view.SelectionLength);
            Type("0");
            StringAssert.Contains("int i = 0;", Session.Text(Main));
            Click(521, 234);
            Assert.IsTrue(view.overlay.gameObject.activeInHierarchy);
            Key(KeyCode.DownArrow);
            Key(KeyCode.Return);
            StringAssert.Contains("i <= count - 1", Session.Text(Main));
            Assert.IsTrue(Session.Dirty(Main));
            Click(810, 370);
            yield return Until(() => !Session.IsRunning);
            AssertMarks(0, 1, 2, 3, 4);
            Assert.IsFalse(Session.HasChanges);
            Click(380, 370);
            StringAssert.Contains("exit code 0", Visible(view.terminal));
            Click(810, 370);
            Assert.IsEmpty(Session.ConsoleText);
        }

        [UnityTest]
        public IEnumerator T02_T13_CrossBoundarySelectionAndSecondaryPaneStayReadOnly()
        {
            Click(721, 53);
            string original = Session.Text(Main);
            Drag(459, 234, 486, 234);
            Type("9");
            Key(KeyCode.Delete);
            Assert.AreEqual(original, Session.Text(Main));
            Assert.AreEqual(0, Session.UndoCount(Main));
            Click(793, 18);
            Assert.IsTrue(view.reference.gameObject.activeInHierarchy);
            StringAssert.Contains("main.c", Visible(view.referencePath));
            int readX = view.reference.X + 238;
            Click(readX, 234, 2);
            Type("7");
            Assert.AreEqual(original, Session.Text(Main));
            Click(470, 234, 2);
            Type("0");
            StringAssert.Contains("int i = 0", Visible(view.source));
            StringAssert.Contains("int i = 0", Visible(view.reference));
            Click(303, 191);
            Type("//中文");
            StringAssert.Contains("//中文", Session.Text(Main));
            int changes = Session.UndoCount(Main);
            Click(872, 528);
            Assert.IsTrue(Session.English);
            Assert.AreEqual(changes, Session.UndoCount(Main));
            StringAssert.Contains("//中文", Session.Text(Main));
            StringAssert.Contains("Read only", Visible(view.referencePath));
            Click(view.referenceTabs.X + 48, 53, button: PointerEventData.InputButton.Middle);
            Assert.IsFalse(view.reference.gameObject.activeInHierarchy);
            yield return null;
        }

        [UnityTest]
        public IEnumerator T06_T12_T18_BreakpointSingleStepCloseCancelMinimizeAndReopen()
        {
            Click(244, 255);
            Assert.IsTrue(Session.HasBreakpoint(Main, 8));
            Click(775, 53);
            yield return Until(() => Session.IsPaused);
            AssertMarks();
            Assert.AreEqual(8, Session.ExecutionLine);
            Key(KeyCode.F10);
            yield return Until(() => Session.IsPaused && Session.MarkedCount > 0);
            AssertMarks(1);
            Click(929, 18);
            Assert.IsTrue(view.overlay.gameObject.activeInHierarchy);
            Key(KeyCode.Escape);
            Assert.IsTrue(Session.IsPaused);
            Assert.IsFalse(view.overlay.gameObject.activeInHierarchy);
            Click(846, 18);
            Assert.IsTrue(Session.IsMinimized);
            Assert.IsTrue(view.launcher.gameObject.activeInHierarchy);
            yield return null;
            Click(480, 270);
            Assert.IsTrue(Session.IsPaused);
            AssertMarks(1);
            Click(929, 18);
            Key(KeyCode.DownArrow);
            Key(KeyCode.Return);
            Assert.IsTrue(Session.IsClosed);
            Click(480, 270);
            Assert.IsFalse(Session.IsClosed);
            Assert.IsEmpty(Session.Breakpoints);
            Assert.IsEmpty(Session.Marks);
            Assert.IsEmpty(Session.ConsoleText);
        }

        [UnityTest]
        public IEnumerator T17_DragAllDividersSplitTabsAndRestoreFullscreen()
        {
            int originalWidth = view.source.W;
            int height = view.source.H;
            Click(888, 18);
            Assert.Less(view.window.localScale.x, 1);
            Drag(232, 170, 275, 170);
            Assert.AreEqual(originalWidth - 43, view.source.W);
            Click(275, 170, 2);
            Assert.AreEqual(originalWidth, view.source.W);
            Drag(355, 353, 355, 298);
            Assert.AreEqual(height - 55, view.source.H);
            Click(355, 298, 2);
            Assert.AreEqual(height, view.source.H);
            Drag(560, 53, 812, 176);
            StringAssert.Contains("README.md", Visible(view.referencePath));
            int x = view.reference.X;
            Drag(x, 208, x - 41, 208);
            Assert.AreEqual(x - 41, view.reference.X);
            Click(864, 370);
            Assert.IsTrue(view.terminal.gameObject.activeInHierarchy);
            Assert.IsTrue(view.graphics.gameObject.activeInHierarchy);
            int split = view.terminal.X;
            Drag(split, 440, split + 30, 440);
            Assert.AreEqual(split + 30, view.terminal.X);
            Assert.AreEqual(view.graphics.W + view.terminal.W, originalWidth);
            Assert.AreEqual(Archive.actors.localScale.x, Archive.actors.localScale.y, .0001f);
            Click(630, 370, 2);
            Assert.IsFalse(view.source.gameObject.activeInHierarchy);
            Key(KeyCode.Escape);
            Assert.IsTrue(view.source.gameObject.activeInHierarchy);
            Click(390, 234, 2);
            Assert.IsFalse(view.terminalHeader.gameObject.activeInHierarchy);
            Assert.Greater(view.source.H, height);
            Key(KeyCode.Escape);
            Assert.AreEqual(height, view.source.H);
            Assert.AreEqual(split + 30, view.terminal.X);
            yield return null;
        }

        [UnityTest]
        public IEnumerator QuickOpenFindHistoryAndTogglePanelsUseTheFocusedEditor()
        {
            Key(KeyCode.P, EventModifiers.Control);
            Assert.IsTrue(view.find.gameObject.activeInHierarchy);
            Type("stmp.c");
            Key(KeyCode.Return);
            StringAssert.Contains("stamp.c", Visible(view.mainPath));
            Key(KeyCode.LeftArrow, EventModifiers.Alt);
            StringAssert.Contains("main.c", Visible(view.mainPath));
            Key(KeyCode.F, EventModifiers.Control);
            Type("load_batch");
            Key(KeyCode.Return);
            Key(KeyCode.Escape);
            Key(KeyCode.F12);
            StringAssert.Contains("stamp.c", Visible(view.mainPath));
            Key(KeyCode.B, EventModifiers.Control);
            Assert.IsFalse(view.sidebar.gameObject.activeInHierarchy);
            Key(KeyCode.BackQuote, EventModifiers.Control);
            Assert.IsFalse(view.terminalHeader.gameObject.activeInHierarchy);
            yield return null;
        }

        [UnityTest]
        public IEnumerator T04_ResetRequiresConfirmationExceptForASingleRegion()
        {
            Click(721, 53);
            Click(470, 234, 2);
            Type("0");
            Click(470, 234, button: PointerEventData.InputButton.Right);
            ClickLabel(view.overlay, "重置此区域");
            Assert.IsFalse(Session.Dirty(Main));
            Key(KeyCode.Z, EventModifiers.Control);
            Assert.IsTrue(Session.Dirty(Main));
            Click(280, 53, button: PointerEventData.InputButton.Right);
            ClickLabel(view.overlay, "恢复文件");
            ClickLabel(view.overlay, "取消");
            Assert.IsTrue(Session.Dirty(Main));
            Click(280, 53, button: PointerEventData.InputButton.Right);
            ClickLabel(view.overlay, "恢复文件");
            ClickLabel(view.overlay, "确认");
            Assert.IsFalse(Session.Dirty(Main));
            Key(KeyCode.Z, EventModifiers.Control);
            Assert.IsTrue(Session.Dirty(Main));
            Click(66, 18);
            ClickLabel(view.overlay, "重置项目");
            Assert.IsTrue(Session.Dirty(Main));
            ClickLabel(view.overlay, "确认");
            Assert.IsFalse(Session.HasChanges);
            Assert.AreEqual(0, Session.UndoCount(Main));
            yield return null;
        }

        [UnityTest]
        public IEnumerator T07_CurrentDiagnosticJumpsButIdenticalHistoricalTextDoesNot()
        {
            Click(721, 53);
            Click(470, 234, 2);
            Type("+");
            Key(KeyCode.S, EventModifiers.Control);
            Assert.IsEmpty(Session.Diagnostics);
            Click(775, 53);
            yield return Until(() => !Session.IsRunning);
            var diagnostic = Session.Diagnostics.First(d => !d.Warning);
            Assert.AreEqual(Main, diagnostic.File);
            Assert.Greater(diagnostic.Line, 0);
            string location = Main + ":" + diagnostic.Line;
            StringAssert.Contains(location, Visible(view.terminal));
            Click(424, 53);
            StringAssert.Contains("stamp.h", Visible(view.mainPath));
            ClickLabel(view.terminal, location);
            Assert.AreEqual(Main, view.PrimaryPath);
            Key(KeyCode.Z, EventModifiers.Control);
            Assert.IsEmpty(Session.Diagnostics);
            Click(424, 53);
            ClickLabel(view.terminal, location);
            StringAssert.Contains("stamp.h", Visible(view.mainPath));
        }

        [UnityTest]
        public IEnumerator T09_ScrolledConsoleDoesNotFollowNewRunsUntilCleared()
        {
            Session.EventInterval = 0;
            Click(864, 370);
            for (int i = 0; i < 4; ++i)
            {
                Click(775, 53);
                yield return Until(() => !Session.IsRunning);
            }
            var scroll = Pointer(view.terminal.X + 38, view.terminal.Y + 66);
            scroll.scrollDelta = Vector2.up;
            string latest = Visible(view.terminal);
            Assert.IsTrue(ExecuteEvents.ExecuteHierarchy(scroll.pointerCurrentRaycast.gameObject,
                scroll, ExecuteEvents.scrollHandler));
            string previous = Visible(view.terminal);
            Assert.AreNotEqual(latest, previous);
            Click(775, 53);
            yield return Until(() => !Session.IsRunning);
            Assert.AreEqual(previous, Visible(view.terminal));
            Click(810, 370);
            Assert.IsEmpty(Session.ConsoleText);
            Click(775, 53);
            yield return Until(() => !Session.IsRunning);
            StringAssert.Contains("exit code 0", Visible(view.terminal));
        }

        [UnityTest]
        public IEnumerator T14_T18_SubmitEditedVersionAndRequestCloseWhilePending()
        {
            Click(721, 53);
            Click(470, 234, 2);
            Type("0");
            Click(521, 234);
            Key(KeyCode.DownArrow);
            Key(KeyCode.Return);
            string submitted = Session.Text(Main);
            Click(540, 370);
            Click(810, 370);
            Assert.IsTrue(Session.Submitting);
            Click(929, 18);
            Assert.IsFalse(Session.IsClosed);
            Click(470, 234, 2);
            Type("1");
            yield return Until(() => !Session.Submitting);
            Assert.IsTrue(Session.CanRestorePassed, Session.SubmissionText);
            Assert.AreNotEqual(submitted, Session.Text(Main));
            ClickLabel(view.terminal, "恢复通过版本");
            if (view.overlay.gameObject.activeInHierarchy) ClickLabel(view.overlay, "确认");
            Assert.AreEqual(submitted, Session.Text(Main));
            Assert.IsFalse(Session.CanRestorePassed);
            Click(929, 18);
            Assert.IsTrue(Session.IsClosed);
        }

        [UnityTest, Category("Stress"), Timeout(90000)]
        public IEnumerator A05_SwitchOneThousandTabsAndReopenOneHundredTimes()
        {
            int closed = 0;
            host.Closed += () => ++closed;
            double started = Time.realtimeSinceStartupAsDouble;
            long before = Profiler.GetTotalAllocatedMemoryLong();
            int warm = 0;
            for (int round = 0; round < 100; ++round)
            {
                for (int i = 0; i < 10; ++i)
                {
                    bool header = i % 2 == 0;
                    Click(header ? 424 : 280, 53);
                    StringAssert.Contains(header ? "stamp.h" : "main.c", Visible(view.mainPath));
                }
                Click(929, 18);
                Assert.IsTrue(Session.IsClosed);
                Click(480, 270);
                Assert.IsFalse(Session.IsClosed);
                Assert.AreEqual(round + 1, closed);
                StringAssert.Contains("main.c", Visible(view.mainPath));
                Assert.IsEmpty(Session.Marks);
                yield return null;
                int count = host.GetComponentsInChildren<PixelLine>(true).Length;
                if (round == 5) warm = count;
                if (round > 5) Assert.AreEqual(warm, count, "Pooled row count grew after warmup.");
                Assert.Less(Time.realtimeSinceStartupAsDouble - started, 85);
            }
            TestContext.WriteLine($"1000 tab switches and 100 reopens in {Time.realtimeSinceStartupAsDouble-started:F2} s. " +
                $"Pooled rows {warm}, allocated bytes {before} to {Profiler.GetTotalAllocatedMemoryLong()}.");
        }
    }
}
