/*
 * @Author: your name
 * @Description: 加载已保存的独立 IDE 场景，通过屏幕射线、指针事件及键盘输入验证可见工作区
 * @Date: 2026-12-15 12:09:00
 */
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Bogu.Ide.Contracts;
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
    public sealed partial class SandboxInteractions
    {
        private const string Path = "Assets/BoguIde/Scenes/IdeSandbox.unity";
        private const string Main = "src/main.c";
        private IdeHost host;
        private IdeView view;
        private EventSystem events;
        private Scene scene;
        private string preferenceKey;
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
            // 每个测试独立使用随机键。场景 Start 与主动 Open 都必须晚于这里。
            if (preferenceKey == null) preferenceKey = "Bogu.Ide.QA.Text." + Guid.NewGuid().ToString("N");
            host.GetComponent<IdeView>().TextPreferenceKey = preferenceKey;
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
            try
            {
                if (scene.IsValid() && scene.isLoaded) yield return SceneManager.UnloadSceneAsync(scene);
                ownedGateway?.Dispose();
                ownedGateway = null;
            }
            finally
            {
                if (preferenceKey != null && PlayerPrefs.HasKey(preferenceKey))
                {
                    PlayerPrefs.DeleteKey(preferenceKey);
                    PlayerPrefs.Save();
                }
                preferenceKey = null;
                hits.Clear();
            }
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
            ClickLoopToken(clicks: 2);
            Assert.AreEqual(1, view.SelectionLength);
            Assert.AreEqual("1", view.SelectedText);
            Type("0");
            StringAssert.Contains("int i = 0;", Session.Text(Main));
            ClickLoopToken(comparison: true);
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
            yield return null;
            StringAssert.Contains("exit code 0", Visible(view.terminal));
            ClickLabel(view.terminal, "exit code 0");
            Key(KeyCode.A, EventModifiers.Control);
            Assert.AreEqual(Session.ConsoleText, view.SelectedText);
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
            // 新激活的 Graphic 在下一帧才有可射线命中的绘制深度。
            yield return null;
            Assert.IsTrue(view.reference.gameObject.activeInHierarchy);
            StringAssert.Contains("main.c", Visible(view.referencePath));
            int readX = view.reference.X + 238;
            Click(readX, 234, 2);
            Type("7");
            Assert.AreEqual(original, Session.Text(Main));
            ClickLoopToken(clicks: 2);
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
            yield return null;
            Assert.IsTrue(Session.IsPaused);
            AssertMarks(1);
            Click(929, 18);
            Key(KeyCode.DownArrow);
            Key(KeyCode.Return);
            Assert.IsTrue(Session.IsClosed);
            yield return null;
            Click(480, 270);
            Assert.IsFalse(Session.IsClosed);
            Assert.IsEmpty(Session.Breakpoints);
            Assert.IsEmpty(Session.Marks);
            Assert.IsEmpty(Session.ConsoleText);
            yield return null;

            // 外部宿主在同帧关闭又打开时，中间没有 LateUpdate。
            Click(560, 53);
            Assert.AreEqual("README.md", view.PrimaryPath);
            Drag(280, 53, 812, 176);
            Assert.AreEqual(Main, view.SecondaryPath);
            Assert.IsTrue(host.RequestClose());
            Session.Reopen();
            view.Refresh();
            Assert.AreEqual(Session.DefaultFile, view.PrimaryPath);
            Assert.IsNull(view.SecondaryPath);
            Assert.AreEqual(0, view.SelectionLength);
            Assert.IsFalse(view.reference.gameObject.activeInHierarchy);
            StringAssert.Contains("main.c", Visible(view.mainPath));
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
            ClickLoopToken(clicks: 2);
            Type("0");
            ClickLoopToken(button: PointerEventData.InputButton.Right);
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
            ClickLoopToken(clicks: 2);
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
            ClickLoopToken(clicks: 2);
            Type("0");
            ClickLoopToken(comparison: true);
            Key(KeyCode.DownArrow);
            Key(KeyCode.Return);
            string submitted = Session.Text(Main);
            Click(540, 370);
            Click(810, 370);
            Assert.IsTrue(Session.Submitting);
            Click(929, 18);
            Assert.IsFalse(Session.IsClosed);
            ClickLoopToken(clicks: 2);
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

        [UnityTest]
        public IEnumerator T06_AReadOnlySnapshotTracksTheOldLineUntilRerun()
        {
            Click(244, 255);
            Click(775, 53);
            string original = Session.SnapshotText(Main);
            Click(721, 53);
            Click(303, 191);
            Key(KeyCode.Return);
            Key(KeyCode.Return);
            string draft = Session.Text(Main);
            Assert.AreEqual(original.Length + 2, draft.Length);
            Assert.IsTrue(Session.SnapshotChanged);
            yield return Until(() => Session.IsPaused);
            Assert.AreEqual(8, Session.ExecutionLine);
            StringAssert.Contains("运行快照", Visible(view.mainPath));
            ClickLoopToken(clicks: 2);
            Type("7");
            Assert.AreEqual(draft, Session.Text(Main));
            Assert.AreEqual(original, Session.SnapshotText(Main));
            Click(810, 370);
            yield return Until(() => Session.IsPaused);
            Assert.AreEqual(10, Session.ExecutionLine);
            Assert.IsFalse(Session.SnapshotChanged);
            Assert.AreEqual(draft, Session.SnapshotText(Main));
            StringAssert.DoesNotContain("运行快照", Visible(view.mainPath));
        }

        [UnityTest]
        public IEnumerator CustomInputCannotStartOutOfRangeAndCanRecover()
        {
            Click(454, 370);
            yield return null;
            Click(338, 455);
            Type("0");
            Key(KeyCode.Return);
            Assert.IsFalse(Session.IsRunning);
            Assert.IsNotEmpty(Session.Message);
            Assert.AreEqual(0, Session.RunId);
            Click(454, 370);
            yield return null;
            Click(338, 455);
            Type("4");
            Key(KeyCode.Return);
            yield return Until(() => !Session.IsRunning);
            Assert.AreEqual(4, Session.RunInput);
            AssertMarks(1, 2);
        }

        // 交替项目注册同名函数，只有当前项目的宿主能接收记录。
        private sealed class RecordExtension : IProjectExtension
        {
            public int Offset, Calls;
            public IEnumerable<FunctionSpec> Bind(RunContext context)
            {
                yield return new FunctionSpec
                {
                    Name = "record", Header = "events.h", Signature = "void record(int value)",
                    Invoke = ev => { ++Calls; context.Marks.Add(Offset + ev.Arguments[0]); return 0; }
                };
            }
        }

        private static ProjectSpec RecordingProject(string id, IProjectExtension extension)
        {
            var project = new ProjectSpec
            {
                Id = id, Sources = new[] { Main }, DefaultFile = Main, EnableGraphics = true, Events = new[] { "record" }
            };
            project.Documents.Add(new FileSpec(Main,
                new Piece("#include \"events.h\"\nint main(void){record(0);return 0;}")));
            project.Extensions.Add(extension);
            return project;
        }

        [UnityTest]
        public IEnumerator A02_A05_AlternateProjectsAndReplaceTheGraphicsSubscriber()
        {
            var store = new MemoryDraftStore();
            Assert.IsTrue(host.RequestClose());
            var plain = new ProjectSpec { Id = "plain", DefaultFile = Main, Sources = new[] { Main } };
            plain.Documents.Add(new FileSpec(Main, new Piece("#include <stdio.h>\nint main(void){printf(\"plain\");return 0;}")));
            host.Open(plain, store);
            yield return null;
            Assert.IsFalse(Session.CanSubmit);
            Assert.IsFalse(view.graphics.gameObject.activeInHierarchy);
            StringAssert.DoesNotContain("提交结果", Visible(view.terminalHeader));
            Click(775, 53);
            yield return Until(() => !Session.IsRunning);
            StringAssert.Contains("plain", Visible(view.terminal));
            Assert.IsTrue(host.RequestClose());

            view.stage.gameObject.SetActive(false);
            var counterRoot = new GameObject("Counter", typeof(RectTransform));
            counterRoot.transform.SetParent(view.graphics.transform, false);
            var counter = counterRoot.AddComponent<CounterStage>();
            view.stage = counter;
            var left = new RecordExtension { Offset = 1 };
            var right = new RecordExtension { Offset = 3 };
            var projects = new[] { RecordingProject("left", left), RecordingProject("right", right) };
            for (int i = 0; i < 12; ++i)
            {
                int index = i % 2;
                host.Open(projects[index], store);
                Session.EventInterval = 0;
                yield return null;
                Assert.IsEmpty(counter.Latest);
                Assert.IsEmpty(Session.Variables);
                Assert.IsEmpty(Session.ConsoleText);
                Click(775, 53);
                Click(846, 18);
                yield return null;
                Assert.IsTrue(Session.IsMinimized);
                Assert.IsEmpty(counter.Latest);
                Click(480, 270);
                yield return Until(() => !Session.IsRunning);
                CollectionAssert.AreEqual(new[] { index == 0 ? 1 : 3 }, counter.Latest);
                Assert.AreEqual((i + 2) / 2, left.Calls);
                Assert.AreEqual((i + 1) / 2, right.Calls);
                Assert.IsTrue(host.RequestClose());
            }
        }

        private sealed class WaitingExtension : IProjectExtension
        {
            public ExecutionEvent Last;
            public int CancelCount;
            public IEnumerable<FunctionSpec> Bind(RunContext context)
            {
                yield return new FunctionSpec
                {
                    Name = "await_index", Header = "index.h", Signature = "int await_index(int value)",
                    Mode = CallMode.Async, Invoke = e => { Last = e; return 0; }, Cancel = _ => ++CancelCount
                };
            }
        }

        [UnityTest]
        public IEnumerator T11_TwoLateRepliesCannotStampTheNewRun()
        {
            var waiting = new WaitingExtension();
            var project = RecordingProject("late-replies", new RecordExtension());
            project.Events = new[] { "record", "await_index" };
            project.Extensions.Add(waiting);
            project.Documents[0] = new FileSpec(Main, new Piece(
                "#include \"events.h\"\n#include \"index.h\"\nint main(void){\n" +
                "int index=await_index(0);\nrecord(index);\nreturn index;}"));
            Assert.IsTrue(host.RequestClose());
            host.Open(project, new MemoryDraftStore());
            yield return null;
            Click(775, 53);
            yield return Until(() => Session.IsWaiting);
            var old = waiting.Last;
            Key(KeyCode.F5, EventModifiers.Shift);
            Assert.AreEqual(1, waiting.CancelCount);
            Click(775, 53);
            yield return Until(() => Session.IsWaiting);
            var current = waiting.Last;
            Assert.AreNotEqual(old.RunId, current.RunId);
            int line = Session.ExecutionLine;
            string history = Session.ConsoleText;
            var variables = Session.Variables.ToArray();
            Assert.IsFalse(Session.Complete(old.RunId, old.RequestId, 1));
            Assert.IsFalse(Session.Complete(old.RunId, old.RequestId, 2));
            yield return null;
            Assert.IsTrue(Session.IsWaiting);
            Assert.AreEqual(line, Session.ExecutionLine);
            Assert.AreEqual(history, Session.ConsoleText);
            CollectionAssert.AreEquivalent(variables, Session.Variables.ToArray());
            AssertMarks();
            Assert.IsTrue(Session.Complete(current.RunId, current.RequestId, 3));
            yield return Until(() => !Session.IsRunning);
            AssertMarks(3);
            Assert.AreEqual(3, Session.LastResult.ExitCode);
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
                yield return null;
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
