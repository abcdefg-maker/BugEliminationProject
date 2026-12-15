/*
 * @Author: your name
 * @Description: 将各次真实运行映射到图形视图、控制台、输入与独立提交结果。
 * @Date: 2026-12-15 12:00:00
 */

using System;
using System.Collections.Generic;
using System.Linq;
using Bogu.Ide.Core;
using Bogu.Ide.Contracts;
using UnityEngine;

namespace Bogu.Ide.UnityUI
{
    public sealed partial class IdeView
    {
        private int archivePage, shownMarks, consoleScroll, consoleAnchor, consoleEnd, consoleLimit;
        private bool following, stoppedAt, pendingSubmit, incompleteInput;
        private string consoleText = "", custom = "";
        private long seenRun;
        private bool followFirstEvent;
        private Diagnostic lastError;
        private int caseScroll;
        private int[] consoleOffsets = Array.Empty<int>();
        private int ConsoleRowHeight => Math.Max(1, Body.Scale(20));
        private int ConsolePageRows => Math.Max(1, (terminal.H - 8) / ConsoleRowHeight);

        private void ResetTerminal()
        {
            archivePage = shownMarks = consoleScroll = consoleAnchor = consoleEnd = caseScroll = 0;
            seenRun = 0;
            lastError = null;
            following = true;
            stoppedAt = pendingSubmit = incompleteInput = false;
            custom = session.BatchSize.ToString();
            consoleText = "";
            consoleLimit = 0;
            consoleOffsets = Array.Empty<int>();
        }

        private void SyncRun()
        {
            if (seenRun != session.RunId)
            {
                seenRun = session.RunId;
                followFirstEvent = !session.Editing && current == main && Active?.cursor == 0 && Active.anchor == 0;
                lastError = null;
                stoppedAt = false;
                archivePage = shownMarks = 0;
                main.ClearSnapshots();
                other.ClearSnapshots();
                if (current.Active == null) current = main;
                if (main.Active == null) main.Show(session.DefaultFile);
            }

            // 首次阅读时，起点未移动才跟随已执行的事件，不覆盖用户刚选择的内容。
            if (followFirstEvent && !session.IsRunning && session.HasRun)
            {
                followFirstEvent = false;
                if (Active != null && !session.Editing && Active.cursor == 0 && Active.anchor == 0 &&
                    Active.path == session.ExecutionFile && session.ExecutionLine > 0 && !session.SnapshotChanged)
                {
                    Load(Active);
                    int line = Mathf.Min(session.ExecutionLine - 1, Active.starts.Length - 1);
                    string body = Active.LineText(line);
                    Active.cursor = Active.anchor = Active.At(line, body.Length - body.TrimStart().Length);
                    Reveal();
                }
            }
            if (session.MarkedCount != shownMarks)
            {
                var marks = session.Marks;
                if (stage && marks.Length > 0) archivePage = stage.EventPage(marks[marks.Length - 1]);
                shownMarks = marks.Length;
            }
            if (session.IsPaused && session.ExecutionLine > 0 && !stoppedAt && menu.Count == 0 &&
                focus != Focus.Find && focus != Focus.Input && focus != Focus.Quick)
            {
                if (session.Files.Contains(session.ExecutionFile))
                {
                    Activate(main, session.ExecutionFile, session.SnapshotChanged);
                    Active.anchor = Active.cursor = Active.At(session.ExecutionLine - 1, 0);
                    Reveal();
                    side = Side.Debug;
                    showSide = true;
                    treeScroll = 0;
                }
                stoppedAt = true;
            }
            if (!session.IsPaused) stoppedAt = false;
            var error = session.Diagnostics.FirstOrDefault(d => !d.Warning);
            if (error == null && session.LastResult != null)
                error = session.LastResult.Diagnostics.FirstOrDefault(d => d.RunId == session.RunId && d.Code == "DEADLOCK");
            if (error != null && error != lastError)
            {
                lastError = error;
                if (!pendingSubmit || error.Code == "DEADLOCK") OpenPage(Page.Console);
                bool critical = error.Source == ErrorSource.Resource || error.Source == ErrorSource.Compiler ||
                    error.Source == ErrorSource.External || (error.Source == ErrorSource.Program && !RegexCompilerCode(error.Code));
                if (error.Code == "DEADLOCK") critical = session.ShowDeadlockAlert;
                if (critical) Alert(error.Code + "  " + session.DiagnosticText(error));
            }
        }

