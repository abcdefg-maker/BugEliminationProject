/*
 * @Author: your name
 * @Description: 资源管理器、分组搜索、变量和事件断点，所有定位只使用虚拟路径。
 * @Date: 2026-12-15 12:00:00
 */

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Bogu.Ide.Core;
using UnityEngine;

namespace Bogu.Ide.UnityUI
{
    public sealed partial class IdeView
    {
        private readonly HashSet<string> collapsed = new HashSet<string>();
        private readonly HashSet<string> expanded = new HashSet<string>();
        private bool rootClosed;
        private int treeScroll, outlineGroup, outlineScroll;
        private string treeFile;
        private readonly List<string> visibleFiles = new List<string>();

        private void SwitchSide(Side value)
        {
            if (showSide && side == value && full == Full.None) { showSide = false; return; }
            full = Full.None;
            side = value;
            showSide = true;
            treeScroll = 0;
            if (side == Side.Search) Search(true);
        }

        private void ToggleFolder(string folder)
        {
            if (!collapsed.Remove(folder)) collapsed.Add(folder);
        }

        private void Locate(string path)
        {
            if (string.IsNullOrEmpty(path)) return;
            full = Full.None;
            side = Side.Files;
            showSide = true;
            treeFile = path;
            rootClosed = false;
            collapsed.RemoveWhere(folder => path.StartsWith(folder + "/", StringComparison.Ordinal));
            int index = Array.IndexOf(session.Files, path);
            treeScroll = Mathf.Max(0, index - 5);
        }

        private void DrawSidebar()
        {
            activity.StartPanel(9, Top, 38, Bottom - Top);
            var bar = activity.Row();
            if (!showSide || side != Side.Files || full != Full.None) bar.Box(0, 0, 38, 45, new Color32(24, 30, 30, 110));
            if (showSide && side != Side.Files && full == Full.None)
                bar.Box(0, (side == Side.Debug ? 135 : 45) + 1, 2, 44, Gold);
            Button(activity, 0, 0, 38, 45, () => SwitchSide(Side.Files), L("资源管理器", "Explorer"));
            Button(activity, 0, 45, 38, 45, () => Search(true), L("全局搜索", "Find in project"));
            Button(activity, 0, 90, 38, 45, () => ShowReferences(), L("查看引用", "References"));
            Button(activity, 0, 135, 38, 45, () => SwitchSide(Side.Debug), L("调试", "Debug"));
            Button(activity, 0, 180, 38, 45, () => OpenPage(Page.Cases), L("测试用例", "Cases"));
            Button(activity, 0, 389, 38, 45, OpenReadme, L("项目说明", "Project README"));
            Button(activity, 0, 434, 38, 45, () => TopMenu(3), L("视图和语言", "View and language"));
            activity.Finish();
            if (!showSide || full != Full.None)
            {
                sidebar.Hide();
                tree.Hide();
                outline.Hide();
                return;
            }

            int width = edge - 49;
            sidebar.StartPanel(48, Top, width, 61);
            IdePanel.Place(sidebarMenu.rectTransform, width - 31, 12, 22, 11);
            var h = sidebar.Row();
            h.Box(0, 0, width, 34, Ink(0x202628));
            h.Box(0, 34, width, 1, Line);
            h.Box(0, 35, width, 1, Ink(0x394241));
            h.Box(0, 36, width, 24, Panel);
            h.Box(0, 60, width, 1, Line);
            h.Write(side == Side.Files ? L("资源管理器", "Explorer") : side == Side.Search ?
                L("搜索", "Search") : L("运行和调试", "Run & debug"), 15, 17, White);
            Button(sidebar, width - 37, 0, 37, 35, ExplorerMenu);
            if (side == Side.Files)
            {
                Arrow(h, 9, rootClosed ? 44 : 46, !rootClosed, Ivory);
                h.Write(Fit(session.ProjectId.ToUpperInvariant(), width - 31, Face.Strong), 28, 48, White, Face.Strong);
                Button(sidebar, 0, 36, width, 25, () => rootClosed = !rootClosed);
            }
            else h.Write(side == Side.Debug ? L("变量", "Variables") : L("匹配", "Matches") + "  " + results.Count, 15, 48, Dim);
            sidebarMenu.rectTransform.SetAsLastSibling();
            sidebar.Finish();
            int titleY = side == Side.Search ? 515 : 397;
            tree.StartPanel(48, 97, width, titleY - 97);
            visibleFiles.Clear();
            if (side == Side.Files) DrawTree();
            else if (side == Side.Debug) DrawVariables();
            else DrawResults();
            tree.Finish();
            if (side != Side.Search) DrawOutline(width);
            else outline.Hide();
        }

