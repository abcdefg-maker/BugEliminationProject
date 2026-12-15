/*
 * @Author: your name
 * @Description: 工具栏、菜单、上下文操作、确认窗口与状态反馈。
 * @Date: 2026-12-15 12:00:00
 */

using System;
using System.Collections.Generic;
using System.Linq;
using Bogu.Ide.Core;
using UnityEngine;

namespace Bogu.Ide.UnityUI
{
    public sealed partial class IdeView
    {
        private sealed class ActionItem
        {
            internal string label;
            internal Action execute;
            internal bool marked;
        }

        private readonly List<ActionItem> menu = new List<ActionItem>();
        private string prompt;
        private int menuX, menuY, menuIndex;
        private bool modal;

        private void DrawTop()
        {
            top.StartPanel(0, 0, 960, 36);
            var row = top.Row();
            string[] zh = { "文件", "编辑", "选择", "查看", "转到", "运行", "终端", "帮助" };
            string[] en = { "File", "Edit", "Select", "View", "Go", "Run", "Panel", "Help" };
            int x = 51;
            for (int i = 0; i < zh.Length; i++)
            {
                int index = i;
                int width = session.English ? en[i].Length * 8 + 10 : 43;
                row.Write(L(zh[i], en[i]), x, 18, Ink(0xcdd0d2), session.English ? Face.Small : Face.Normal);
                Button(top, x - 4, 0, width, 35, () => TopMenu(index));
                x += width;
            }
            row.Center(Fit(session.ProjectId, 190, Face.Strong), 581, 17, Ivory, Face.Strong);
            Button(top, 400, 0, 25, 35, () => History(false), "Alt + Left");
            Button(top, 430, 0, 28, 35, () => History(true), "Alt + Right");
            Button(top, 463, 1, 235, 33, QuickOpen, "Ctrl + P");
            Button(top, 725, 1, 27, 34, ToggleSide, "Ctrl + B");
            Button(top, 753, 1, 28, 34, ToggleDock, "Ctrl + \u0060");
            Button(top, 782, 1, 24, 34, OpenRight, L("在右侧打开", "Open to the side"));
            Button(top, 826, 1, 39, 34, session.Minimize, L("最小化", "Minimize"));
            Button(top, 869, 1, 38, 34, () => compact = !compact, L("最大化 / 还原", "Maximize / restore"));
            Button(top, 910, 1, 37, 34, CloseWindow, L("关闭工作区", "Close workspace"));
            top.Finish();
        }

        private void ToggleSide() { showSide = !showSide; full = Full.None; }
        private void ToggleDock() { showDock = !showDock; full = Full.None; if (!showDock) focus = Focus.Source; }

        private void DrawEditorTools(int x, int width)
        {
            tools.StartPanel(x, Top, width, 35);
            var row = tools.Row();
            row.Box(0, 34, width, 1, Line);
            bool large = width > 210, tiny = width < 200;
            int start = large ? 3 : 0;
            row.Box(start, 5, 92, 24, Ink(0x191a1b));
            int active = start + (session.Editing ? 46 : 1);
            row.Box(active, 6, 45, 22, Ink(0x2c2d2e));
            row.Box(active, 26, 45, 1, Ink(0x36c58a));
            if (tiny)
            {
                row.Box(0, 5, 92, 24, Ink(0x191a1b));
                row.Write(session.Editing ? L("编辑", "Edit") : L("阅读", "Read"), 2, 17, Cyan);
                row.Write(">", 55, 17, Green, Face.Strong);
                row.Write("...", 79, 17, White, Face.Small);
                Button(tools, 0, 0, 48, 34, () => session.Editing = !session.Editing);
                Button(tools, 48, 0, 26, 34, RunButton);
                Button(tools, 74, 0, 32, 34, RunMenu);
            }
            else
            {
                row.Center(L("阅读", "Read"), start + 24, 17, session.Editing ? Dim : Ink(0xc3edde));
                row.Center(L("编辑", "Edit"), start + 68, 17, session.Editing ? Ink(0xc3edde) : Dim);
                Button(tools, start, 0, 46, 34, () => session.Editing = false);
                Button(tools, start + 46, 0, 46, 34, () => { session.Editing = true; current = main; focus = Focus.Source; });
                row.Center(session.IsPaused ? L("继续", "Go") : session.IsRunning ? L("暂停", "Hold") : L("运行", "Run"), 125, 17, Green);
                Button(tools, 99, 0, 67, 34, RunButton, "F5");
                Button(tools, 166, 0, 23, 34, RunMenu);
                if (large)
                {
                    Button(tools, 191, 0, 42, 34, OpenRight, L("在右侧打开", "Open to the side"));
                    Button(tools, 236, 0, 34, 34, () => ToggleFull(Full.Source), L("代码全屏", "Maximize editor"));
                    Button(tools, 270, 0, 29, 34, () => ShowTabs(current), L("已打开文件", "Open documents"));
                }
            }
            tools.Finish();
        }