        private static bool RegexCompilerCode(string code) => code != null && code.Length > 1 && code[0] == 'C' && char.IsDigit(code[1]);

        private void BeginRun()
        {
            full = Full.None;
            showDock = true;
            // 输入尚未完成时保留测试页，不能回退到先前已选定的参数。
            if (incompleteInput || session.BatchSize < session.MinInput || session.BatchSize > session.MaxInput)
            {
                OpenPage(Page.Cases);
                session.Notice(L("请输入范围内的整数", "Enter an integer within range.") +
                    "  " + session.MinInput + " - " + session.MaxInput);
                return;
            }
            if (focus == Focus.Input) focus = Focus.Source;
            pendingSubmit = false;
            if (!split) page = GraphicsEnabled ? Page.Graphics : Page.Console;
            session.Run();
        }

        private void RunButton()
        {
            if (session.IsPaused) { stoppedAt = false; session.Continue(); }
            else if (session.IsRunning) session.Pause();
            else BeginRun();
        }

        private void Step()
        {
            stoppedAt = false;
            session.Step();
        }

        // 主机菜单及工作区共用同一提交路径。
        public void Submit()
        {
            if (!session.CanSubmit) return;
            pendingSubmit = true;
            OpenPage(Page.Submission);
            session.Submit();
        }

        private void OpenPage(Page next)
        {
            if (next == Page.Graphics && !GraphicsEnabled || next == Page.Submission && !session.CanSubmit) return;
            showDock = true;
            if (full == Full.Source) full = Full.None;
            if (next == Page.Graphics) split = false;
            if ((focus == Focus.Input && next != Page.Cases) || (focus == Focus.Console && next != Page.Console)) focus = Focus.Source;
            page = next;
        }

        private void ToggleFull(Full value)
        {
            full = full == value ? Full.None : value;
            if (value == Full.Terminal) showDock = true;
            if (full == Full.Terminal)
            {
                searchOpen = false;
                focus = page == Page.Console ? Focus.Console : Focus.Terminal;
            }
            else focus = Focus.Source;
        }

        private void ToggleSplit()
        {
            if (!GraphicsEnabled) return;
            split = !split;
            showDock = true;
            if (page == Page.Graphics) page = Page.Console;
        }

