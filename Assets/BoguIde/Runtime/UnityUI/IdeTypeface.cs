/*
 * @Author: your name
 * @Description: 从拼装预览的点阵表构建只读字图，补字交给项目内的 ipix。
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
            public int left, top, height;
            public Rect uv;
        }

        private const int Size = 512;
        private const int Cell = 20;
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
                filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp
            };
            var pixels = new byte[Size * Size];
            pixels[0] = 255;
            using (var stream = new MemoryStream(glyphs.bytes))
            using (var reader = new BinaryReader(stream))
            {
                while (stream.Position < stream.Length)
                {
                    int key = reader.ReadUInt16() + reader.ReadByte() * 65536;
                    reader.ReadSByte();
                    var g = new Glyph { left = reader.ReadSByte(), top = reader.ReadSByte(), height = reader.ReadByte() };
                    int n = lookup.Count + 1, x = n % (Size / Cell) * Cell, y = n / (Size / Cell) * Cell;
                    g.uv = new Rect(x / (float)Size, y / (float)Size, 18f / Size, g.height / (float)Size);
                    lookup.Add(key, g);
                    for (int j = g.height - 1; j >= 0; j--)
                    {
                        uint bits = reader.ReadUInt32();
                        for (int i = 0; bits != 0; bits >>= 1, i++)
                            if ((bits & 1) != 0) pixels[x + i + (y + j) * Size] = 255;
                    }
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