        private void DrawStatus()
        {
            status.StartPanel(0, 516, 960, 24);
            var row = status.Row();
            string name = NameOf(Active?.path);
            int extra = Mathf.Clamp(Ui.Width(name, Face.Small) - 58, 0, 22);
            row.Write(Fit(name, 58 + extra, Face.Small), 78, 12, Ivory, Face.Small);
            Icon(row, "problem", 149 + extra, 12, Dim);
            row.Write(session.Diagnostics.Count(x => !x.Warning).ToString(), 162 + extra, 12, Ivory, Face.Small);
            Icon(row, "warning", 190 + extra, 12, Dim);
            row.Write(session.Diagnostics.Count(x => x.Warning).ToString(), 204 + extra, 12, Ivory, Face.Small);
            row.Box(228 + extra, 6, 1, 13, Ink(0x393a3b));
            Icon(row, "check", 252 + extra, 12, Green);
            string message = string.IsNullOrEmpty(session.Message) ? session.Status +
                (session.HasRun ? "  #" + session.RunId + " v" + session.SnapshotId : "") +
                (session.SnapshotChanged ? L("  当前代码已修改", "  Modified") : "") : session.Message;
            row.Write(Fit(message.Replace("\n", " "), 268 - extra), 266 + extra, 12, Ivory);
            Button(status, 238 + extra, 1, 305 - extra, 21, () => OpenPage(Page.Console), message);
            Button(status, 140 + extra, 1, 85, 21, () => OpenPage(Page.Console));
            if (Active != null && !Active.Markdown)
            {
                row.Write(L("行 ", "Ln ") + (Active.Row + 1) + L("  列 ", "  Col ") + (Active.Column + 1), 548, 12, Ivory, Face.Small);
                row.Write(L("空格 4", "Spaces 4"), 655, 12, Ivory, Face.Small);
            }
            row.Write("UTF-8", 747, 12, Ivory, Face.Small);
            row.Write("LF", 822, 12, Ivory, Face.Small);
            row.Write(name.EndsWith(".md") ? "MD" : name.EndsWith(".txt") ? "TXT" : "C", 881, 12, Ivory, Face.Small);
            Button(status, 860, 1, 47, 21, Language, "English / 中文");
            status.Finish();
        }

        private void BeginMenu(int x = -1, int y = -1, string title = null)
        {
            menu.Clear();
            menuIndex = 0;
            menuX = x < 0 ? (int)mouse.x : x;
            menuY = y < 0 ? (int)mouse.y : y;
            prompt = title;
            modal = title != null;
        }

        private void Item(string name, Action action, bool marked = false)
            => menu.Add(new ActionItem { label = name, execute = action, marked = marked });

        private void Dismiss() { menu.Clear(); modal = false; prompt = null; }

        private void Pick(int index)
        {
            if (index < 0 || index >= menu.Count) return;
            Action run = menu[index].execute;
            Dismiss();
            run();
        }

        private void Confirm(string title, Action action)
        {
            BeginMenu(300, 206, title);
            Item(L("取消", "Cancel"), () => { });
            Item(L("确认", "Confirm"), action);
        }

        private void Alert(string title)
        {
            BeginMenu(250, 190, title);
            Item(L("知道了", "OK"), () => { });
        }