        private void DrawDock()
        {
            if (!GraphicsEnabled) { split = false; if (page == Page.Graphics) page = Page.Console; }
            if (!showDock || full == Full.Source)
            {
                terminalHeader.Hide();
                graphics.Hide();
                terminal.Hide();
                return;
            }
            int y = full == Full.Terminal ? Top : bottom;
            int w = paneWidth, h = Bottom - y - 35;
            terminalHeader.StartPanel(left, y, w, 35);
            terminalHeader.background.color = Ink(0x191a1b);
            var header = terminalHeader.Row();
            header.Box(0, 34, w, 1, Line);
            Icon(header, "terminal", 24, 17, Dim);
            string[] labels = { stage ? stage.PageLabel(session.English) : "", L("控制台", "Console"), L("测试用例", "Cases"), L("提交结果", "Results") };
            int[] starts = session.English ? new[] { 43, 125, 207, 276 } : new[] { 43, 125, 192, 276 };
            Button(terminalHeader, 0, 0, w, 34, () => { if (clicks >= 2) ToggleFull(Full.Terminal); });
            for (int i = 0; i < 4; i++)
            {
                var next = (Page)i;
                if (next == Page.Graphics && !GraphicsEnabled || next == Page.Submission && !session.CanSubmit) continue;
                int x = starts[i], n = Ui.Width(labels[i]);
                bool selected = next == page || split && next == Page.Graphics;
                header.Write(labels[i], x, 17, selected ? White : Ink(0xa3b0ad));
                if (selected) header.Box(i == 0 ? 14 : x - 3, 32, n + (i == 0 ? 33 : 6), 2, Accent);
                Button(terminalHeader, x - 7, 1, n + 12, 32, () =>
                {
                    if (clicks > 1) ToggleFull(Full.Terminal);
                    else
                    {
                        OpenPage(next);
                        focus = next == Page.Console ? Focus.Console : Focus.Terminal;
                    }
                });
            }
            if (session.IsRunning && w >= 680)
            {
                // 调试中保留单步和停止入口，窄窗仍可经运行菜单访问。
                header.Center(L("单步", "Step"), w - 285, 17, Cyan);
                header.Center(L("停止", "Stop"), w - 221, 17, Red);
                Button(terminalHeader, w - 315, 0, 60, 34, Step, "F10");
                Button(terminalHeader, w - 253, 0, 60, 34, session.Stop, "Shift+F5");
                header.Box(w - 195, 8, 1, 18, Faint);
            }
            else if (page == Page.Graphics && w >= 680)
            {
                int count = !session.HasRun ? session.BatchSize : session.RunInput;
                string summary = stage.CountLabel(session.English) + " " + session.MarkedCount + " / " + count;
                header.Write(Fit(summary, 126, Face.Strong), w - 318, 17, Gold, Face.Strong);
                header.Box(w - 195, 8, 1, 18, Faint);
            }
            int action = w - 180;
            string command = page == Page.Console ? L("清空", "Clear") : page == Page.Submission ? L("提交", "Submit") : L("重跑", "Rerun");
            if (w > 560)
            {
                if (page == Page.Graphics && !session.English)
                    header.Sign(action + 1, 10, "00001111110000/00011111111000/10110000001100/11100000000110/11110000000110/11111000000011/00000000000011/00000000000011/11000000000011/01100000000110/01100000000110/00110000001100/00011111111000/00001111110000", Text);
                header.Center(command, action + 40, 17, Text);
                header.Box(w - 111, 8, 1, 18, Faint);
                Button(terminalHeader, action, 0, 68, 34, () =>
                {
                    if (page == Page.Console) { session.ClearConsole(); following = true; consoleEnd = consoleAnchor = 0; }
                    else if (page == Page.Submission) Submit();
                    else BeginRun();
                });
            }
            IdePanel.Place(dockTools.rectTransform, w - 80, 6, 63, 22);
            IdePanel.Place(dockSplit.rectTransform, w - 103, 6, 18, 21);
            dockSplit.gameObject.SetActive(GraphicsEnabled);
            if (GraphicsEnabled) Button(terminalHeader, w - 109, 1, 30, 33, ToggleSplit, L("终端分屏", "Split terminal"));
            Button(terminalHeader, w - 74, 1, 30, 33, () => ToggleFull(Full.Terminal), L("终端全屏", "Maximize panel"));
            Button(terminalHeader, w - 41, 1, 30, 33, () => { full = Full.None; showDock = false; focus = Focus.Source; }, L("收起终端", "Hide panel"));
            terminalHeader.Finish();

            int gw = split ? Mathf.Clamp(splitX - left, 190, w - 190) : page == Page.Graphics ? w : 0;
            if (gw > 0)
            {
                graphics.StartPanel(left, y + 35, gw, h);
                int count = Mathf.Max(1, !session.HasRun ? session.BatchSize : session.RunInput);
                int last = stage.PageCount(count) - 1;
                archivePage = Mathf.Clamp(archivePage, 0, last);
                IdePanel.Place((RectTransform)stage.transform, 0, 0, gw, h);
                stage.Show(gw, h, count, session.Marks, archivePage, session.Fit);
                if (last > 0)
                {
                    var nav = graphics.Row(1, 21);
                    nav.Box(gw - 112, 0, 110, 21, Panel);
                    nav.Center("<  " + (archivePage + 1) + "/" + (last + 1) + "  >", gw - 57, 10, White, Face.Small);
                    Button(graphics, gw - 112, 0, 55, 23, () => archivePage--);
                    Button(graphics, gw - 57, 0, 55, 23, () => archivePage++);
                    Button(graphics, 0, 24, gw, h - 24, null).Scroll = n => archivePage += n;
                }
                graphics.Finish();
            }
            else graphics.Hide();
            if (gw == w) { terminal.Hide(); return; }
            terminal.StartPanel(left + gw, y + 35, w - gw, h);
            terminal.background.color = Ink(0x191a1b);
            if (page == Page.Console) DrawConsole();
            else if (page == Page.Cases) DrawCases();
            else DrawSubmission();
            terminal.Finish();
        }