        private void DrawTree()
        {
            if (rootClosed) return;
            var entries = new List<string>();
            var seen = new HashSet<string>();
            foreach (var path in session.Files)
            {
                bool visible = true;
                for (int i = 0; i < path.Length; i++)
                {
                    if (path[i] != '/') continue;
                    string folder = path.Substring(0, i);
                    if (seen.Add(folder)) entries.Add(folder + "/");
                    if (collapsed.Contains(folder)) { visible = false; break; }
                }
                if (visible) { entries.Add(path); visibleFiles.Add(path); }
            }
            int max = Mathf.Max(0, entries.Count - tree.H / 28);
            treeScroll = Mathf.Clamp(treeScroll, 0, max);
            Button(tree, 0, 0, tree.W, tree.H, null).Scroll = step => treeScroll += step;
            for (int index = treeScroll; index < entries.Count && index < treeScroll + 12; index++)
            {
                int y = (index - treeScroll) * 28 + 2;
                var row = tree.Row(y, 27);
                bool isFolder = entries[index].EndsWith("/");
                string path = entries[index].TrimEnd('/');
                int depth = path.Count(c => c == '/');
                int x = Mathf.Min(33 + depth * 20, tree.W - 72);
                bool selected = Active?.path == path;
                if (selected)
                {
                    row.Box(0, 0, tree.W, 27, Shade);
                    row.Box(0, 0, 2, 27, Cyan);
                }
                else if (depth > 0) row.Box(x - 33, 0, 1, 26, Faint);
                if (isFolder)
                {
                    bool open = !collapsed.Contains(path);
                    Arrow(row, x - 17, open ? 11 : 9, open);
                    Color32 ink = path == "include" ? Ink(0x8bbbb1) : path == "data" ? Ink(0x9dacc8) : Gold;
                    row.Box(x, 7, 7, 3, ink);
                    row.Box(x + 1, 8, 8, 3, ink);
                    row.Box(x, 9, 16, 9, ink);
                    row.Box(x, 10, 16, 1, Ink(0xfae2bb));
                    row.Box(x + 1, 13, 16, 5, ink);
                    row.Write(Fit(NameOf(path), tree.W - x - 28, Face.Strong), x + 25, 13, Text, Face.Strong);
                    Button(tree, 0, y, tree.W, 27, () => ToggleFolder(path), path);
                    continue;
                }
                FileIcon(row, path, x, 13);
                int errors = session.Diagnostics.Count(a => a.File == path);
                bool dirty = session.Dirty(path), readOnly = session.ReadOnly(path);
                var face = selected ? Face.Strong : Face.Normal;
                row.Write(Fit(NameOf(path), tree.W - x - 40, face), x + 23, 13, selected ? White : Text, face);
                if (errors > 0) row.Write(errors.ToString(), tree.W - 18, 13, Red, Face.Small);
                else if (dirty) Dot(row, tree.W - 11, 13, Gold);
                else if (readOnly) row.Sign(tree.W - 14, 8, "01110/10001/10001/11111/11011/11011/11111", Dim);
                var t = Button(tree, 0, y, tree.W, 27, () =>
                {
                    treeFile = path;
                    Activate(Control ? other : main, path);
                    focus = Focus.Tree;
                }, path + (readOnly ? L(" · 只读", " · read only") : ""));
                t.Context = () => FileContext(path, null, null);
                t.Drop = pos => Activate(pos.x > left + paneWidth * 0.6f ? other : main, path);
            }
            ScrollThumb(tree, max, treeScroll, n => treeScroll = n);
        }

