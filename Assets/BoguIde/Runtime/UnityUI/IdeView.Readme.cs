/*
 * @Author: your name
 * @Description: 只读说明的白名单排版。链接限本项目，图片、流程图仅引用已配置的预制素材。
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

        private sealed class Paragraph
        {
            public int line, level, y, h;
            public string text;
            public bool code, flow;
            public Texture2D texture;
        }

        private void DrawReadme(IdePanel p, Tabs tabs, DocumentView d)
        {
            int y = 9, hide = 0;
            bool code = false, flow = false;
            var blocks = new List<Paragraph>();
            int width = p.W - 45;
            for (int i = 0; i < d.starts.Length; i++)
            {
                string text = d.LineText(i);
                int level = code || flow ? 0 : text.TakeWhile(c => c == '#').Count();
                if (hide != 0 && (level == 0 || level > hide)) continue;
                if (level > 0) hide = d.folded.Contains(i) ? level : 0;
                if (text.StartsWith("\u0060\u0060\u0060"))
                {
                    if (code || flow) code = flow = false;
                    else if (text.Contains("flow")) flow = true;
                    else code = true;
                    continue;
                }
                if (text.Length == 0) { y += 5; continue; }
                Texture2D texture = null;
                if (text.StartsWith("![") && text.Contains("](") && text.EndsWith(")") && figures != null)
                {
                    string id = text.Substring(text.IndexOf("](", StringComparison.Ordinal) + 2).TrimEnd(')');
                    texture = figures.FirstOrDefault(t => t && t.name == id);
                }
                int h = texture ? Math.Min(180, width * texture.height / Math.Max(1, texture.width)) :
                    level > 0 ? 29 : flow ? 34 : 22;
                var lines = code || flow || level > 0 || texture || text.Contains("|") ? new List<string> { text } : Wrap(text, width);
                foreach (var line in lines)
                {
                    blocks.Add(new Paragraph { line = i, level = level, y = y, h = h, text = line, code = code, flow = flow, texture = texture });
                    y += h;
                }
            }
            int max = Math.Max(0, y + 12 - p.H);
            d.scroll = Mathf.Clamp(d.scroll, 0, max);
            var target = Button(p, 0, 0, p.W, p.H, () =>
            {
                current = tabs;
                focus = Focus.Source;
                if (clicks >= 2 && !session.Editing) ToggleFull(Full.Source);
            });
            target.Scroll = n => d.scroll += n * 45;
            foreach (var block in blocks)
            {
                int topY = block.y - d.scroll;
                if (topY + block.h <= 0 || topY > p.H) continue;
                var row = p.Row(topY, block.h);
                string text = block.text;
                if (block.texture && row.figure)
                {
                    var figure = row.figure;
                    figure.gameObject.SetActive(true);
                    figure.texture = block.texture;
                    IdePanel.Place(figure.rectTransform, 22, 0, block.h * block.texture.width / (float)block.texture.height, block.h);
                }
                else if (block.level > 0)
                {
                    Arrow(row, 10, 11, !d.folded.Contains(block.line), Cyan);
                    row.Write(text.TrimStart('#', ' '), 26, 14, block.level == 1 ? Cream : Cyan, Face.Strong);
                    row.Box(22, 27, width, 1, Faint);
                    Button(p, 0, topY, p.W, block.h, () => { if (!d.folded.Remove(block.line)) d.folded.Add(block.line); });
                }
                else if (block.code)
                {
                    row.Box(16, 0, width + 8, 22, Panel);
                    Highlight(row, text, 21, 11, p.W - 12);
                }
                else if (block.flow)
                {
                    int x = 16;
                    foreach (var step in text.Split(new[] { "->" }, StringSplitOptions.RemoveEmptyEntries))
                    {
                        int w = IdeTypeface.Width(step.Trim(), Face.Small) + 14;
                        if (x > 16) row.Write("->", x - 20, 16, Dim, Face.Small);
                        row.Box(x, 4, w, 24, Shade);
                        row.Write(step.Trim(), x + 7, 16, White, Face.Small);
                        x += w + 24;
                    }
                }
                else if (text.StartsWith("---") || text.StartsWith("***")) row.Box(22, 11, width, 1, Faint);
                else if (text.Contains("|"))
                {
                    var cells = text.Trim('|').Split('|');
                    int w = width / cells.Length;
                    for (int i = 0; i < cells.Length; i++)
                    {
                        row.Box(21 + i * w, 0, 1, 22, Faint);
                        if (cells[i].Contains("---")) row.Box(21 + i * w, 10, w, 1, Faint);
                        else row.Write(Fit(cells[i].Trim(), w - 8, Face.Small), 26 + i * w, 11, Text, Face.Small);
                    }
                }
                else
                {
                    int x = 23;
                    string[] pieces;
                    try { pieces = Inline.Split(text); }
                    catch (RegexMatchTimeoutException) { pieces = new[] { text }; }
                    foreach (string piece in pieces)
                    {
                        bool link = piece.StartsWith("[") && piece.Contains("](") && piece.EndsWith(")");
                        bool inlineCode = piece.StartsWith("\u0060");
                        bool bold = piece.StartsWith("**"), italic = !bold && piece.StartsWith("*");
                        var s = link ? piece.Substring(1, piece.IndexOf(']') - 1) :
                            bold || italic || inlineCode ? piece.Trim('*', '\u0060') : piece;
                        int x0 = x;
                        if (inlineCode) row.Box(x, 1, IdeTypeface.Width(s, Face.Small), 20, Panel);
                        x = row.Write(s, x, 11, link ? Cyan : inlineCode ? Gold : Text, Face.Small, bold, italic);
                        if (!link) continue;
                        string url = piece.Substring(piece.IndexOf("](", StringComparison.Ordinal) + 2).TrimEnd(')');
                        row.Box(x0, 20, x - x0, 1, Cyan);
                        Button(p, x0, topY, x - x0, 21, () =>
                        {
                            if (session.Files.Contains(url)) Activate(main, url);
                            else if (url.StartsWith("#"))
                            {
                                var section = blocks.FirstOrDefault(t => t.level > 0 && t.text.TrimStart('#', ' ') == url.Substring(1));
                                if (section != null) d.scroll = section.y;
                            }
                            else Jump(session.Definition(url));
                        }, url);
                    }
                }
            }
            ScrollThumb(p, max, d.scroll, n => d.scroll = n);
        }
    }
}