        private void DrawPopup()
        {
            if (menu.Count == 0) { overlay.Hide(); return; }
            var heading = prompt == null ? new List<string>() : Wrap(prompt, 434);
            int w = modal ? 462 : Mathf.Clamp(menu.Max(i => Ui.Width(i.label, Face.Small)) + 34, 142, 400);
            int titleH = modal ? 14 + Math.Min(heading.Count, 13) * 21 : 0;
            int max = Mathf.Min(menu.Count, (498 - titleH) / 25);
            int first = Mathf.Clamp(menuIndex - max + 1, 0, menu.Count - max);
            int h = titleH + max * 25 + 8;
            overlay.StartPanel(modal ? 480 - w / 2 : Mathf.Clamp(menuX, 9, 949 - w), modal ? 270 - h / 2 : Mathf.Clamp(menuY, 4, 534 - h), w, h);
            var frame = overlay.Row();
            frame.Box(0, 0, w, 2, modal ? Gold : Faint);
            popupDrawing = true;
            Button(overlay, 0, 0, w, h, null).Scroll = step => menuIndex = Mathf.Clamp(menuIndex + step, 0, menu.Count - 1);
            for (int i = 0; i < Math.Min(heading.Count, 13); i++)
                frame.Write(heading[i], 12, 17 + i * 21, i == 0 ? Gold : White, Face.Small);
            for (int i = first; i < first + max; i++)
            {
                int selected = i, y = 4 + titleH + (i - first) * 25;
                var row = overlay.Row(y, 25);
                if (menuIndex == i) row.Box(4, 0, w - 8, 24, Shade);
                if (menu[i].marked) Icon(row, "check", 16, 12, Accent);
                row.Write(Fit(menu[i].label, w - 16, Face.Small), 12, 12, White, Face.Small);
                Button(overlay, 0, y, w, 25, () => Pick(selected)).actionIndex = selected;
            }
            popupDrawing = false;
            overlay.Finish();
        }

        private void TopMenu(int index)
        {
            BeginMenu(49 + index * 43, 35);
            switch (index)
            {
                case 0:
                    Item(L("快速打开", "Open file") + "     Ctrl+P", QuickOpen);
                    if (Active != null)
                    {
                        Item(L("保存", "Save") + "         Ctrl+S", () => session.Save(Active.path));
                        Item(L("关闭文件", "Close file") + "     Ctrl+W", () => CloseTab(current, Active));
                    }
                    Item(L("保存全部", "Save all") + "     Ctrl+Shift+S", () => session.Save());
                    Item(L("重置项目", "Reset project"), () => Confirm(L("恢复项目初值并清空撤销历史？", "Restore project defaults and clear undo history?"),
                        () => { if (session.ResetProject()) ResetLayout(); }));
                    Item(L("关闭工作区", "Close workspace"), CloseWindow);
                    break;
                case 1:
                    Item(L("撤销", "Undo") + "  Ctrl+Z", () => Undo(false));
                    Item(L("重做", "Redo") + "  Ctrl+Y", () => Undo(true));
                    Item(L("剪切", "Cut") + "  Ctrl+X", () => Copy(true));
                    Item(L("复制", "Copy") + "  Ctrl+C", () => Copy());
                    if (CanWrite(Active)) Item(L("粘贴", "Paste") + "  Ctrl+V", () => Apply(GUIUtility.systemCopyBuffer, true));
                    Item(L("查找", "Find") + "  Ctrl+F", () => Search(false));
                    Item(L("全局搜索", "Project search") + "  Ctrl+Shift+F", () => Search(true));
                    break;
                case 2:
                    Item(L("全选", "Select all") + "  Ctrl+A", SelectAll);
                    if (SourceFocused && Active != null) Item(L("选择单词", "Select word"), () => Active.SelectWord(Active.cursor));
                    break;
                case 3:
                    Item(L("侧栏", "Sidebar") + "  Ctrl+B", ToggleSide);
                    Item(L("右侧打开", "Open to the side"), OpenRight);
                    Item(L("代码全屏", "Maximize editor"), () => ToggleFull(Full.Source));
                    Item(L("调试", "Debug"), () => SwitchSide(Side.Debug));
                    Item("English / 中文", Language);
                    Item(L("文字设置", "Text settings") + "   " + ZoomPercent + "%  >", TextOptions);
                    break;
                case 4:
                    Item(L("后退", "Back") + "  Alt+Left", () => History(false));
                    Item(L("前进", "Forward") + "  Alt+Right", () => History(true));
                    Item(L("转到定义", "Go to definition") + "  F12", Definition);
                    Item(L("查看引用", "Show references"), () => ShowReferences());
                    break;
                case 5: RunItems(); break;
                case 6:
                    Item(L("切换终端", "Toggle panel") + "  Ctrl+\u0060", ToggleDock);
                    if (GraphicsEnabled) Item(L("终端分屏", "Split terminal"), ToggleSplit);
                    Item(L("终端全屏", "Maximize terminal"), () => ToggleFull(Full.Terminal));
                    Item(L("控制台", "Console"), () => OpenPage(Page.Console));
                    Item(L("测试用例", "Cases"), () => OpenPage(Page.Cases));
                    if (session.CanSubmit) Item(L("提交结果", "Submission"), () => OpenPage(Page.Submission));
                    break;
                case 7:
                    Item("README", OpenReadme);
                    Item(L("快捷键", "Shortcuts"), () => Alert(L("F5 运行或暂停   F10 单步   Shift+F5 停止\nCtrl+P 快速打开   Ctrl+S 保存\nCtrl+F 查找   F12 定义   Esc 退出全屏\nCtrl + / - 或 Ctrl + 滚轮调整字号   Ctrl+0 还原字号",
                        "F5 Run / pause   F10 Step   Shift+F5 Stop\nCtrl+P Open   Ctrl+S Save   Ctrl+F Find\nF12 Definition   Esc Exit full screen\nCtrl + / - or Ctrl + wheel to zoom   Ctrl+0 reset")));
                    break;
            }
        }