        private void DrawConsole()
        {
            int w = Math.Max(1, terminal.W - 28), count = ConsolePageRows, lineHeight = ConsoleRowHeight;
            string latestText = session.ConsoleText;
            // 清空及淘汰历史后清除失效的选区，禁止把旧范围套到另一条输出。
            if (consoleText.Length > 0 && !latestText.StartsWith(consoleText, StringComparison.Ordinal))
            {
                consoleAnchor = 0;
                consoleEnd = 0;
                consoleOffsets = Array.Empty<int>();
                if (latestText.Length == 0) following = true;
            }
            consoleText = latestText;
            var lines = BodyWrap(consoleText, w);
            if (lines.Count == 0) lines.Add("");
            int max = consoleLimit = Math.Max(0, lines.Count - count);
            int[] offsets = new int[lines.Count];
            for (int i = 1; i < offsets.Length; i++)
            {
                int p = offsets[i - 1] + lines[i - 1].Length;
                offsets[i] = p < consoleText.Length && consoleText[p] == '\n' ? p + 1 : p;
            }
            // 字号、字距或分栏变化会重新换行。上滚阅读时按原文位置找回首个可见行。
            if (!following && consoleScroll >= 0 && consoleScroll < consoleOffsets.Length)
            {
                int index = Array.BinarySearch(offsets, consoleOffsets[consoleScroll]);
                consoleScroll = index >= 0 ? index : ~index - 1;
            }
            consoleOffsets = offsets;
            consoleScroll = following ? max : Mathf.Clamp(consoleScroll, 0, max);
            int a = Math.Min(consoleAnchor, consoleEnd), b = Math.Max(consoleAnchor, consoleEnd);
            var region = Button(terminal, 0, 0, terminal.W, terminal.H, null);
            region.Scroll = n => { consoleScroll = Mathf.Clamp(consoleScroll + n * 3, 0, max); following = consoleScroll == max; };
            Func<Vector2, int> hit = p =>
            {
                int i = Mathf.Clamp(consoleScroll + Mathf.FloorToInt((p.y - terminal.Y - 4) / lineHeight), 0, lines.Count - 1);
                int j = HitBodyText(lines[i], Face.Small, p.x - terminal.X - 12);
                return Mathf.Min(consoleText.Length, offsets[i] + j);
            };
            region.Down = () => { focus = Focus.Console; consoleAnchor = consoleEnd = hit(mouse); };
            region.Drag = p =>
            {
                consoleEnd = hit(p);
                if (p.y < terminal.Y) { consoleScroll = Math.Max(0, consoleScroll - 1); following = false; }
                if (p.y > terminal.Y + terminal.H) { consoleScroll = Math.Min(max, consoleScroll + 1); following = consoleScroll == max; }
            };
            region.Context = () =>
            {
                focus = Focus.Console;
                BeginMenu();
                Item(L("复制所选", "Copy selection"), CopyConsole);
                Item(L("清空控制台", "Clear console"), session.ClearConsole);
            };
            for (int i = consoleScroll; i < Math.Min(lines.Count, consoleScroll + count); i++)
            {
                int y = 4 + (i - consoleScroll) * lineHeight;
                var row = terminal.Row(y, lineHeight);
                row.Metrics = Body;
                string text = lines[i];
                int start = offsets[i];
                if (a < start + text.Length && b > start)
                {
                    int l = Mathf.Max(0, a - start), r = Mathf.Min(text.Length, b - start);
                    int x1 = Body.Width(text, 0, l, Face.Small);
                    int x2 = Body.Width(text, 0, r, Face.Small);
                    row.Box(12 + x1, 0, x2 - x1, lineHeight, Ink(0x365477));
                }
                // 仅由会话返回当前有效诊断，普通程序打印的相同路径文本不触发定位。
                var diagnostic = session.ConsoleDiagnosticAt(start);
                var color = diagnostic != null || text.StartsWith("[stderr]", StringComparison.Ordinal) ? Red :
                    text.StartsWith("[", StringComparison.Ordinal) ? Ink(0xa6a9ad) : Ink(0xe1e2e3);
                row.Write(text, 12, lineHeight / 2, color, Face.Small);
                if (diagnostic != null)
                {
                    var jump = Button(terminal, 0, y, terminal.W, lineHeight, () => GoLine(diagnostic.File, diagnostic.Line, diagnostic.Column), session.DiagnosticText(diagnostic));
                    jump.Down = region.Down;
                    jump.Drag = region.Drag;
                    jump.Context = region.Context;
                }
            }
            ScrollThumb(terminal, max, consoleScroll, n => { consoleScroll = n; following = n == max; }, lineHeight);
        }

