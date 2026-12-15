/*
 * @Author: your name
 * @Description: 集中处理键盘焦点、输入法文本、快速打开、搜索及引用列表。
 * @Date: 2026-12-15 12:00:00
 */

using System;
using System.Collections.Generic;
using System.Linq;
using Bogu.Ide.Core;
using UnityEngine;
using UnityEngine.EventSystems;

namespace Bogu.Ide.UnityUI
{
    public sealed partial class IdeView
    {
        private List<Hit> results = new List<Hit>();
        private string query, scope, referenceQuery;
        private bool caseSensitive, whole, selectQuery, searchOpen;
        private int resultIndex;

        private void ResetTools()
        {
            Dismiss();
            collapsed.Clear();
            expanded.Clear();
            treeScroll = outlineScroll = outlineGroup = 0;
            treeFile = session.DefaultFile;
            rootClosed = searchOpen = caseSensitive = whole = selectQuery = false;
            query = "";
            scope = referenceQuery = null;
            results.Clear();
            resultIndex = -1;
        }

        private void Search(bool global)
        {
            if (global)
            {
                full = Full.None;
                showSide = true;
                side = Side.Search;
            }
            focus = Focus.Find;
            searchOpen = true;
            selectQuery = true;
            scope = global ? null : Active?.path;
            referenceQuery = null;
            RefreshSearch();
        }

        private void ShowReferences(string symbol = null)
        {
            symbol = symbol ?? Active?.Word(Active.cursor);
            if (string.IsNullOrEmpty(symbol)) { Search(true); return; }
            Search(true);
            referenceQuery = query = symbol;
            RefreshSearch();
        }

        private void QuickOpen()
        {
            focus = Focus.Quick;
            query = "";
            scope = referenceQuery = null;
            searchOpen = true;
            RefreshSearch();
        }

        private void RefreshSearch()
        {
            if (!searchOpen) return;
            treeScroll = 0;
            resultIndex = -1;
            if (focus == Focus.Quick)
            {
                results = session.Files.Where(p => Fuzzy(p, query)).Select(p => new Hit { Path = p }).ToList();
                resultIndex = results.Count > 0 ? 0 : -1;
            }
            else results = referenceQuery != null ? session.References(referenceQuery) : session.Search(query, scope, caseSensitive, whole);
        }

        private static bool Fuzzy(string value, string pattern)
        {
            int index = 0;
            foreach (char c in value)
                if (index < pattern.Length && char.ToUpperInvariant(c) == char.ToUpperInvariant(pattern[index])) index++;
            return index == pattern.Length;
        }

        private void NextResult(int step)
        {
            if (results.Count == 0) return;
            resultIndex = resultIndex < 0 ? (step < 0 ? results.Count - 1 : 0) : (resultIndex + step + results.Count) % results.Count;
            if (focus == Focus.Quick) return;
            Jump(results[resultIndex]);
            focus = Focus.Find;
        }

        private void CloseSearch()
        {
            focus = Focus.Source;
            searchOpen = false;
            if (side == Side.Search) { side = Side.Files; treeScroll = 0; }
        }

        private void DrawFind()
        {
            if (!searchOpen) { find.Hide(); return; }
            bool quick = focus == Focus.Quick;
            int w = quick ? 380 : 355;
            int visible = quick ? Math.Min(results.Count, 12) : 0;
            find.StartPanel(quick ? 390 : Right - w - 15, quick ? 32 : 73, w, 37 + visible * 26);
            Button(find, 0, 0, find.W, find.H, null);
            var row = find.Row();
            row.Box(5, 5, quick ? w - 37 : 175, 26, Ink(0x121314));
            if (selectQuery && query.Length > 0) row.Box(9, 7, 164, 21, Shade);
            string shown = query;
            while (Ui.Width(shown, Face.Small) > (quick ? 296 : 146)) shown = shown.Substring(1);
            row.Write(query == "" ? quick ? L("打开文件...", "Open file...") : L("查找...", "Find...") : shown + "|", 12, 18, query == "" ? Dim : White, Face.Small);
            Button(find, 4, 4, quick ? w - 39 : 178, 29, () => { focus = quick ? Focus.Quick : Focus.Find; selectQuery = true; });
            if (!quick)
            {
                row.Write("Aa", 187, 18, caseSensitive ? Gold : Dim);
                row.Write("[w]", 215, 18, whole ? Gold : Dim, Face.Small);
                row.Center((resultIndex + 1) + "/" + results.Count, 271, 18, Dim, Face.Small);
                row.Write("< >", 301, 18, Cyan, Face.Small);
                Button(find, 183, 0, 30, 36, () => { caseSensitive = !caseSensitive; RefreshSearch(); }, L("区分大小写", "Match case"));
                Button(find, 214, 0, 27, 36, () => { whole = !whole; RefreshSearch(); }, L("全字匹配", "Whole word"));
                Button(find, 294, 0, 19, 36, () => NextResult(-1));
                Button(find, 313, 0, 18, 36, () => NextResult(1));
            }
            row.Write("x", w - 18, 18, Text);
            Button(find, w - 23, 0, 23, 36, CloseSearch);
            int start = Math.Max(0, resultIndex - visible + 1);
            for (int i = start; i < start + visible; i++)
            {
                int y = 35 + 26 * (i - start);
                string path = results[i].Path;
                var file = find.Row(y, 26);
                if (i == resultIndex) file.Box(4, 0, w - 8, 25, Shade);
                FileIcon(file, path, 14, 13);
                file.Write(path, 38, 13, White, Face.Small);
                Button(find, 0, y, w, 26, () => { CloseSearch(); Activate(main, path); });
            }
            find.Finish();
        }