        private void FileContext(string path, Tabs tabs, DocumentView d)
        {
            BeginMenu();
            if (tabs != null) Item(L("关闭", "Close"), () => CloseTab(tabs, d));
            Item(L("打开", "Open"), () => Activate(main, path, d?.snapshot ?? false));
            Item(L("在右侧打开", "Open to the side"), () => Activate(other, path, d?.snapshot ?? false));
            Item(L("复制文件名", "Copy name"), () => GUIUtility.systemCopyBuffer = NameOf(path));
            Item(L("复制相对路径", "Copy relative path"), () => GUIUtility.systemCopyBuffer = path);
            Item(L("定位文件", "Reveal file"), () => Locate(path));
            if (!(d?.snapshot ?? false) && !session.ReadOnly(path))
                Item(L("恢复文件", "Restore file"), () => Confirm(L("恢复文件初值？ ", "Restore file defaults? ") + path, () => session.ResetFile(path)));
        }

        private void CodeContext(DocumentView d, int position)
        {
            BeginMenu();
            var word = d.Word(position);
            if (word.Length != 0)
            {
                Item(L("转到定义", "Definition"), () => Jump(session.Definition(word)));
                Item(L("查看引用", "References"), () => ShowReferences(word));
            }
            if (CanWrite(d) && session.At(d.path, position) != null)
                Item(L("重置此区域", "Reset region"), () => session.ResetRegion(d.path, position));
            Item(L("复制", "Copy"), () => Copy());
            if (CanWrite(d)) Item(L("粘贴", "Paste"), () => Apply(GUIUtility.systemCopyBuffer, true));
            Item(L("全选", "Select all"), SelectAll);
        }

        private void ExplorerMenu()
        {
            BeginMenu();
            Item(L("定位当前文件", "Reveal active file"), () => Locate(Active?.path));
            Item(L("全部折叠", "Collapse all"), () =>
            {
                foreach (var f in session.Files)
                    if (f.Contains("/")) collapsed.Add(f.Substring(0, f.IndexOf('/')));
            });
            Item(L("全部展开", "Expand all"), () => { collapsed.Clear(); rootClosed = false; });
        }

        private void ShowTabs(Tabs tabs)
        {
            BeginMenu();
            foreach (var d in tabs.open) Item((d.snapshot ? "#" + session.RunId + " " : "") + d.path, () => Activate(tabs, d.path, d.snapshot));
            if (menu.Count == 0) QuickOpen();
        }

        private void RunMenu() { BeginMenu(); RunItems(); }

        private void RunItems()
        {
            Item(session.IsPaused ? L("继续", "Continue") : session.IsRunning ? L("暂停", "Pause") : L("运行", "Run"), RunButton);
            if (session.IsRunning)
            {
                Item(L("单步", "Step") + "  F10", Step);
                Item(L("停止", "Stop") + "  Shift+F5", session.Stop);
            }
            Item(L("重新运行", "Rerun"), BeginRun);
            if (session.CanSubmit) Item(L("提交", "Submit"), Submit);
        }

        private void OpenReadme()
        {
            var path = session.Files.FirstOrDefault(p => p.EndsWith(".md"));
            if (path != null) Activate(main, path);
        }

        private void CloseWindow()
        {
            if (session.IsRunning && !session.Submitting)
                Confirm(L("结束当前调试并关闭工作区？", "Stop debugging and close the workspace?"), () => session.Close(true));
            else session.Close();
        }

        private void Language()
        {
            session.English = !session.English;
            Load(main.Active);
            Load(other.Active);
            RefreshSearch();
        }

        private void Definition()
        {
            if (Active == null) return;
            var hit = session.Definition(Active.Word(Active.cursor));
            if (hit != null) Jump(hit);
            else session.Notice(L("没有唯一的定义", "No unique definition."));
        }

        private void GoLine(string path, int line, int column)
        {
            if (line < 1 || !session.Files.Contains(path)) return;
            Activate(main, path);
            Active.anchor = Active.cursor = Active.At(line - 1, Math.Max(0, column - 1));
            Reveal();
        }
    }
}