        private void CopyConsole()
        {
            string value = SelectedText;
            if (value.Length != 0)
            {
                GUIUtility.systemCopyBuffer = value;
                session.Notice(L("已复制控制台选区", "Console selection copied."));
            }
        }

        private void DrawCases()
        {
            int width = terminal.W;
            int ncols = Math.Max(1, (width - 20) / 64);
            int[] samples = session.PublicInputs;
            var title = terminal.Row(0, 26);
            title.Write(L("公开用例", "Public inputs"), 12, 14, Dim, Face.Small);
            int max = Math.Max(0, (samples.Length - 1) / ncols);
            caseScroll = Mathf.Clamp(caseScroll, 0, max);
            Button(terminal, 0, 0, width, terminal.H, null).Scroll = n => caseScroll += n;
            var cases = terminal.Row(26, 25);
            for (int i = ncols * caseScroll; i < samples.Length && i < ncols * (caseScroll + 1); i++)
            {
                int value = samples[i], x = 12 + i % ncols * 64;
                cases.Box(x, 0, 58, 23, !incompleteInput && session.BatchSize == value ? Shade : Panel);
                cases.Center(value.ToString(), x + 29, 12, White, Face.Small);
                Button(terminal, x, 26, 58, 24, () => { custom = value.ToString(); incompleteInput = false; session.BatchSize = value; focus = Focus.Source; });
            }
            if (session.AllowCustom)
            {
                var edit = terminal.Row(54, 25);
                edit.Write(L("自定义", "Custom"), 12, 12, Dim, Face.Small);
                edit.Box(78, 0, 108, 24, focus == Focus.Input ? Shade : Panel);
                edit.Write(custom + (focus == Focus.Input ? "|" : ""), 83, 12, White, Face.Small);
                Button(terminal, 78, 54, 108, 24, () => { focus = Focus.Input; custom = ""; incompleteInput = true; });
            }
            bool ok = !incompleteInput && session.BatchSize >= session.MinInput && session.BatchSize <= session.MaxInput;
            var foot = terminal.Row(81, 32);
            foot.Write(session.MinInput + " - " + session.MaxInput, 12, 13, ok ? Dim : Red, Face.Small);
            foot.Write(L("运行", "Run"), 109, 13, ok ? Green : Red);
            Button(terminal, 100, 81, 68, 31, BeginRun);
        }

        private void DrawSubmission()
        {
            int width = terminal.W;
            var action = terminal.Row(3, 25);
            string title = session.SubmissionTimedOut ? L("重试判定", "Retry") :
                session.Submitting ? L("正在判定", "Validating") : L("提交", "Submit");
            action.Write(title, 12, 13, Green, Face.Small);
            Button(terminal, 4, 3, 89, 25, () => { if (session.SubmissionTimedOut) session.RetrySubmission(); else Submit(); });
            if (session.CanRestorePassed)
            {
                var choice = terminal.Row(30, 25);
                choice.Write(L("恢复通过版本", "Restore"), 12, 12, Gold, Face.Small);
                choice.Write(L("保留修改", "Keep"), 119, 12, Cyan, Face.Small);
                Button(terminal, 8, 30, 105, 25, () => Confirm(
                    L("用已通过版本覆盖当前草稿？现有修改及撤销历史将清空。", "Replace the current draft with the passed version? Current edits and undo history will be cleared."),
                    session.RestorePassed));
                Button(terminal, 116, 30, 74, 25, session.KeepChanges);
            }
            int y = session.CanRestorePassed ? 57 : 29;
            foreach (var s in Wrap(string.IsNullOrEmpty(session.SubmissionText) ? L("暂无提交记录", "No submissions yet") :
                session.SubmissionText, width - 22))
            {
                if (y >= terminal.H) break;
                terminal.Row(y, 20).Write(s, 12, 10, Text, Face.Small);
                y += 20;
            }
        }
    }
}
