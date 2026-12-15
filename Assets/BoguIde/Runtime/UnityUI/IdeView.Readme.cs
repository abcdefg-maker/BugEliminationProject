/*
 * @Author: your name
 * @Description: 只读说明的可选文本、折叠、目录及白名单资源。所有坐标映射回原始文档。
 * @Date: 2026-12-15 12:00:00
 */

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using UnityEngine;

namespace Bogu.Ide.UnityUI
{
    public sealed partial class IdeView
    {
        [Header("README 允许引用的图片和流程图")]
        public Texture2D[] figures;

        private static readonly Regex Inline = new Regex(@"(\[[^\]]+\]\([^)]+\)|\*\*[^*]+\*\*|\*[^*]+\*|\x60[^\x60]+\x60)",
            RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(60));

        private enum MarkdownStyle { Text, Heading, Code, InlineCode, Strong, Italic, Link, Table, Flow }

        // 字形的横坐标与源文档偏移分开保存，链接地址和标记不会占用可见列。
        private sealed class Segment
        {
            public int start, x, w, cellWidth;
            public string value, link;
            public MarkdownStyle style;
            public Face Face => style == MarkdownStyle.Code ? Face.Code : style == MarkdownStyle.Heading ? Face.Strong : Face.Small;
        }

        private sealed class Paragraph
        {
            public int line, y, h, level;
            public Texture2D texture;
            public bool rule, first = true, last = true;
            private readonly TextMetrics metrics;
            public readonly List<Segment> parts = new List<Segment>();

            internal Paragraph(TextMetrics metrics) { this.metrics = metrics; }

            internal int Add(int x, int offset, string value, MarkdownStyle style, string url = null, int cellWidth = 0)
            {
                var part = new Segment { x = x, start = offset, value = value, style = style, link = url };
                part.w = metrics.Width(value, part.Face);
                part.cellWidth = cellWidth;
                parts.Add(part);
                return x + part.w;
            }
        }

        private static int Heading(string text)
        {
            int n = 0;
            while (n < text.Length && text[n] == '#') n++;
            return n < text.Length && text[n] == ' ' ? n : 0;
        }

        // 列表续行从正文起笔。优先在句读和单词之间断行，避免句号单独落在下一行。
        private int HangingIndent(string text)
        {
            if (text.StartsWith("- ") || text.StartsWith("* ")) return Body.Width(text, 0, 2, Face.Small);
            int n = 0;
            while (n < text.Length && char.IsDigit(text[n])) n++;
            return n > 0 && n < 8 && n + 1 < text.Length && text[n] == '.' && text[n + 1] == ' ' ? Body.Width(text, 0, n + 2, Face.Small) : 0;
        }

        private static int WrapAt(string s, int first, int overflow)
        {
            int lower = first + Math.Max(3, (overflow - first) / 3);
            for (int i = overflow; i >= lower; i--)
            {
                char previous = s[i - 1];
                if (char.IsWhiteSpace(previous) || "，。；、！？：,;!?".IndexOf(previous) >= 0) return i;
            }
            if (overflow - first > 3 && "，。；、！？：,.?!)]）】".IndexOf(s[overflow]) >= 0) return overflow - 2;
            return overflow;
        }

        // 采用和 PixelLine 完全相同的半像素累加，字符中点决定光标落在哪一侧。
        private int HitBodyText(string text, Face face, float x)
        {
            int pen2 = 0;
            for (int i = 0; i < text.Length; i++)
            {
                if (char.IsLowSurrogate(text[i])) continue;
                int step2 = Body.Advance2(text[i], face);
                if (4 * x <= 2 * pen2 + step2) return i;
                pen2 += step2;
            }
            return text.Length;
        }

        // 每次至少在空行放入一个完整字符。保留 UTF-16 偏移，避免窄栏出现死循环或切断代理对。
        private int ReadmeEnd(string text, int first, int width, Face face, bool soft, bool empty = true)
        {
            int end = first, pen2 = 0;
            while (end < text.Length)
            {
                int next = pen2 + Body.Advance2(text[end], face);
                if (next > width * 2 && (!empty || end > first)) break;
                pen2 = next;
                end += char.IsSurrogatePair(text, end) ? 2 : 1;
            }
            if (soft && end < text.Length && end > first)
            {
                end = WrapAt(text, first, end);
                if (end > first && char.IsLowSurrogate(text[end])) end--;
                if (end == first && empty) end += char.IsSurrogatePair(text, first) ? 2 : 1;
            }
            return end;
        }

