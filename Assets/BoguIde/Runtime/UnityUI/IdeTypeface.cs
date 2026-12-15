/*
 * @Author: your name
 * @Description: 按双倍像素密度构建工作区字图，保留原有逻辑列宽。
 * @Date: 2026-12-15 12:00:00
 */

using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace Bogu.Ide.UnityUI
{
    public enum Face { Normal, Small, Strong, Code, Chinese }

    public sealed class IdeTypeface : ScriptableObject
    {
        public TextAsset glyphs;
        public Font fallback;

        public struct Glyph
        {
            // 字形的偏移量和尺寸均为点阵原生像素。
            public int left, top, width, height;
            public Rect uv;
        }

        private const int Size = 2048;
        internal const float UnitsPerPixel = 0.5f;
        // 首个字格专供色块和图标使用，双线性采样不会读到字形。
        internal static readonly Vector2 SolidUv = new Vector2(1f / Size, 1f / Size);
        private Texture2D texture;
        private readonly Dictionary<int, Glyph> lookup = new Dictionary<int, Glyph>();

        public Texture2D Atlas
        {
            get
            {
                if (!texture && glyphs) Build();
                return texture;
            }
        }

        public bool Lookup(char c, Face face, out Glyph glyph)
        {
            if (!texture && glyphs) Build();
            return lookup.TryGetValue((int)(c > 126 ? Face.Chinese : face) * 65536 + c, out glyph);
        }

        // 中文标点与汉字占 16 像素，代码和界面各自使用固定的 ASCII 字宽。
        public static int Advance(char c, Face face)
        {
            if (char.IsLowSurrogate(c)) return 0;
            if (face == Face.Small && (c == '。' || c == '、')) return 6;
            if (c > 126) return 16;
            int width = face == Face.Normal ? 9 : face == Face.Small ? 8 : 10;
            return c == '\t' ? 4 * width : width;
        }

        public static int Width(string text, Face face = Face.Normal)
        {
            int w = 0;
            if (text != null) foreach (char c in text) w += Advance(c, face);
            return w;
        }

        private void Build()
        {
            lookup.Clear();
            texture = new Texture2D(Size, Size, TextureFormat.Alpha8, false)
            {
                name = "Bogu IDE Glyphs", hideFlags = HideFlags.HideAndDontSave,
                filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp
            };
            var pixels = new byte[Size * Size];
            pixels[0] = pixels[1] = pixels[Size] = pixels[Size + 1] = 255;
            using (var stream = new MemoryStream(glyphs.bytes))
            using (var reader = new BinaryReader(stream))
            {
                // 每行按最高字形排布，较高的括号和标点仍保留完整的原生字面。
                int x = 3, y = 1, rowHeight = 0;
                while (stream.Position < stream.Length)
                {
                    int key = reader.ReadUInt16() + reader.ReadByte() * 65536;
                    var g = new Glyph { width = reader.ReadByte(), left = reader.ReadSByte(),
                        top = reader.ReadSByte(), height = reader.ReadByte() };
                    // 各字形四周至少一个透明像素，分数缩放时也能隔离相邻字格。
                    if (x + g.width >= Size)
                    {
                        x = 1;
                        y += rowHeight + 2;
                        rowHeight = 0;
                    }
                    if (g.width < 1 || g.width > 32 || g.height < 1 || y + g.height >= Size)
                        throw new InvalidDataException("Invalid workspace glyph bounds.");
                    g.uv = new Rect(x / (float)Size, y / (float)Size, g.width / (float)Size, g.height / (float)Size);
                    lookup.Add(key, g);
                    for (int j = g.height - 1; j >= 0; j--)
                    {
                        uint bits = reader.ReadUInt32();
                        for (int i = 0; bits != 0 && i < g.width; bits >>= 1, i++)
                            if ((bits & 1) != 0) pixels[x + i + (y + j) * Size] = 255;
                    }
                    x += g.width + 2;
                    rowHeight = Mathf.Max(rowHeight, g.height);
                }
            }
            texture.LoadRawTextureData(pixels);
            texture.Apply(false, true);
        }

        private void OnDisable()
        {
            if (texture)
            {
                if (Application.isPlaying) Destroy(texture);
                else DestroyImmediate(texture);
            }
            lookup.Clear();
        }
    }
}
