/*
 * @Author: your name
 * @Description: 将独立像素图标绘入可复用的工作区行，图标位置与文字使用同一套坐标。
 * @Date: 2026-12-15 15:33:00
 */

using System;
using System.Collections.Generic;
using UnityEngine;

namespace Bogu.Ide.UnityUI
{
    public sealed partial class IdeView
    {
        [Header("蛇瞳主题 · 原尺寸独立图标")]
        public Texture2D[] icons = Array.Empty<Texture2D>();

        private struct IconSpan
        {
            internal int x, y, width;
            internal Color32 ink;
        }

        private readonly Dictionary<string, IconSpan[]> iconRows = new Dictionary<string, IconSpan[]>(StringComparer.Ordinal);

        // 将同色像素合并成短横线。每个窗口只读取一次图标，滚动、重新绑定和切换标签均复用缓存。
        private void CacheIcons()
        {
            foreach (var image in icons)
            {
                if (!image) continue;
                var spans = new List<IconSpan>();
                int w = image.width, h = image.height;
                var pixels = image.GetPixels32();
                for (int y = 0; y < h; y++)
                {
                    int offset = (h - y - 1) * w;
                    for (int x = 0; x < w;)
                    {
                        int begin = x;
                        var color = pixels[offset + x++];
                        if (color.a == 0) continue;
                        while (x < w && pixels[offset + x].Equals(color)) x++;
                        spans.Add(new IconSpan { x = begin - w / 2, y = y - h / 2, width = x - begin, ink = color });
                    }
                }
                iconRows[image.name] = spans.ToArray();
            }
        }

        private void Icon(PixelLine row, string key, int centerX, int centerY, Color32 ink)
        {
            if (iconRows.Count == 0) CacheIcons();
            if (!iconRows.TryGetValue(key, out var spans)) return;
            // 标题图标为彩色原画，其余图标使用白色蒙版，颜色随控件状态变化。
            bool original = key == "editor";
            foreach (var span in spans)
            {
                var tint = original ? span.ink : ink;
                if (!original && span.ink.a < 255) tint.a = (byte)(tint.a * span.ink.a / 255);
                row.Box(centerX + span.x, centerY + span.y, span.width, 1, tint);
            }
        }

        private void FileIcon(PixelLine line, string path, int x, int y)
        {
            if (path.EndsWith(".c", StringComparison.OrdinalIgnoreCase)) Icon(line, "file_c", x + 8, y, Ink(0x519aba));
            else if (path.EndsWith(".h", StringComparison.OrdinalIgnoreCase)) Icon(line, "file_h", x + 8, y, Ink(0xa88cc4));
            else if (path.EndsWith(".md", StringComparison.OrdinalIgnoreCase)) Icon(line, "readme", x + 8, y, Ink(0x6aabab));
            else if (path.EndsWith(".txt", StringComparison.OrdinalIgnoreCase)) Icon(line, "file_txt", x + 8, y, Dim);
            else Icon(line, "file", x + 8, y, Dim);
        }

        private void Arrow(PixelLine line, int x, int y, bool down, Color32? ink = null)
        {
            // 既有面包屑和折叠控件以笔画左上角定位，转换到图标中心。
            Icon(line, down ? "down" : "next", x + (down ? 5 : 2), y + (down ? 2 : 5), ink ?? Dim);
        }
    }
}