        private Paragraph ContinueReadme(List<Paragraph> blocks, Paragraph previous)
        {
            previous.last = false;
            blocks.Add(previous);
            return new Paragraph(Body) { line = previous.line, level = previous.level, first = false,
                y = previous.y + previous.h, h = previous.h };
        }

        // 保留单元格全文。列比窗格还宽时分组，每组高度以换行最多的单元格为准。
        private Paragraph ReadmeTable(List<Paragraph> blocks, Paragraph block, string text, int start, int width)
        {
            var cells = text.Trim('|').Split('|');
            if (cells.Any(cell => cell.Contains("---"))) { block.rule = true; return block; }
            int columns = Math.Min(cells.Length, Math.Max(1, width / (Body.Width("文", Face.Small) + 8)));
            int cellWidth = Math.Max(1, width / columns);
            int offset = text.StartsWith("|", StringComparison.Ordinal) ? 1 : 0;
            for (int first = 0; first < cells.Length; first += columns)
            {
                if (first > 0) block = ContinueReadme(blocks, block);
                int count = Math.Min(columns, cells.Length - first);
                var values = new string[count];
                var positions = new int[count];
                var from = new int[count];
                for (int c = 0; c < count; c++)
                {
                    string cell = cells[first + c];
                    values[c] = cell.Trim();
                    positions[c] = start + offset + cell.Length - cell.TrimStart().Length;
                    offset += cell.Length + 1;
                }
                bool more;
                do
                {
                    more = false;
                    for (int c = 0; c < count; c++)
                    {
                        int end = ReadmeEnd(values[c], from[c], cellWidth - 8, Face.Small, true);
                        block.Add(26 + c * cellWidth, positions[c] + from[c], values[c].Substring(from[c], end - from[c]),
                            MarkdownStyle.Table, cellWidth: cellWidth);
                        from[c] = end;
                        more |= end < values[c].Length;
                    }
                    if (more) block = ContinueReadme(blocks, block);
                } while (more);
            }
            return block;
        }

        private List<Paragraph> LayoutReadme(DocumentView d, int width, out int height)
        {
            int y = 9, hide = 0;
            bool code = false, flow = false;
            var blocks = new List<Paragraph>();
            for (int i = 0; i < d.starts.Length; i++)
            {
                string text = d.LineText(i);
                int start = d.starts[i];
                int level = code || flow ? 0 : Heading(text);
                if (hide != 0 && (level == 0 || level > hide)) continue;
                if (level > 0) hide = d.folded.Contains(i) ? level : 0;
                if (text.StartsWith("\u0060\u0060\u0060", StringComparison.Ordinal))
                {
                    if (code || flow) code = flow = false;
                    else if (text.Contains("flow")) flow = true;
                    else code = true;
                    continue;
                }
                if (text.Length == 0) { y += Body.Scale(5); continue; }
                int lineHeight = Body.Scale(level > 0 ? 29 : flow ? 34 : 22);
                var block = new Paragraph(Body) { line = i, level = level, y = y, h = Math.Max(1, lineHeight) };
                if (!code && text.StartsWith("![") && text.Contains("](") && text.EndsWith(")") && figures != null)
                {
                    string id = text.Substring(text.IndexOf("](", StringComparison.Ordinal) + 2).TrimEnd(')');
                    block.texture = figures.FirstOrDefault(t => t && t.name == id);
                }
                if (block.texture) block.h = Math.Max(1, Math.Min(Math.Min(180, block.texture.height * 2), width * block.texture.height / Math.Max(1, block.texture.width)));
                else if (level > 0 || code)
                {
                    bool title = level > 0;
                    int from = title ? level + 1 : 0;
                    while (from < text.Length)
                    {
                        int end = ReadmeEnd(text, from, width - (title ? 3 : 0), title ? Face.Strong : Face.Code, title);
                        block.Add(title ? 26 : 21, start + from, text.Substring(from, end - from),
                            title ? MarkdownStyle.Heading : MarkdownStyle.Code);
                        from = end;
                        if (from < text.Length) block = ContinueReadme(blocks, block);
                    }
                }
                else if (flow)
                {
                    int x = 22, offset = 0;
                    int gap = Body.Width("->", Face.Small) + 8;
                    foreach (var step in text.Split(new[] { "->" }, StringSplitOptions.None))
                    {
                        string s = step.Trim();
                        int position = start + offset + step.Length - step.TrimStart().Length;
                        offset += step.Length + 2;
                        for (int from = 0; from < s.Length;)
                        {
                            int end = ReadmeEnd(s, from, width - 14, Face.Small, true);
                            string chunk = s.Substring(from, end - from);
                            if (x > 22 && x + Body.Width(chunk, Face.Small) + 14 > width + 22)
                            {
                                block = ContinueReadme(blocks, block);
                                x = 22;
                            }
                            x = block.Add(x + 7, position + from, chunk, MarkdownStyle.Flow) + 7 + gap;
                            from = end;
                        }
                    }
                }
                else if (text.StartsWith("---") || text.StartsWith("***")) block.rule = true;
                else if (text.Contains("|")) block = ReadmeTable(blocks, block, text, start, width);
                else
                {
                    int x = 23, offset = 0;
                    int indent = Math.Min(HangingIndent(text), Math.Max(0, width - Body.Width("文", Face.Small)));
                    string[] pieces;
                    try { pieces = Inline.Split(text); }
                    catch (RegexMatchTimeoutException) { pieces = new[] { text }; }
                    foreach (string piece in pieces)
                    {
                        if (piece.Length == 0) continue;
                        bool link = piece.StartsWith("[") && piece.Contains("](") && piece.EndsWith(")");
                        bool inline = piece.StartsWith("\u0060") && piece.EndsWith("\u0060") && piece.Length > 1;
                        bool bold = piece.StartsWith("**") && piece.EndsWith("**") && piece.Length > 3;
                        bool italic = !bold && piece.StartsWith("*") && piece.EndsWith("*") && piece.Length > 1;
                        int skip = bold ? 2 : italic || inline || link ? 1 : 0;
                        string s = link ? piece.Substring(1, piece.IndexOf(']') - 1) : piece.Substring(skip, piece.Length - skip * 2);
                        string url = link ? piece.Substring(piece.IndexOf("](", StringComparison.Ordinal) + 2).TrimEnd(')') : null;
                        MarkdownStyle style = link ? MarkdownStyle.Link : inline ? MarkdownStyle.InlineCode :
                            bold ? MarkdownStyle.Strong : italic ? MarkdownStyle.Italic : MarkdownStyle.Text;
                        for (int from = 0; from < s.Length;)
                        {
                            int cut = ReadmeEnd(s, from, width + 23 - x, Face.Small, true, block.parts.Count == 0);
                            if (cut > from)
                                x = block.Add(x, start + offset + skip + from, s.Substring(from, cut - from), style, url);
                            from = cut;
                            if (from < s.Length)
                            {
                                block = ContinueReadme(blocks, block);
                                x = 23 + indent;
                            }
                        }
                        offset += piece.Length;
                    }
                }
                blocks.Add(block);
                y = block.y + block.h;
            }
            height = y + 12;
            return blocks;
        }