        private void DrawResults()
        {
            var data = new List<Hit>();
            var titles = new HashSet<int>();
            string last = null;
            foreach (var hit in results)
            {
                if (last != hit.Path)
                {
                    last = hit.Path;
                    titles.Add(data.Count);
                    data.Add(hit);
                }
                data.Add(hit);
            }
            int max = Math.Max(0, data.Count - tree.H / 23);
            treeScroll = Mathf.Clamp(treeScroll, 0, max);
            Button(tree, 0, 0, tree.W, tree.H, null).Scroll = n => treeScroll += 3 * n;
            for (int i = treeScroll; i < Math.Min(data.Count, treeScroll + 19); i++)
            {
                var hit = data[i];
                int y = 23 * (i - treeScroll);
                var row = tree.Row(y, 23);
                bool title = titles.Contains(i);
                row.Write(Fit(title ? hit.Path : hit.Line + " " + hit.Text?.Trim(), tree.W - 18, Face.Small),
                    title ? 9 : 16, 12, title ? Cyan : Text, Face.Small);
                Button(tree, 0, y, tree.W, 23, () => Jump(hit), hit.Text);
            }
            ScrollThumb(tree, max, treeScroll, n => treeScroll = n);
        }

        private void SelectAll()
        {
            if (ConsoleFocused) { consoleAnchor = 0; consoleEnd = consoleText.Length; return; }
            if (focus == Focus.Find || focus == Focus.Quick) { selectQuery = true; return; }
            if (SourceFocused && Active != null) { Active.anchor = 0; Active.cursor = Active.text.Length; }
        }

        // 只在编辑框焦点内启用输入法。对应窗口失活或释放时恢复原来的组合模式。
        private bool ownsComposition;
        private IMECompositionMode previousMode;
        private Vector2 previousCursor;

        private void UpdateComposition()
        {
            if (Application.isBatchMode) return;
            bool want = Application.isFocused && !session.IsClosed && !session.IsMinimized && menu.Count == 0 &&
                (focus == Focus.Find || focus == Focus.Quick || focus == Focus.Source && CanWrite(Active) && source.gameObject.activeInHierarchy);
            if (!want) { ReleaseComposition(); return; }
            if (!ownsComposition)
            {
                previousMode = Input.imeCompositionMode;
                previousCursor = Input.compositionCursorPos;
                Input.imeCompositionMode = IMECompositionMode.On;
                ownsComposition = true;
            }
            int x = focus == Focus.Source ? source.X + CodeLeft + Active.Pixels(Active.cursor) - Active.pan : find.X + 18;
            int y = focus == Focus.Source ? source.Y + CodeTop + (Active.Row - Active.scroll + 1) * CodeHeight : find.Y + 34;
            var pos = RectTransformUtility.WorldToScreenPoint(null, window.TransformPoint(new Vector3(x - 480, 270 - y, 0)));
            Input.compositionCursorPos = new Vector2(pos.x, Screen.height - pos.y);
        }

        private void ReleaseComposition()
        {
            if (!ownsComposition) return;
            ownsComposition = false;
            Input.compositionCursorPos = previousCursor;
            Input.imeCompositionMode = previousMode;
        }

