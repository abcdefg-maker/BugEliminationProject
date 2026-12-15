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
            public int start, x, w;
            public string value, link;
            public MarkdownStyle style;
            public Face Face => style == MarkdownStyle.Code ? Face.Code : style == MarkdownStyle.Heading ? Face.Strong : Face.Small;
        }

        private sealed class Paragraph
        {
            public int line, y, h, level;
            public Texture2D texture;
            public bool rule;
            public readonly List<Segment> parts = new List<Segment>();

            internal void Add(int x, int offset, string value, MarkdownStyle style, string url = null)
            {
                var part = new Segment { x = x, start = offset, value = value, style = style, link = url };
                part.w = IdeTypeface.Width(value, part.Face);
                parts.Add(part);
            }
        }

        private static int Heading(string text)
        {
            int n = 0;
            while (n < text.Length && text[n] == '#') n++;
            return n < text.Length && text[n] == ' ' ? n : 0;
        }

        // 列表续行从正文起笔。优先在句读和单词之间断行，避免句号单独落在下一行。
        private static int HangingIndent(string text)
        {
            if (text.StartsWith("- ") || text.StartsWith("* ")) return 16;
            int n = 0;
            while (n < text.Length && char.IsDigit(text[n])) n++;
            return n > 0 && n < 8 && n + 1 < text.Length && text[n] == '.' && text[n + 1] == ' ' ? (n + 2) * 8 : 0;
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
                if (text.Length == 0) { y += 5; continue; }
                var block = new Paragraph { line = i, level = level, y = y, h = level > 0 ? 29 : flow ? 34 : 22 };
                if (!code && text.StartsWith("![") && text.Contains("](") && text.EndsWith(")") && figures != null)
                {
                    string id = text.Substring(text.IndexOf("](", StringComparison.Ordinal) + 2).TrimEnd(')');
                    block.texture = figures.FirstOrDefault(t => t && t.name == id);
                }
                if (block.texture) block.h = Math.Max(1, Math.Min(Math.Min(180, block.texture.height * 2), width * block.texture.height / Math.Max(1, block.texture.width)));
                else if (level > 0)
                {
                    string name = text.Substring(level + 1);
                    block.Add(26, start + level + 1, Fit(name, width, Face.Strong), MarkdownStyle.Heading);
                }
                else if (code)
                {
                    int offset = 0;
                    foreach (var chunk in Wrap(text, width * 4 / 5))
                    {
                        if (block.parts.Count > 0)
                        {
                            blocks.Add(block);
                            y += block.h;
                            block = new Paragraph { line = i, y = y, h = 22 };
                        }
                        block.Add(21, start + offset, chunk, MarkdownStyle.Code);
                        offset += chunk.Length;
                    }
                }
                else if (flow)
                {
                    int x = 22, offset = 0;
                    foreach (var step in text.Split(new[] { "->" }, StringSplitOptions.RemoveEmptyEntries))
                    {
                        string s = Fit(step.Trim(), width - 12, Face.Small);
                        int w = IdeTypeface.Width(s, Face.Small) + 14;
                        if (x > 22 && x + w > width + 22)
                        {
                            blocks.Add(block);
                            y += block.h;
                            block = new Paragraph { line = i, y = y, h = 34 };
                            x = 22;
                        }
                        block.Add(x + 7, start + offset + step.Length - step.TrimStart().Length, s, MarkdownStyle.Flow);
                        offset += step.Length + 2;
                        x += w + 24;
                    }
                }
                else if (text.StartsWith("---") || text.StartsWith("***")) block.rule = true;
                else if (text.Contains("|"))
                {
                    var cells = text.Trim('|').Split('|');
                    int w = width / cells.Length, offset = text.StartsWith("|") ? 1 : 0;
                    for (int c = 0; c < cells.Length && w > 0; c++)
                    {
                        if (cells[c].Contains("---")) { block.rule = true; break; }
                        string value = Fit(cells[c].Trim(), w - 8, Face.Small);
                        block.Add(26 + c * w, start + offset + cells[c].Length - cells[c].TrimStart().Length, value, MarkdownStyle.Table);
                        offset += cells[c].Length + 1;
                    }
                }
                else
                {
                    int x = 23, offset = 0;
                    int continuation = 23 + HangingIndent(text);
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
                        int from = 0, pen = x;
                        for (int j = 0; j < s.Length; j++)
                        {
                            int next = IdeTypeface.Advance(s[j], Face.Small);
                            if (pen + next > width + 23)
                            {
                                int cut = WrapAt(s, from, j);
                                if (cut > from) block.Add(x, start + offset + skip + from, s.Substring(from, cut - from), style, url);
                                blocks.Add(block);
                                y += block.h;
                                block = new Paragraph { line = i, y = y, h = 22 };
                                x = pen = continuation;
                                from = cut;
                                j = cut - 1;
                                continue;
                            }
                            pen += next;
                        }
                        if (s.Length > from) block.Add(x, start + offset + skip + from, s.Substring(from), style, url);
                        x = pen;
                        offset += piece.Length;
                    }
                }
                blocks.Add(block);
                y += block.h;
            }
            height = y + 12;
            return blocks;
        }

        private static int ReadmePosition(IdePanel panel, DocumentView d, List<Paragraph> blocks, Vector2 mouse)
        {
            int x = (int)mouse.x - panel.X, y = (int)mouse.y - panel.Y + d.scroll;
            foreach (var block in blocks)
            {
                if (block.y + block.h <= y) continue;
                foreach (var part in block.parts)
                {
                    if (part.x + part.w < x) continue;
                    int pen = part.x;
                    for (int i = 0; i < part.value.Length; i++)
                    {
                        int step = IdeTypeface.Advance(part.value[i], part.Face);
                        if (pen + step / 2 >= x) return Mathf.Min(d.text.Length, part.start + i);
                        pen += step;
                    }
                    return Mathf.Min(d.text.Length, part.start + part.value.Length);
                }
                var last = block.parts.LastOrDefault();
                return last == null ? d.starts[block.line] : Mathf.Min(d.text.Length, last.start + last.value.Length);
            }
            return d.text.Length;
        }

        private void DrawReadme(IdePanel p, Tabs tabs, DocumentView d)
        {
            int width = p.W - 23 - (p.X + p.W == Right ? 48 : 22);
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
                var selected = blocks.FirstOrDefault(b => b.line == d.Row && b.parts.Any(t => t.start + t.value.Length >= d.cursor))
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
                if (pos.y < p.Y) d.scroll -= 22;
                else if (pos.y > p.Y + p.H) d.scroll += 22;
            };
            target.Scroll = n => d.scroll += n * 45;
            foreach (var block in blocks)
            {
                int topY = block.y - d.scroll;
                if (topY + block.h <= 0 || topY > p.H) continue;
                var row = p.Row(topY, block.h);
                if (block.texture && row.figure)
                {
                    var figure = row.figure;
                    figure.gameObject.SetActive(true);
                    figure.texture = block.texture;
                    IdePanel.Place(figure.rectTransform, 22, 0, block.h * block.texture.width / (float)block.texture.height, block.h);
                    continue;
                }
                if (block.rule) { row.Box(22, 11, width, 1, Faint); continue; }
                if (block.level > 0)
                {
                    Arrow(row, 10, 11, !d.folded.Contains(block.line), Cyan);
                    row.Box(22, 27, width, 1, Faint);
                    Button(p, 0, topY, 24, block.h, () => { if (!d.folded.Remove(block.line)) d.folded.Add(block.line); },
                        L("展开 / 折叠", "Toggle section"));
                }
                foreach (var part in block.parts)
                {
                    int x = part.x, center = block.h / 2;
                    if (part.style == MarkdownStyle.Code) row.Box(16, 0, width + 8, 22, Panel);
                    if (part.style == MarkdownStyle.InlineCode) row.Box(x, 1, part.w, 20, Panel);
                    if (part.style == MarkdownStyle.Table) row.Box(x - 5, 0, 1, 22, Faint);
                    if (part.style == MarkdownStyle.Flow)
                    {
                        if (x > 29) row.Write("->", x - 27, center, Dim, Face.Small);
                        row.Box(x - 7, 4, part.w + 14, 24, Shade);
                    }
                    if (d.Count > 0 && d.Start < part.start + part.value.Length && d.End > part.start)
                    {
                        int l = Math.Max(0, d.Start - part.start), r = Math.Min(part.value.Length, d.End - part.start);
                        int a = IdeTypeface.Width(part.value.Substring(0, l), part.Face);
                        int b = IdeTypeface.Width(part.value.Substring(l, r - l), part.Face);
                        row.Box(x + a, center - 10, b, 20, Ink(0x365477));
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
                        row.Box(x, 20, part.w, 1, Cyan);
                        var link = Button(p, x, topY, part.w, 21, () => FollowLink(d, part.link), part.link);
                        link.Down = target.Down;
                        link.Drag = target.Drag;
                    }
                }
            }
            ScrollThumb(p, max, d.scroll, n => d.scroll = n);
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
