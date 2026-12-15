/*
 * @Author: your name
 * @Description: 在实际沙盒中验证文字缩放、半像素列宽、光标、双栏、控制台与偏好隔离
 * @Date: 2026-12-15 15:34:25
 */
using System;
using System.Collections;
using System.Linq;
using Bogu.Ide.UnityUI;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace Bogu.Ide.Tests.Play
{
    public sealed partial class SandboxInteractions
    {
        private PixelLine LoopLine() => view.source.rows.First(row => row.gameObject.activeInHierarchy &&
            row.runs.Any(run => run.face == Face.Code && run.text == "for"));

        // 字距可变。直接取实际着色词元的位置，仍由射线命中并发送完整鼠标事件。
        private void ClickLoopToken(bool comparison = false, int clicks = 1,
            PointerEventData.InputButton button = PointerEventData.InputButton.Left)
        {
            var line = LoopLine();
            var token = line.runs.First(r => r.face == Face.Code && !string.IsNullOrEmpty(r.text) &&
                (comparison ? r.text.Contains("<") : char.IsDigit(r.text[0])));
            var anchor = line.rectTransform.anchoredPosition;
            int indent = comparison ? new TextMetrics(view.ZoomPercent, view.CompactText)
                .Width(token.text.Substring(0, token.text.IndexOf('<')), Face.Code) : 0;
            Click(view.source.X + anchor.x + token.x + indent + 2, view.source.Y - anchor.y + token.y, clicks, button);
        }

        private void ChooseTextSetting(string label)
        {
            ClickLabel(view.top, "查看");
            ClickLabel(view.overlay, "文字设置");
            foreach (string name in new[] { "90%", "100%", "110%", "120%", "紧凑", "标准" })
                StringAssert.Contains(name, Visible(view.overlay));
            ClickLabel(view.overlay, label);
        }

        private void AssertTextSize(int percent, int rowHeight)
        {
            Assert.AreEqual(percent, view.ZoomPercent);
            Assert.AreEqual(rowHeight, LoopLine().rectTransform.rect.height, .01f);
            Assert.AreEqual(36, view.top.H);
            Assert.AreEqual(35, view.mainTabs.H);
            Assert.AreEqual(24, view.status.H);
            Assert.AreEqual(353, view.terminalHeader.Y);
        }

        private void ZoomWheel(IdePanel panel, bool upward)
        {
            var data = Pointer(panel.X + 80, panel.Y + 42);
            data.scrollDelta = upward ? Vector2.up : Vector2.down;
            // 普通滚轮走 EventSystem。修饰键由视图和真实滚轮共用的入口接收。
            view.HandleScroll(data, true);
        }

        [UnityTest]
        public IEnumerator TextShortcutsReachBothLimitsWithoutChangingTheDocument()
        {
            Assert.IsTrue(view.CompactText);
            AssertTextSize(100, 22);
            string original = Session.Text(Main);
            long version = Session.SourceVersion;
            Key(KeyCode.Equals, EventModifiers.Control);
            AssertTextSize(110, 24);
            Key(KeyCode.Plus, EventModifiers.Control);
            AssertTextSize(120, 26);
            Key(KeyCode.Equals, EventModifiers.Control);
            AssertTextSize(120, 26);
            Key(KeyCode.Minus, EventModifiers.Control);
            AssertTextSize(110, 24);
            Key(KeyCode.Alpha0, EventModifiers.Control);
            AssertTextSize(100, 22);
            Key(KeyCode.Minus, EventModifiers.Control);
            Key(KeyCode.Minus, EventModifiers.Control);
            AssertTextSize(90, 20);
            yield return null;
            Assert.AreEqual(version, Session.SourceVersion);
            Assert.AreEqual(original, Session.Text(Main));
            Assert.IsFalse(Session.HasChanges);
            Assert.AreEqual(0, Session.UndoCount(Main));
        }

        [UnityTest]
        public IEnumerator ViewMenuChangesSpacingButKeepsTheSelectedRangeAndCaret()
        {
            Click(721, 53);
            ClickLoopToken(clicks: 2);
            Assert.AreEqual("1", view.SelectedText);
            int start = Session.Text(Main).IndexOf("1; i <", StringComparison.Ordinal);
            Assert.Greater(start, 0);
            foreach (bool compact in new[] { false, true })
            {
                ChooseTextSetting(compact ? "紧凑" : "标准");
                Assert.AreEqual(compact, view.CompactText);
                foreach (int level in new[] { 120, 90, 110, 100 })
                {
                    ChooseTextSetting(level + "%");
                    AssertTextSize(level, 22 + (level - 100) / 5);
                    Assert.AreEqual(start, view.SelectionStart);
                    Assert.AreEqual(start + 1, view.CaretOffset);
                    Assert.AreEqual("1", view.SelectedText);
                    // 重新从屏幕选择，排除只改变字号、命中范围仍按旧列宽处理。
                    ClickLoopToken(clicks: 2);
                    Assert.AreEqual(start, view.SelectionStart);
                    Assert.AreEqual("1", view.SelectedText);
                }
            }
            Assert.AreEqual(0, Session.UndoCount(Main));
            Type("0");
            Assert.AreEqual(start + 1, view.CaretOffset);
            Assert.AreEqual(0, view.SelectionLength);
            Assert.AreEqual(1, Session.UndoCount(Main));
            StringAssert.Contains("int i = 0;", Session.Text(Main));
            Key(KeyCode.Z, EventModifiers.Control);
            StringAssert.Contains("int i = 1;", Session.Text(Main));
            yield return null;
        }

        [UnityTest]
        public IEnumerator ControlWheelResizesBothPanesAndPreservesReadmeFolds()
        {
            Drag(560, 53, 812, 176);
            yield return null;
            Assert.AreEqual("README.md", view.SecondaryPath);
            int divider = view.reference.X;
            StringAssert.Contains("任务目标", Visible(view.reference));
            Click(view.reference.X + 12, view.reference.Y + 22);
            StringAssert.DoesNotContain("任务目标", Visible(view.reference));
            ZoomWheel(view.reference, true);
            AssertTextSize(110, 24);
            ZoomWheel(view.source, true);
            AssertTextSize(120, 26);
            Assert.AreEqual(divider, view.reference.X);
            StringAssert.DoesNotContain("任务目标", Visible(view.reference));
            Click(view.reference.X + 12, view.reference.Y + 22);
            StringAssert.Contains("任务目标", Visible(view.reference));
            ZoomWheel(view.reference, false);
            AssertTextSize(110, 24);
            var wheel = Pointer(view.reference.X + 110, view.reference.Y + 60);
            wheel.scrollDelta = Vector2.down;
            string before = Visible(view.reference);
            ExecuteEvents.ExecuteHierarchy(wheel.pointerCurrentRaycast.gameObject, wheel, ExecuteEvents.scrollHandler);
            Assert.AreNotEqual(before, Visible(view.reference));
            AssertTextSize(110, 24);
            Assert.AreEqual(Main, view.PrimaryPath);
            Assert.AreEqual("README.md", view.SecondaryPath);
            Assert.IsFalse(Session.HasChanges);
        }

        [UnityTest]
        public IEnumerator SplitConsoleReflowsWithoutLosingOutputOrSelection()
        {
            Session.EventInterval = 0;
            Click(775, 53);
            yield return Until(() => !Session.IsRunning);
            Click(864, 370);
            yield return null;
            Assert.IsTrue(view.graphics.gameObject.activeInHierarchy);
            Assert.IsTrue(view.terminal.gameObject.activeInHierarchy);
            int x = view.terminal.X, width = view.graphics.W;
            string history = Session.ConsoleText;
            float TextHeight() => view.terminal.rows.First(row => row.gameObject.activeInHierarchy &&
                row.runs.Any(run => run.text != null && run.text.Contains("exit code 0"))).rectTransform.rect.height;
            float before = TextHeight();
            ClickLabel(view.terminal, "exit code 0");
            Key(KeyCode.A, EventModifiers.Control);
            Assert.AreEqual(history, view.SelectedText);
            ZoomWheel(view.terminal, true);
            ZoomWheel(view.terminal, true);
            AssertTextSize(120, 26);
            Assert.Greater(TextHeight(), before);
            Assert.AreEqual("Console", view.FocusName);
            Assert.AreEqual(history, view.SelectedText);
            Assert.AreEqual(history, Session.ConsoleText);
            Assert.AreEqual(x, view.terminal.X);
            Assert.AreEqual(width, view.graphics.W);
            AssertMarks(1, 2, 3);
            Key(KeyCode.Alpha0, EventModifiers.Control);
            Assert.AreEqual(before, TextHeight(), .01f);
            Assert.AreEqual(history, view.SelectedText);
        }

        [UnityTest]
        public IEnumerator TextPreferenceSurvivesANewSceneAndResetOnlyChangesZoom()
        {
            string key = view.TextPreferenceKey;
            Assert.IsTrue(key.StartsWith("Bogu.Ide.QA.Text.", StringComparison.Ordinal));
            ChooseTextSetting("标准");
            ChooseTextSetting("120%");
            AssertTextSize(120, 26);
            Assert.IsFalse(view.CompactText);
            Assert.IsTrue(host.RequestClose());
            yield return SceneManager.UnloadSceneAsync(scene);
            ownedGateway?.Dispose();
            ownedGateway = null;
            Assert.IsTrue(PlayerPrefs.HasKey(key));
            // 重新加载保存的场景，不能由上一个 IdeView 的字段假装恢复成功。
            yield return LoadSandbox();
            Assert.AreEqual(key, view.TextPreferenceKey);
            AssertTextSize(120, 26);
            Assert.IsFalse(view.CompactText);
            Key(KeyCode.Alpha0, EventModifiers.Control);
            AssertTextSize(100, 22);
            Assert.IsFalse(view.CompactText);
            Assert.IsFalse(Session.HasChanges);
        }

        [UnityTest]
        public IEnumerator CodeRowsAndPagedCaretStayAboveTheHorizontalScrollbar()
        {
            Click(721, 53);
            Assert.IsTrue(Session.Editing);
            AssertTextSize(100, 22);
            VerifyPage(false);
            Drag(560, 53, 812, 176);
            yield return null;
            Assert.AreEqual("README.md", view.SecondaryPath);
            ChooseTextSetting("标准");
            ChooseTextSetting("120%");
            AssertTextSize(120, 26);
            VerifyPage(true);
            Assert.IsFalse(Session.HasChanges);
        }

        private void VerifyPage(bool horizontal)
        {
            // 固定在源文件首行。使用真实可见行的几何尺寸核对键盘翻页跨度。
            Click(view.source.X + 70, view.source.Y + 13);
            Assert.AreEqual("Source", view.FocusName);
            int CursorRow() => Session.Text(Main).Take(view.CaretOffset).Count(c => c == '\n');
            int count = VerifyRows(horizontal);
            Assert.AreEqual(0, CursorRow());
            Key(KeyCode.PageDown);
            Assert.AreEqual(Math.Min(count, Session.Text(Main).Count(c => c == '\n')), CursorRow());
            VerifyRows(horizontal);
            Key(KeyCode.PageUp);
            Assert.AreEqual(0, CursorRow());
            VerifyRows(horizontal);
        }

        private int VerifyRows(bool horizontal)
        {
            var visible = view.source.rows.Where(r => r.gameObject.activeInHierarchy).ToArray();
            var lines = visible.Where(r => r.runs.Any(g => g.face == Face.Small && int.TryParse(g.text, out _))).ToArray();
            var bars = visible.SelectMany(r => r.runs.Where(g => g.w > 20 && g.h == 4 && g.y >= view.source.H - 12)
                .Select(g => g.y - r.rectTransform.anchoredPosition.y)).ToArray();
            Assert.AreEqual(horizontal, bars.Length != 0);
            float bottom = horizontal ? bars.Min() : view.source.H;
            Assert.IsNotEmpty(lines);
            foreach (var line in lines)
            {
                float top = -line.rectTransform.anchoredPosition.y;
                Assert.GreaterOrEqual(top, 0);
                Assert.LessOrEqual(top + line.rectTransform.rect.height, bottom,
                    "A code row crosses the viewport or the horizontal scrollbar.");
            }
            var caret = lines.Single(r => r.runs.Any(g => g.w == 1 && g.y == 1 && g.h >= 16 && g.x >= 52));
            string expected = (Session.Text(Main).Take(view.CaretOffset).Count(c => c == '\n') + 1).ToString();
            Assert.IsTrue(caret.runs.Any(g => g.face == Face.Small && g.text == expected));
            return lines.Length;
        }
    }
}