        private void OnDisable() => ReleaseComposition();

        private void OnGUI()
        {
            if (session == null || !Application.isPlaying || Event.current.type != EventType.KeyDown) return;
            if (!Application.isFocused) return;
            var system = EventSystem.current;
            if (system && system.currentSelectedGameObject && !system.currentSelectedGameObject.transform.IsChildOf(transform)) return;
            if (HandleKey(Event.current)) Event.current.Use();
        }

        // Unity 桌面输入将命令和文本分开发送。只在收到实际字符后才修改文档。
        public bool HandleKey(Event e)
        {
            if (session == null || session.IsClosed || session.IsMinimized || e.type != EventType.KeyDown) return false;
            bool used = Key(e);
            if (used) Refresh();
            return used;
        }

        private int PageRows(DocumentView doc) => doc.Markdown
            ? Math.Max(1, CurrentPanel.H / CodeHeight) : CodePageRows(CurrentPanel, doc);

        private bool Key(Event e)
        {
            KeyCode key = e.keyCode;
            bool ctrl = e.control || e.command;
            bool enter = key == KeyCode.Return || key == KeyCode.KeypadEnter;
            if (!string.IsNullOrEmpty(Input.compositionString) && e.character == 0) return false;
            if (menu.Count > 0)
            {
                if (key == KeyCode.Escape) Dismiss();
                else if (key == KeyCode.DownArrow) menuIndex = (menuIndex + 1) % menu.Count;
                else if (key == KeyCode.UpArrow) menuIndex = (menuIndex + menu.Count - 1) % menu.Count;
                else if (enter) Pick(menuIndex);
                return true;
            }
            if (ctrl && !e.alt && ZoomKey(key)) return true;
            if (key == KeyCode.Escape)
            {
                if (searchOpen) CloseSearch();
                else { full = Full.None; focus = Focus.Source; }
                return true;
            }
            if (focus == Focus.Find || focus == Focus.Quick)
            {
                if (enter && focus == Focus.Quick)
                {
                    if (resultIndex >= 0)
                    {
                        string path = results[resultIndex].Path;
                        CloseSearch();
                        Activate(main, path);
                    }
                }
                else if (enter || key == KeyCode.DownArrow || key == KeyCode.UpArrow) NextResult(key == KeyCode.UpArrow || e.shift ? -1 : 1);
                else if (ctrl && key == KeyCode.A) selectQuery = true;
                else if (ctrl && key == KeyCode.C) GUIUtility.systemCopyBuffer = query;
                else if (key == KeyCode.Backspace || ctrl && key == KeyCode.V || !ctrl && e.character >= ' ')
                {
                    string append = ctrl ? GUIUtility.systemCopyBuffer.Replace("\n", "").Replace("\r", "") :
                        key == KeyCode.Backspace ? "" : e.character.ToString();
                    if (selectQuery) query = "";
                    if (key == KeyCode.Backspace && query.Length != 0) query = query.Substring(0, query.Length - 1);
                    query += append;
                    if (query.Length > 256) query = query.Substring(0, 256);
                    selectQuery = false;
                    referenceQuery = null;
                    RefreshSearch();
                }
                else if (ctrl && key == KeyCode.F) Search(e.shift);
                else if (ctrl && key == KeyCode.P) QuickOpen();
                else return false;
                return true;
            }
            if (focus == Focus.Input)
            {
                if (enter) { focus = Focus.Source; BeginRun(); }
                else
                {
                    if (key == KeyCode.Backspace && custom.Length > 0) custom = custom.Substring(0, custom.Length - 1);
                    else if (custom.Length == 0 && (e.character == '-' || e.character == '+')) custom = e.character.ToString();
                    else if (e.character >= '0' && e.character <= '9' &&
                        custom.Length < (custom.StartsWith("-") || custom.StartsWith("+") ? 11 : 10)) custom += e.character;
                    else if (ctrl && key == KeyCode.V)
                    {
                        string value = GUIUtility.systemCopyBuffer.Trim();
                        custom = value.Length <= 11 ? value : "?";
                    }
                    else return false;
                    incompleteInput = !int.TryParse(custom, out var n);
                    if (!incompleteInput) session.BatchSize = n;
                }
                return true;
            }
            if (e.alt && (key == KeyCode.LeftArrow || key == KeyCode.RightArrow)) { History(key == KeyCode.RightArrow); return true; }
            if (key == KeyCode.F5) { if (e.shift) session.Stop(); else RunButton(); return true; }
            if (key == KeyCode.F10) { Step(); return true; }
            if (key == KeyCode.F12) { if (SourceFocused) Definition(); return true; }
            if (enter && focus == Focus.Tree) { Activate(ctrl ? other : main, treeFile); return true; }
            if (focus == Focus.Tree && (key == KeyCode.UpArrow || key == KeyCode.DownArrow) && visibleFiles.Count > 0)
            {
                int idx = visibleFiles.IndexOf(treeFile) + (key == KeyCode.DownArrow ? 1 : -1);
                treeFile = visibleFiles[Mathf.Clamp(idx, 0, visibleFiles.Count - 1)];
                Activate(main, treeFile);
                focus = Focus.Tree;
                return true;
            }
            if (ctrl)
            {
                switch (key)
                {
                    case KeyCode.S: if (e.shift || SourceFocused || focus == Focus.Tree) session.Save(e.shift ? null : Active?.path); break;
                    case KeyCode.W: if (SourceFocused || focus == Focus.Tree) CloseTab(current, Active); break;
                    case KeyCode.F: Search(e.shift); break;
                    case KeyCode.P: QuickOpen(); break;
                    case KeyCode.B: ToggleSide(); break;
                    case KeyCode.BackQuote: ToggleDock(); break;
                    case KeyCode.Tab: NextTab(e.shift ? -1 : 1); break;
                    case KeyCode.A: SelectAll(); break;
                    case KeyCode.X: Copy(true); break;
                    case KeyCode.C: Copy(); break;
                    case KeyCode.V: if (CanWrite(Active)) Apply(GUIUtility.systemCopyBuffer, true); break;
                    case KeyCode.Z: Undo(e.shift); break;
                    case KeyCode.Y: Undo(true); break;
                    default: return false;
                }
                return true;
            }
            if (ConsoleFocused)
            {
                int rows = ConsolePageRows;
                switch (key)
                {
                    case KeyCode.UpArrow: consoleScroll--; break;
                    case KeyCode.DownArrow: consoleScroll++; break;
                    case KeyCode.PageUp: consoleScroll -= rows; break;
                    case KeyCode.PageDown: consoleScroll += rows; break;
                    case KeyCode.Home: consoleScroll = 0; break;
                    case KeyCode.End: consoleScroll = consoleLimit; break;
                    default: return false;
                }
                consoleScroll = Mathf.Clamp(consoleScroll, 0, consoleLimit);
                following = consoleScroll == consoleLimit;
                return true;
            }
            if (!SourceFocused || Active == null) return false;
            var d = Active;
            int next = d.cursor;
            switch (key)
            {
                case KeyCode.UpArrow: next = d.At(d.Row - 1, d.Column); break;
                case KeyCode.DownArrow: next = d.At(d.Row + 1, d.Column); break;
                case KeyCode.PageUp: next = d.At(d.Row - PageRows(d), d.Column); break;
                case KeyCode.PageDown: next = d.At(d.Row + PageRows(d), d.Column); break;
                case KeyCode.Home: next = d.starts[d.Row]; break;
                case KeyCode.End: next = d.LineEnd(d.Row); break;
                case KeyCode.LeftArrow: next = !e.shift && d.Count > 0 ? d.Start : d.cursor - 1; break;
                case KeyCode.RightArrow: next = !e.shift && d.Count > 0 ? d.End : d.cursor + 1; break;
                case KeyCode.Return: case KeyCode.KeypadEnter: Apply("\n"); return true;
                case KeyCode.Backspace: DeleteText(true); return true;
                case KeyCode.Delete: DeleteText(false); return true;
                case KeyCode.Tab: Apply("    "); return true;
                default:
                    if (e.character < ' ' || char.IsControl(e.character) || e.character >= '\uf700' && e.character <= '\uf8ff') return false;
                    Apply(e.character.ToString());
                    return true;
            }
            if (!d.snapshot) session.BreakUndoGroup(d.path);
            next = Mathf.Clamp(next, 0, d.text.Length);
            if (next < d.text.Length && char.IsLowSurrogate(d.text[next])) next += key == KeyCode.LeftArrow ? -1 : 1;
            d.cursor = Mathf.Clamp(next, 0, d.text.Length);
            if (!e.shift) d.anchor = d.cursor;
            Reveal();
            return true;
        }
    }
}
