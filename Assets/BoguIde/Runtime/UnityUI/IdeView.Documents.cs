/*
 * @Author: your name
 * @Description: 主副栏独立页签、滚动和选区，文档版本由会话统一提供。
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
        private sealed class DocumentView
        {
            internal string path, text;
            internal bool snapshot;
            internal int cursor, anchor, scroll, pan, maxWidth;
            internal bool revealReadme;
            private bool english;
            private TextMetrics metrics;
            internal int[] starts = { 0 };
            internal int Start => Mathf.Min(cursor, anchor);
            internal int End => Mathf.Max(cursor, anchor);
            internal int Count => End - Start;
            internal int Row => LineAt(cursor);
            internal int Column => cursor - starts[Row];
            internal readonly HashSet<int> folded = new HashSet<int>();
            internal bool Markdown => path.EndsWith(".md", StringComparison.OrdinalIgnoreCase);

            internal void Load(string value, bool language, TextMetrics next)
            {
                if (text == value && metrics.Percent == next.Percent && metrics.Compact == next.Compact)
                {
                    english = language;
                    return;
                }
                metrics = next;
                string old = text;
                int caretRow = Row, caretCol = Column;
                int markRow = LineAt(anchor), markCol = anchor - starts[markRow];
                text = value ?? "";
                var list = new List<int> { 0 };
                maxWidth = 0;
                int width = 0;
                for (int i = 0; i < text.Length; i++)
                {
                    if (text[i] == '\n') { list.Add(i + 1); width = 0; }
                    else
                    {
                        width += metrics.Advance2(text[i], Face.Code);
                        maxWidth = Mathf.Max(maxWidth, (width + 1) / 2);
                    }
                }
                starts = list.ToArray();
                if (old != null && old != text)
                {
                    // 优先对齐未变化的前后缀，包括预设注释之后的可编辑片段。
                    int prefix = 0, suffix = 0, common = Math.Min(old.Length, text.Length);
                    while (prefix < common && old[prefix] == text[prefix]) prefix++;
                    while (suffix < common - prefix && old[old.Length - suffix - 1] == text[text.Length - suffix - 1]) suffix++;
                    cursor = Remap(cursor, old.Length, prefix, suffix, language != english, caretRow, caretCol);
                    anchor = Remap(anchor, old.Length, prefix, suffix, language != english, markRow, markCol);
                }
                english = language;
            }

            private int Remap(int offset, int oldLength, int prefix, int suffix, bool translated, int row, int col)
            {
                if (offset <= prefix) return offset;
                if (offset >= oldLength - suffix) return text.Length - (oldLength - offset);
                return translated ? At(row, col) : Math.Min(offset, text.Length - suffix);
            }

            internal int LineAt(int offset)
            {
                int index = Array.BinarySearch(starts, offset);
                return index >= 0 ? index : ~index - 1;
            }

            internal int LineEnd(int index) => index + 1 < starts.Length ? starts[index + 1] - 1 : text.Length;
            internal string LineText(int index) => text.Substring(starts[index], LineEnd(index) - starts[index]);
            internal int At(int index, int column)
            {
                int row = Mathf.Clamp(index, 0, starts.Length - 1);
                return Mathf.Clamp(starts[row] + column, starts[row], LineEnd(row));
            }

            internal int Pixels(int offset)
            {
                int start = starts[LineAt(offset)];
                return metrics.Width(text, start, offset - start, Face.Code);
            }

            internal int Hit(float x, float y)
            {
                int row = Mathf.Clamp(scroll + Mathf.FloorToInt((y - CodeTop) / metrics.Scale(22)), 0, starts.Length - 1);
                int width = (CodeLeft - pan) * 2;
                for (int i = starts[row]; i < LineEnd(row); i++)
                {
                    int step = metrics.Advance2(text[i], Face.Code);
                    if (step != 0 && x * 2 <= width + step * 0.5f) return i;
                    width += step;
                }
                return LineEnd(row);
            }

            internal void SelectWord(int position)
            {
                int a = position, b = position;
                while (a > 0 && Identifier(text[a - 1])) a--;
                while (b < text.Length && Identifier(text[b])) b++;
                anchor = a;
                cursor = b;
            }

            internal string Word(int position)
            {
                int a = position, b = position;
                while (a > 0 && Identifier(text[a - 1])) a--;
                while (b < text.Length && Identifier(text[b])) b++;
                return text.Substring(a, b - a);
            }

            internal static bool Identifier(char c) => char.IsLetterOrDigit(c) || c == '_';
        }

        private sealed class Tabs
        {
            internal readonly List<DocumentView> open = new List<DocumentView>();
            internal readonly Dictionary<string, DocumentView> previous = new Dictionary<string, DocumentView>();
            internal DocumentView Active;
            internal int first, lastWidth;

            internal DocumentView Show(string path, bool snapshot = false)
            {
                string key = snapshot ? "|" + path : path;
                if (!previous.TryGetValue(key, out var view))
                    previous[key] = view = new DocumentView { path = path, snapshot = snapshot };
                if (!open.Contains(view)) open.Add(view);
                Active = view;
                return view;
            }

            internal void Remove(DocumentView document)
            {
                int n = open.IndexOf(document);
                if (n < 0) return;
                open.RemoveAt(n);
                if (Active == document) Active = open.Count == 0 ? null : open[Math.Min(n, open.Count - 1)];
                first = Mathf.Clamp(first, 0, Math.Max(0, open.Count - 1));
            }

            internal void ClearSnapshots()
            {
                foreach (var d in open.Where(x => x.snapshot).ToArray()) Remove(d);
                foreach (var key in previous.Keys.Where(x => x.StartsWith("|", StringComparison.Ordinal)).ToArray())
                    previous.Remove(key);
            }
        }

        private Tabs main, other, current;
        private DocumentView Active => current.Active;
        // 焦点与可见性同时成立才允许文档命令，防止终端全屏后修改被遮住的源码。
        private bool SourceFocused => session != null && current != null && full != Full.Terminal &&
            focus == Focus.Source && CurrentPanel && CurrentPanel.gameObject.activeInHierarchy;
        private bool ConsoleFocused => session != null && focus == Focus.Console && page == Page.Console &&
            terminal && terminal.gameObject.activeInHierarchy;
        private bool CanWrite(DocumentView d) => SourceFocused && d != null && d == Active && current == main &&
            !d.snapshot && session.Editing && !session.ReadOnly(d.path);
        private readonly Stack<Hit> backward = new Stack<Hit>(), forward = new Stack<Hit>();
        private IdePanel CurrentPanel => current == main ? source : reference;
        private Hit Position => Active == null || Active.snapshot ? null :
            new Hit { Path = Active.path, Offset = Active.Start, Length = Active.Count };

        private void ResetDocuments()
        {
            main = current = new Tabs();
            other = new Tabs();
            backward.Clear();
            forward.Clear();
            string path = session.DefaultFile;
            foreach (string f in session.Files.Where(x => x == path || x.EndsWith(".md") || x.EndsWith(".h"))
                         .OrderBy(x => x == path ? 0 : x.EndsWith(".h") ? 1 : 2)
                         .GroupBy(x => x == path ? 0 : x.EndsWith(".h") ? 1 : 2).Select(g => g.First()))
                main.Show(f);
            var d = main.Show(path);
            Load(d);
        }

        private void Load(DocumentView d)
        {
            if (d != null) d.Load(d.snapshot ? session.SnapshotText(d.path) : session.Text(d.path), session.English, Body);
        }

        private void Activate(Tabs tabs, string path, bool snapshot = false, bool remember = true)
        {
            if (string.IsNullOrEmpty(path) || !session.Files.Contains(path)) return;
            if (Active != null)
            {
                if (!Active.snapshot) session.BreakUndoGroup(Active.path);
                if (remember && Position != null && (Active.path != path || current != tabs))
                {
                    backward.Push(Position);
                    forward.Clear();
                }
            }
            current = tabs;
            var d = tabs.Show(path, snapshot);
            Load(d);
            focus = Focus.Source;
            if (full == Full.Terminal) full = Full.None;
            int count = tabs == main ? mainTabs.W : referenceTabs.W;
            int index = tabs.open.IndexOf(d);
            if (index < tabs.first || (index - tabs.first + 1) * 134 > count) tabs.first = Mathf.Max(0, index - Mathf.Max(1, (count - 59) / 134) + 1);
        }

        private void Jump(Hit hit, bool remember = true)
        {
            if (hit == null || !session.Files.Contains(hit.Path)) return;
            if (remember && Position != null) { backward.Push(Position); forward.Clear(); }
            Activate(main, hit.Path, false, false);
            Active.anchor = Mathf.Clamp(hit.Offset, 0, Active.text.Length);
            Active.cursor = Mathf.Clamp(Active.anchor + hit.Length, 0, Active.text.Length);
            Reveal();
        }

        private void History(bool next)
        {
            var from = next ? forward : backward;
            if (from.Count == 0) return;
            if (Position != null) (next ? backward : forward).Push(Position);
            Jump(from.Pop(), false);
        }

        private void CloseTab(Tabs tabs, DocumentView d)
        {
            if (d == null || (!d.snapshot && !session.CloseFile(d.path))) return;
            tabs.Remove(d);
            if (tabs.Active == null) current = main;
            else Load(tabs.Active);
        }

        private void NextTab(int step)
        {
            if (current.open.Count == 0) return;
            int index = (current.open.IndexOf(Active) + step + current.open.Count) % current.open.Count;
            var d = current.open[index];
            Activate(current, d.path, d.snapshot);
        }

        private void OpenRight()
        {
            if (Active != null) Activate(other, Active.path, Active.snapshot);
            else QuickOpen();
        }

        private void DrawEditors()
        {
            if (full == Full.Terminal)
            {
                foreach (var p in new[] { mainTabs, referenceTabs, mainPath, referencePath, source, reference, tools }) p.Hide();
                return;
            }
            int width = other.Active == null ? paneWidth : Mathf.Clamp(divider - left, 216, paneWidth - 195);
            int toolsWidth = width >= 580 ? 310 : width >= 391 ? 201 : 106;
            DrawTabs(main, mainTabs, left, width - toolsWidth);
            DrawEditorTools(left + width - toolsWidth, toolsWidth);
            DrawEditor(main, mainPath, source, left, width);
            if (other.Active == null)
            {
                referenceTabs.Hide();
                referencePath.Hide();
                reference.Hide();
            }
            else
            {
                DrawTabs(other, referenceTabs, left + width, paneWidth - width);
                DrawEditor(other, referencePath, reference, left + width, paneWidth - width);
            }
        }

        private void DrawTabs(Tabs tabs, IdePanel panel, int x, int width)
        {
            panel.StartPanel(x, Top, width, 35);
            var line = panel.Row();
            line.Box(0, 34, width, 1, Line);
            bool overflow = tabs.open.Sum(TabWidth) > width;
            int space = overflow ? width - 53 : width;
            int offset = 0;
            if (!overflow) tabs.first = 0;
            else if (width != tabs.lastWidth && tabs.Active != null)
            {
                int index = tabs.open.IndexOf(tabs.Active);
                int total = TabWidth(tabs.Active);
                tabs.first = Math.Max(index, 0);
                while (tabs.first > 0 && total + TabWidth(tabs.open[tabs.first - 1]) <= space)
                    total += TabWidth(tabs.open[--tabs.first]);
            }
            tabs.lastWidth = width;
            var wheel = Button(panel, 0, 0, width, 35, null);
            wheel.Scroll = n => tabs.first = Mathf.Clamp(tabs.first + n, 0, Mathf.Max(0, tabs.open.Count - 1));
            if (tabs == main) tabAccent.gameObject.SetActive(false);
            for (int i = tabs.first; i < tabs.open.Count && offset + 48 <= space; i++)
            {
                var d = tabs.open[i];
                int w = Mathf.Min(TabWidth(d), space - offset);
                if (offset > 0 && w < 82) break;
                bool active = tabs.Active == d;
                if (active)
                {
                    if (tabs == main)
                    {
                        tabAccent.gameObject.SetActive(true);
                        IdePanel.Place(tabAccent.rectTransform, offset, 0, w - 1, 34);
                    }
                    else
                    {
                        line.Box(offset, 0, w, 35, Ink(0x121314));
                        line.Box(offset, 0, w, 2, Accent);
                    }
                }
                line.Box(offset + w - 1, 0, 1, 35, Line);
                bool dirty = !d.snapshot && session.Dirty(d.path);
                var tab = panel.Row();
                bool tiny = w < 94;
                if (!tiny) FileIcon(tab, d.path, offset + 13, 17);
                int pad = tiny ? 5 : active ? 37 : 34;
                var face = tiny || NameOf(d.path).Length > 8 ? Face.Small : active ? Face.Strong : Face.Normal;
                var label = (d.snapshot ? "#" + session.RunId + " " : "") + NameOf(d.path);
                tab.Write(Fit(label, w - pad - (active || dirty ? 23 : 3), face), offset + pad, 17,
                    active ? White : Ink(0xb9bcbe), face);
                if (dirty) Dot(tab, offset + w - 16, 17, Gold);
                else if (active) Icon(tab, "close", offset + w - 15, 17, Dim);
                var target = Button(panel, offset, 0, w, 35, () => Activate(tabs, d.path, d.snapshot), d.path);
                target.Context = () => FileContext(d.path, tabs, d);
                target.Middle = () => CloseTab(tabs, d);
                target.Drop = end => DropTab(tabs, panel, d, end);
                if (active || dirty)
                {
                    var close = Button(panel, offset + w - 26, 3, 24, 29, () => CloseTab(tabs, d), L("关闭", "Close"));
                    close.Middle = close.Click;
                }
                offset += w;
            }
            if (overflow)
            {
                for (int i = 0; i < 3; i++)
                {
                    int step = i - 1;
                    int start = width - 53 + i * 17;
                    line.Center(new[] { "<", "v", ">" }[i], start + 9, 17, Dim);
                    Button(panel, start, 0, 17, 35, () =>
                    {
                        if (step == 0) ShowTabs(tabs);
                        else tabs.first = Mathf.Clamp(tabs.first + step, 0, tabs.open.Count - 1);
                    });
                }
            }
            panel.Finish();
        }

        private static int TabWidth(DocumentView d) => d.snapshot ? 158 :
            d.path.EndsWith(".md") ? 140 : d.path.EndsWith(".h") ? 132 : 137;

        private void DropTab(Tabs tabs, IdePanel panel, DocumentView d, Vector2 end)
        {
            if (end.y > 71 && end.x > left + paneWidth * 0.6f || tabs == main && other.Active != null && end.x > referenceTabs.X)
            {
                Activate(other, d.path, d.snapshot);
                return;
            }
            if (end.x < panel.X || end.x >= panel.X + panel.W || end.y > 71) return;
            int index = tabs.first, x = panel.X;
            while (index < tabs.open.Count - 1 && end.x > x + TabWidth(tabs.open[index])) x += TabWidth(tabs.open[index++]);
            tabs.open.Remove(d);
            tabs.open.Insert(Math.Min(index, tabs.open.Count), d);
            Activate(tabs, d.path, d.snapshot);
        }

        private void Reveal()
        {
            if (Active == null) return;
            if (Active.Markdown) { Active.revealReadme = true; return; }
            int lines = CodePageRows(CurrentPanel, Active);
            if (Active.Row < Active.scroll || Active.Row >= Active.scroll + lines)
                Active.scroll = Mathf.Max(0, Active.Row - lines / 2);
            int width = Mathf.Max(48, CurrentPanel.W - CodeLeft - 18);
            int x = Active.Pixels(Active.cursor);
            Active.pan = Mathf.Clamp(Active.pan, Mathf.Max(0, x - width), x);
        }

        private void Apply(string value, bool clipboard = false)
        {
            if (!SourceFocused || Active == null) return;
            if (!CanWrite(Active))
            {
                session.Notice(Active.snapshot || current == other || session.ReadOnly(Active.path) ?
                    L("此处只读", "This pane is read only.") : L("请切换编辑模式", "Switch to edit mode."));
                return;
            }
            var d = Active;
            int start = d.Start;
            var intent = clipboard ? EditAction.Paste : d.Count > 0 ? EditAction.Replace : EditAction.Auto;
            Replace(d, start, d.Count, value, intent);
        }

        private void Replace(DocumentView d, int start, int length, string value, EditAction action)
        {
            if (!CanWrite(d)) return;
            value = value.Replace("\r\n", "\n").Replace('\r', '\n');
            if (!session.Edit(d.path, start, length, value, action))
            {
                session.Notice(L("无法写入，请检查可编辑范围和长度", "Check the editable range and length."));
                return;
            }
            Load(d);
            d.anchor = d.cursor = Mathf.Min(start + value.Length, d.text.Length);
            Reveal();
            RefreshSearch();
        }

        private void DeleteText(bool back)
        {
            if (Active == null) return;
            if (Active.Count > 0 || !CanWrite(Active)) { Apply(""); return; }
            int index = Active.cursor + (back ? -1 : 0);
            if (index < 0 || index >= Active.text.Length) return;
            if (back && char.IsLowSurrogate(Active.text[index]) && index > 0) index--;
            int length = char.IsSurrogatePair(Active.text, index) ? 2 : 1;
            Replace(Active, index, length, "", back ? EditAction.Backspace : EditAction.Replace);
        }

        private void Undo(bool redo)
        {
            if (!CanWrite(Active)) return;
            if (redo ? session.Redo(Active.path) : session.Undo(Active.path))
            {
                Load(Active);
                Reveal();
                RefreshSearch();
            }
        }

        private void Copy(bool cut = false)
        {
            if (ConsoleFocused) { if (!cut) CopyConsole(); return; }
            if (!SourceFocused || Active == null || Active.Count == 0 || (cut && !CanWrite(Active))) return;
            GUIUtility.systemCopyBuffer = SelectedText;
            if (cut) Apply("");
        }
    }
}