        private int ReadmePosition(IdePanel panel, DocumentView d, List<Paragraph> blocks, Vector2 mouse)
        {
            float x = mouse.x - panel.X, y = mouse.y - panel.Y + d.scroll;
            foreach (var block in blocks)
            {
                if (block.y + block.h <= y) continue;
                foreach (var part in block.parts)
                {
                    if (part.x + Math.Max(part.cellWidth - 5, part.w) < x) continue;
                    int index = HitBodyText(part.value, part.Face, x - part.x);
                    return Mathf.Min(d.text.Length, part.start + index);
                }
                var last = block.parts.LastOrDefault();
                return last == null ? d.starts[block.line] : Mathf.Min(d.text.Length, last.start + last.value.Length);
            }
            return d.text.Length;
        }

        private void DrawReadme(IdePanel p, Tabs tabs, DocumentView d)
        {
            int width = Math.Max(1, p.W - 23 - 22);
            if (d.revealReadme)
            {
                // 只展开目标所在的祖先标题。
                int boundary = int.MaxValue;
                for (int n = d.Row; n >= 0; n--)
                {
                    int level = Heading(d.LineText(n));
                    if (level > 0 && level < boundary) { d.folded.Remove(n); boundary = level; }
                }
            }
            var blocks = LayoutReadme(d, width, out int height);
            if (d.revealReadme)
            {
                d.revealReadme = false;
                var selected = blocks.FirstOrDefault(b => b.line == d.Row && b.parts.Any(t => t.start <= d.cursor && t.start + t.value.Length >= d.cursor))
                    ?? blocks.FirstOrDefault(b => b.line == d.Row);
                if (selected != null && (selected.y < d.scroll || selected.y + selected.h > d.scroll + p.H))
                    d.scroll = selected.y - p.H / 3;
            }
            int max = Math.Max(0, height - p.H);
            d.scroll = Mathf.Clamp(d.scroll, 0, max);
            var target = Button(p, 0, 0, p.W, p.H, () =>
            {
                current = tabs;
                focus = Focus.Source;
                if (clicks >= 2 && !session.Editing) ToggleFull(Full.Source);
            });
            target.Down = () =>
            {
                current = tabs;
                focus = Focus.Source;
                d.cursor = ReadmePosition(p, d, blocks, mouse);
                if (!Shift) d.anchor = d.cursor;
            };
            target.Drag = pos =>
            {
                d.cursor = ReadmePosition(p, d, blocks, pos);
                if (pos.y < p.Y) d.scroll -= Body.Scale(22);
                else if (pos.y > p.Y + p.H) d.scroll += Body.Scale(22);
            };
            target.Scroll = n => d.scroll += n * Body.Scale(45);
            foreach (var block in blocks)
            {
                int topY = block.y - d.scroll;
                if (topY + block.h <= 0 || topY >= p.H) continue;
                if (!block.texture && topY >= 0 && topY + block.h > p.H) continue;
                var row = p.Row(topY, block.h);
                row.Metrics = Body;
                if (block.texture && row.figure)
                {
                    var figure = row.figure;
                    figure.gameObject.SetActive(true);
                    figure.texture = block.texture;
                    IdePanel.Place(figure.rectTransform, 22, 0, block.h * block.texture.width / (float)block.texture.height, block.h);
                    continue;
                }
                int center = block.h / 2;
                if (block.rule) { row.Box(22, center, width, 1, Faint); continue; }
                if (block.level > 0)
                {
                    if (block.first)
                    {
                        Icon(row, d.folded.Contains(block.line) ? "next" : "down", 13, center, Cyan);
                        Button(p, 0, topY, 24, block.h, () => { if (!d.folded.Remove(block.line)) d.folded.Add(block.line); },
                            L("展开 / 折叠", "Toggle section"));
                    }
                    if (block.last) row.Box(22, block.h - 2, width, 1, Faint);
                }
                foreach (var part in block.parts)
                {
                    int x = part.x;
                    if (part.style == MarkdownStyle.Code) row.Box(16, 0, width + 8, block.h, Panel);
                    if (part.style == MarkdownStyle.InlineCode) row.Box(x, 1, part.w, block.h - 2, Panel);
                    if (part.style == MarkdownStyle.Table) row.Box(x - 5, 0, 1, block.h, Faint);
                    if (part.style == MarkdownStyle.Flow)
                    {
                        if (x > 29) row.Write("->", x - 11 - Body.Width("->", Face.Small), center, Dim, Face.Small);
                        int pad = Body.Scale(5);
                        row.Box(x - 7, pad, part.w + 14, block.h - 2 * pad, Shade);
                    }
                    if (d.Count > 0 && d.Start < part.start + part.value.Length && d.End > part.start)
                    {
                        int l = Math.Max(0, d.Start - part.start), r = Math.Min(part.value.Length, d.End - part.start);
                        int a = Body.Width(part.value, 0, l, part.Face);
                        int b = Body.Width(part.value, 0, r, part.Face);
                        int selectionHeight = Body.Scale(20);
                        row.Box(x + a, center - selectionHeight / 2, b - a, selectionHeight, Ink(0x365477));
                    }
                    if (part.style == MarkdownStyle.Code) Highlight(row, part.value, x, center, p.W - 12);
                    else
                    {
                        var ink = part.style == MarkdownStyle.Link ? Cyan : part.style == MarkdownStyle.InlineCode ? Gold :
                            block.level == 1 ? Cream : block.level > 1 ? Cyan : Text;
                        row.Write(part.value, x, center, ink, part.Face, part.style == MarkdownStyle.Strong, part.style == MarkdownStyle.Italic);
                    }
                    if (part.link != null)
                    {
                        row.Box(x, block.h - 2, part.w, 1, Cyan);
                        var link = Button(p, x, topY, part.w, block.h, () => FollowLink(d, part.link), part.link);
                        link.Down = target.Down;
                        link.Drag = target.Drag;
                    }
                }
            }
            // README 以逻辑像素保存滚动位置，不再乘一次正文行高。
            ScrollThumb(p, max, d.scroll, n => d.scroll = n, 1);
        }

        private void FollowLink(DocumentView d, string url)
        {
            if (session.Files.Contains(url)) Activate(main, url);
            else if (url.StartsWith("#"))
            {
                for (int i = 0; i < d.starts.Length; i++)
                {
                    string text = d.LineText(i);
                    int n = Heading(text);
                    if (n == 0) continue;
                    string slug = text.Substring(n + 1).Trim().Replace(' ', '-');
                    if (!string.Equals(slug, url.Substring(1).Replace(' ', '-'), StringComparison.OrdinalIgnoreCase)) continue;
                    d.cursor = d.anchor = d.starts[i];
                    d.revealReadme = true;
                    return;
                }
            }
            else Jump(session.Definition(url));
        }
    }
}