        private void DrawVariables()
        {
            var values = new List<string>();
            foreach (var entry in session.Variables)
            {
                string name = entry.Key;
                int cut = name.IndexOfAny(new[] { '[', '.' });
                if (cut > 0)
                {
                    string parent = name.Substring(0, cut);
                    if (!values.Contains(parent) && !session.Variables.ContainsKey(parent)) values.Add(parent);
                    if (!expanded.Contains(parent)) continue;
                }
                values.Add(name);
            }
            if (values.Count == 0) tree.Row().Write(L("等待执行事件", "No event yet"), 14, 22, Dim, Face.Small);
            int max = Math.Max(0, values.Count - tree.H / 25);
            treeScroll = Mathf.Clamp(treeScroll, 0, max);
            Button(tree, 0, 0, tree.W, tree.H, null).Scroll = n => treeScroll += n;
            for (int i = treeScroll; i < Math.Min(values.Count, treeScroll + 12); i++)
            {
                int y = (i - treeScroll) * 25;
                var row = tree.Row(y, 25);
                string key = values[i];
                bool group = session.Variables.Keys.Any(k => k.StartsWith(key + ".") || k.StartsWith(key + "["));
                session.Variables.TryGetValue(key, out string value);
                bool changed = session.PreviousVariables.TryGetValue(key, out string old) && value != old;
                if (group) Arrow(row, 5, 9, expanded.Contains(key));
                int x = row.Write(key, 18, 13, Cyan, Face.Small);
                var suffix = (group && value == null ? "" : "  " + (changed ? old + " > " : "") + value);
                row.Write(Fit(suffix, tree.W - x - 3, Face.Small), x, 13, changed ? Gold : White, Face.Small);
                Button(tree, 0, y, tree.W, 25, () =>
                {
                    if (group && !expanded.Remove(key)) expanded.Add(key);
                }, (session.VariableTypes.TryGetValue(key, out var type) ? type + " " : "") + key + suffix);
            }
            ScrollThumb(tree, max, treeScroll, n => treeScroll = n);
        }

        private void DrawOutline(int width)
        {
            outline.StartPanel(48, 397, width, 118);
            string[] headings = { L("断点", "Breakpoints"), L("大纲", "Outline"), L("引用", "References") };
            var entries = new List<Hit>();
            if (outlineGroup == 0)
            {
                foreach (var bp in session.Breakpoints)
                {
                    int colon = bp.LastIndexOf(':');
                    if (colon > 0 && int.TryParse(bp.Substring(colon + 1), out var n))
                        entries.Add(new Hit { Path = bp.Substring(0, colon), Line = n });
                }
            }
            else if (Active != null && outlineGroup == 1)
            {
                foreach (Match m in Regex.Matches(Active.text, @"(?m)^\s*(?:int|char|void|double|float|long|short|struct|typedef)\s+\**(\w+)"))
                    entries.Add(new Hit { Path = Active.path, Text = m.Groups[1].Value, Offset = m.Groups[1].Index, Line = Active.LineAt(m.Groups[1].Index) + 1 });
            }
            else if (Active != null && outlineGroup == 2 && Active.Word(Active.cursor) != "")
                entries.AddRange(session.References(Active.Word(Active.cursor)));
            int y = 0;
            int max = Math.Max(0, entries.Count - 1);
            outlineScroll = Mathf.Clamp(outlineScroll, 0, max);
            Button(outline, 0, 0, width, 118, null).Scroll = step => outlineScroll += step;
            for (int i = 0; i < 3; i++)
            {
                int index = i;
                bool selected = outlineGroup == i;
                var title = outline.Row(y, 29);
                title.Box(0, 0, width, 1, Line);
                title.Box(0, 1, width, 1, Ink(0x394241));
                if (selected) title.Box(0, 2, width, 27, Panel);
                Arrow(title, 10, selected ? 13 : 11, selected, Ivory);
                title.Write(headings[i], 28, 15, selected ? White : Text);
                if (selected) title.Write(entries.Count.ToString(), width - 28, 15, Dim, Face.Small);
                Button(outline, 0, y, width, 29, () => { outlineGroup = index; outlineScroll = 0; });
                y += 29;
                if (!selected) continue;
                var item = outline.Row(y, 31);
                if (entries.Count > 0)
                {
                    var hit = entries[outlineScroll];
                    if (i == 0) Dot(item, 20, 16, Ink(0xe36d62));
                    item.Write(Fit(i == 1 ? hit.Text : NameOf(hit.Path), width - 72), 37, 16, Text);
                    item.Write(hit.Line.ToString(), width - 27, 16, Gold, Face.Small);
                    var t = Button(outline, 0, y, width, 31, () => GoLine(hit.Path, hit.Line, 1), hit.Path);
                    if (i == 0) t.Context = () => session.ToggleBreakpoint(hit.Path, hit.Line);
                }
                else item.Write(L("暂无记录", "No entries"), 28, 16, Dim, Face.Small);
                y += 31;
            }
            outline.Finish();
        }
    }
}
