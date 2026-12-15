/*
 * @Author: your name
 * @Description: 按可见行绘制源码，处理断点、执行箭头、双击、选择、候选与诊断。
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
        private static readonly Regex Tokens = new Regex(
            @"//[^\n]*|/\*.*?(?:\*/|$)|""(?:\\.|[^""\\])*""?|'(?:\\.|[^'\\])*'?|#\s*\w+|[a-zA-Z_]\w*|\d[\w.]*|[(){}[\]]|[^\w()\[\]{}""'#/\d]+|.",
            RegexOptions.CultureInvariant);
        private static readonly HashSet<string> Types = new HashSet<string>(
            "int void char long signed unsigned float double short const typedef struct enum union static bool size_t".Split(' '));
        private static readonly HashSet<string> Keywords = new HashSet<string>(
            "for while break continue switch return if else do case default sizeof goto".Split(' '));

        private void DrawEditor(Tabs tabs, IdePanel path, IdePanel panel, int x, int width)
        {
            var d = tabs.Active;
            Load(d);
            path.StartPanel(x, 71, width, 24);
            var crumbs = path.Row();
            panel.StartPanel(x, 95, width, bottom - 95);
            if (d == null)
            {
                panel.Row().Center(L("打开文件   Ctrl+P", "Open file   Ctrl+P"), width / 2, panel.H / 2, Dim);
                Button(panel, 0, 0, width, panel.H, QuickOpen);
            }
            else
            {
                int ix = 18;
                int sep = d.path.LastIndexOf('/');
                if (sep >= 0)
                {
                    ix = crumbs.Write(Fit(d.path.Substring(0, sep), width / 3, Face.Small), ix, 11, Dim, Face.Small);
                    Arrow(crumbs, ix + 12, 7, false);
                    ix += 31;
                }
                FileIcon(crumbs, d.path, ix, 11);
                ix = crumbs.Write(NameOf(d.path), ix + 22, 11, Ivory, Face.Small);
                if (d.snapshot || tabs == other || session.ReadOnly(d.path))
                    crumbs.Write(d.snapshot ? L("运行快照", "Snapshot") : L("只读", "Read only"), ix + 18, 11, Gold, Face.Small);
                else
                {
                    var fn = Regex.Match(d.text, @"(?m)^[ \t]{0,80}[a-zA-Z_][\w *]{0,96}\s(\w{1,96})[ \t]*\([^;\n]*\)[ \t]*\{");
                    if (fn.Success)
                    {
                        Arrow(crumbs, ix + 13, 7, false);
                        crumbs.Write("fn", ix + 33, 11, Violet, Face.Small);
                        crumbs.Write(fn.Groups[1].Value, ix + 57, 11, Text, Face.Small);
                    }
                }
                Button(path, 0, 0, width, 24, () => Locate(d.path), d.path);
                if (d.Markdown) DrawReadme(panel, tabs, d);
                else DrawCode(panel, tabs, d);
            }
            panel.Finish();
            path.Finish();
        }

        private const int PanStrip = 11;
        private static int MaxPan(IdePanel panel, DocumentView doc)
            => Mathf.Max(0, doc.maxWidth - panel.W + CodeLeft + 18);

        // 滚动条有独立区域。翻页、光标跟随及绘制只能使用完整容纳的行数。
        private int CodePageRows(IdePanel panel, DocumentView doc)
        {
            int reserved = MaxPan(panel, doc) > 0 ? PanStrip : 0;
            return Math.Max(1, (panel.H - CodeTop - reserved) / CodeHeight);
        }

        private void DrawCode(IdePanel panel, Tabs tabs, DocumentView d)
        {
            int height = CodeHeight, center = height / 2;
            int count = CodePageRows(panel, d);
            int max = Mathf.Max(0, d.starts.Length - count);
            int usable = panel.W;
            int maxPan = MaxPan(panel, d);
            d.pan = Mathf.Clamp(d.pan, 0, maxPan);
            d.scroll = Mathf.Clamp(d.scroll, 0, max);
            bool draftMatches = !session.SnapshotChanged || d.snapshot;
            var changed = d.snapshot ? Array.Empty<Region>() : session.ChangedRegions(d.path).ToArray();
            var target = Button(panel, 0, 0, panel.W, panel.H, () => ClickCode(panel, tabs, d));
            target.Down = () =>
            {
                current = tabs;
                focus = Focus.Source;
                if (!d.snapshot) session.BreakUndoGroup(d.path);
                if (mouse.x < panel.X + 24) return;
                d.cursor = HitCode(panel, d, mouse);
                if (!Shift) d.anchor = d.cursor;
            };
            target.Drag = end =>
            {
                d.cursor = HitCode(panel, d, end);
                if (end.y < panel.Y) d.scroll = Mathf.Max(0, d.scroll - 1);
                if (end.y > panel.Y + panel.H) d.scroll++;
            };
            target.Scroll = step =>
            {
                if (Shift) d.pan = Mathf.Clamp(d.pan + 30 * step, 0, maxPan);
                else d.scroll = Mathf.Clamp(d.scroll + 3 * step, 0, max);
            };
            target.Context = () =>
            {
                current = tabs;
                focus = Focus.Source;
                CodeContext(d, HitCode(panel, d, mouse));
            };
            target.Detail = pos => CodeHint(panel, tabs, d, pos);

            for (int index = d.scroll; index < d.starts.Length && index < d.scroll + count; index++)
            {
                int y = CodeTop + (index - d.scroll) * height, start = d.starts[index], end = d.LineEnd(index);
                var line = panel.Row(y, height);
                line.Metrics = Body;
                int number = index + 1;
                bool executing = draftMatches && session.ExecutionFile == d.path && session.ExecutionLine == number &&
                    (session.IsPaused || session.IsWaiting);
                bool active = executing || current == tabs && d.Row == index;
                Color32 bg = executing ? Ink(0x403629) : active ? Ink(0x242526) : Ink(0x121314);
                if (active) line.Box(0, 0, usable, height, bg);
                int baseX = CodeLeft - d.pan;
                string value = d.LineText(index);
                if (d.Count > 0 && d.Start <= end && d.End >= start)
                {
                    int a = d.Pixels(Mathf.Max(d.Start, start)), b = d.Pixels(Mathf.Min(d.End, end));
                    line.Box(baseX + a, 0, Mathf.Max(3, b - a), height, Ink(0x264f78));
                }
                int indent2 = 2 * baseX;
                for (int k = 0; k < value.Length && indent2 < panel.W * 2; k++)
                {
                    if (value[k] != ' ' && value[k] != '\t') break;
                    if (indent2 >= 104 && (value[k] == '\t' || k % 4 == 0 && k + 3 < value.Length))
                        line.Box((indent2 + 1) / 2, 0, 1, height, Ink(0x303233));
                    indent2 += Body.Advance2(value[k], Face.Code);
                }
                Highlight(line, value, baseX, center, usable);
                var diagnostic = d.snapshot ? null : session.Diagnostics.FirstOrDefault(a => a.File == d.path && a.Line == number);
                if (diagnostic != null && diagnostic.Column > 0)
                {
                    int a = baseX + d.Pixels(d.At(index, diagnostic.Column - 1));
                    for (int b = 0; b < 26; b += 2) line.Box(a + b, height - 3 + (b / 2 % 2), 2, 1, diagnostic.Warning ? Gold : Red);
                }
                if (current == tabs && d.Row == index && CanWrite(d) && focus == Focus.Source)
                    line.Box(baseX + d.Pixels(d.cursor), 1, 1, height - 2, White);
                line.Box(0, 0, 51, height, bg);
                if (changed.Any(r => r.Start <= end && r.Start + r.Length >= start)) line.Box(53, 1, 2, height - 2, Gold);
                string label = number.ToString();
                line.Write(label, Mathf.Max(0, 36 - Body.Width(label, Face.Small)), center, active ? White : Ink(0x92979b), Face.Small);
                if (d.snapshot ? session.SnapshotBreakpoint(d.path, number) : session.HasBreakpoint(d.path, number))
                    Dot(line, 12, center, Ink(0xe36d62));
                if (executing) line.Sign(37, center - 5, "00000100000/00000110000/00000111000/11111111100/11111111110/11111111111/11111111110/11111111100/00000111000/00000110000/00000100000", Gold);
                if (diagnostic != null) line.Write("!", 38, center, diagnostic.Warning ? Gold : Red, Face.Strong);
            }
            ScrollThumb(panel, max, d.scroll, n => d.scroll = n, height);
            DrawHorizontalScroll(panel, d, usable, maxPan);
        }

        // 水平方向保留固定行号栏。拖动滑块、点击轨道和 Shift + 滚轮使用同一偏移量。
        private int horizontalGrip;
        private void DrawHorizontalScroll(IdePanel panel, DocumentView d, int width, int max)
        {
            if (max <= 0) return;
            const int start = 56;
            int track = width - start - 10;
            int size = Mathf.Clamp(Mathf.RoundToInt((float)track * track / (track + max)), 25, track - 1);
            int head = start + Mathf.RoundToInt((track - size) * (d.pan / (float)max));
            var bar = panel.Row();
            bar.Box(start, panel.H - 8, track, 4, Panel);
            bar.Box(head, panel.H - 8, size, 4, Ink(0x55585b));
            Action<Vector2> seek = pos => d.pan = Mathf.RoundToInt(Mathf.Clamp01((pos.x - panel.X - start - horizontalGrip) / (track - size)) * max);
            var handle = Button(panel, start, panel.H - PanStrip, track, 8, () => seek(mouse), L("左右滚动 · Shift + 滚轮", "Pan · Shift + wheel"));
            handle.Down = () =>
            {
                int offset = (int)mouse.x - panel.X - head;
                horizontalGrip = offset >= 0 && offset < size ? offset : size / 2;
            };
            handle.Drag = seek;
            handle.Scroll = n => d.pan = Mathf.Clamp(d.pan + n * 30, 0, max);
        }

        private void ScrollThumb(IdePanel panel, int maximum, int first, Action<int> scroll, int step = 21)
        {
            if (maximum <= 0) return;
            int h = Mathf.Clamp(panel.H * panel.H / (panel.H + maximum * step), 15, panel.H);
            var bar = panel.Row();
            int edge = panel.W;
            bar.Box(edge - 5, Mathf.RoundToInt((panel.H - h) * (first / (float)maximum)), 4, h, Ink(0x494b4e));
            Action<Vector2> seek = pos => scroll(Mathf.RoundToInt(Mathf.Clamp01((pos.y - panel.Y - h * 0.5f) / Mathf.Max(1, panel.H - h)) * maximum));
            Button(panel, edge - 7, 0, 7, panel.H, () => seek(mouse)).Drag = seek;
        }

        private static void Highlight(PixelLine line, string value, int x, int y, int limit)
        {
            int pen = x * 2;
            for (Match m = Tokens.Match(value); m.Success && pen < limit * 2; m = m.NextMatch())
            {
                string word = m.Value;
                char c = word[0];
                Color32 ink = Text;
                bool comment = word.StartsWith("//", StringComparison.Ordinal) || word.StartsWith("/*", StringComparison.Ordinal);
                if (comment) ink = Ink(0x92a2ac);
                else if (c == '"' || c == '\'') ink = Ink(0xa6d6ff);
                else if (c == '#' || Keywords.Contains(word) || Types.Contains(word)) ink = Ink(0xff8580);
                else if (char.IsDigit(c)) ink = Ink(0x83c8ff);
                else if (m.Index + word.Length < value.Length && value[m.Index + word.Length] == '(' && char.IsLetter(c)) ink = Violet;

                int start = pen, n = 0;
                while (n < word.Length)
                {
                    int next = pen + line.Metrics.Advance2(word[n], Face.Code);
                    if (next > limit * 2) break;
                    pen = next;
                    n++;
                }
                if (pen > 0) line.WriteAt(n == word.Length ? word : word.Substring(0, n), start, y, ink, Face.Code);
                if (n < word.Length) break;
            }
        }

        private int HitCode(IdePanel p, DocumentView d, Vector2 cursor)
            => d.Hit(cursor.x - p.X, Mathf.Min(cursor.y - p.Y, CodeTop + CodePageRows(p, d) * CodeHeight - 1));

        private void ClickCode(IdePanel panel, Tabs tabs, DocumentView d)
        {
            current = tabs;
            focus = Focus.Source;
            int pos = HitCode(panel, d, mouse);
            if (mouse.x < panel.X + 24)
            {
                if (d.snapshot) session.ToggleSnapshotBreakpoint(d.path, d.LineAt(pos) + 1);
                else if (session.CanDebug) session.ToggleBreakpoint(d.path, d.LineAt(pos) + 1);
                return;
            }
            if (Control) { Jump(session.Definition(d.Word(pos))); return; }
            if (clicks >= 2)
            {
                if (!session.Editing) ToggleFull(Full.Source);
                else d.SelectWord(pos);
                return;
            }
            if (!CanWrite(d)) return;
            var region = session.At(d.path, pos);
            if (region == null || region.Kind != EditKind.Choice) return;
            BeginMenu();
            foreach (var option in region.Options)
                Item(option, () => Replace(d, region.Start, region.Length, option, EditAction.Replace));
        }

        private string CodeHint(IdePanel panel, Tabs tabs, DocumentView d, Vector2 pos)
        {
            int offset = HitCode(panel, d, pos);
            int line = d.LineAt(offset) + 1;
            if (!d.snapshot)
            {
                var diag = session.Diagnostics.FirstOrDefault(a => a.File == d.path && a.Line == line);
                if (diag != null) return session.DiagnosticText(diag);
            }
            if (pos.x < panel.X + 24) return L("切换事件断点", "Toggle event breakpoint");
            var hints = new List<string>();
            if (session.Editing && tabs == main && !d.snapshot)
            {
                var region = session.At(d.path, offset);
                if (region != null)
                {
                    string name = new[] { "只读", "点击替换", "片段输入", "单行编辑", "代码块编辑" }[(int)region.Kind];
                    int from = region.Start - d.starts[d.LineAt(region.Start)] + 1;
                    int to = region.Start + region.Length;
                    string extent = d.LineAt(region.Start) == d.LineAt(to) ?
                        L("  列 ", "  Col ") + from + " - " + Math.Max(from, from + region.Length - 1) :
                        L("  行 ", "  Lines ") + (d.LineAt(region.Start) + 1) + " - " + (d.LineAt(to) + 1);
                    hints.Add(L(name, region.Kind.ToString()) + extent);
                }
            }
            var symbol = d.Word(offset);
            if (symbol.Length != 0)
            {
                string hint = session.Hover(symbol);
                if (session.IsPaused && (!session.SnapshotChanged || d.snapshot) && session.Variables.TryGetValue(symbol, out var value))
                {
                    string prefix = session.VariableTypes.TryGetValue(symbol, out var type) ? type + " " : "";
                    hint = prefix + symbol + " = " + value;
                }
                if (!string.IsNullOrEmpty(hint) && (!session.SnapshotChanged || d.snapshot || !session.Variables.ContainsKey(symbol)))
                    hints.Add(hint);
            }
            return string.Join("\n", hints);
        }

        private static void Dot(PixelLine line, int x, int y, Color32 ink)
        {
            line.Box(x - 5, y - 3, 10, 6, ink);
            line.Box(x - 3, y - 5, 6, 10, ink);
            line.Box(x - 4, y - 4, 8, 8, ink);
            line.Box(x - 3, y - 3, 3, 1, Ink(0xfab889));
        }
    }
}
