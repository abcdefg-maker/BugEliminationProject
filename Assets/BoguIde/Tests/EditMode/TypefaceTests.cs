/*
 * @Author: your name
 * @Description: 检查交付字图的实际覆盖、双倍点阵、采样边界与工作区原有的文字定位
 * @Date: 2026-12-15 14:36:40
 */
#if UNITY_EDITOR
using System.Reflection;
using Bogu.Ide.Core;
using Bogu.Ide.UnityUI;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

namespace Bogu.Ide.Tests.Editor
{
    public sealed class TypefaceTests
    {
        private const int Size = 2048;
        private static readonly Face[] Faces = { Face.Normal, Face.Small, Face.Strong, Face.Code };
        private IdeTypeface font;

        [SetUp]
        public void LoadDeliveredAsset()
        {
            font = AssetDatabase.LoadAssetAtPath<IdeTypeface>("Assets/BoguIde/Art/IdeTypeface.asset");
            Assert.IsNotNull(font);
            Assert.IsNotNull(font.glyphs);
            Assert.IsNotNull(font.Atlas);
        }

        [TestCase(Face.Normal, 9)]
        [TestCase(Face.Small, 8)]
        [TestCase(Face.Strong, 10)]
        [TestCase(Face.Code, 10)]
        public void PrintableAsciiAndMixedLinesRetainOriginalAdvances(Face face, int width)
        {
            // 空格只参与排版，无需占用图集。
            for (int c = 32; c <= 126; ++c)
            {
                Assert.AreEqual(width, IdeTypeface.Advance((char)c, face));
                if (c == 32) continue;
                Assert.IsTrue(font.Lookup((char)c, face, out var g), $"Missing {face} U+{c:X4}");
                Assert.Greater(g.width, 0);
                Assert.Greater(g.height, 0);
            }
            Assert.AreEqual(4 * width, IdeTypeface.Advance('\t', face));
            Assert.AreEqual(16, IdeTypeface.Advance('档', face));
            Assert.AreEqual(0, IdeTypeface.Advance('\uDC00', face));
            Assert.AreEqual(7 * width + 32 + (face == Face.Small ? 12 : 32),
                IdeTypeface.Width("i=0\t档案。、", face));
        }

        [Test]
        public void LabelsSymbolsAndDemoCommentsUseTheAtlasWithoutFallback()
        {
            string labels = "文件编辑选择查看运行帮助资源管理器阅读调试断点暂停继续停止单步" +
                "图形终端控制台测试用例提交结果首尾漏印，。、·×●…→▼";
            foreach (var doc in DemoProject.Create().Documents)
                foreach (var piece in doc.Parts) labels += piece.Text;
            foreach (char c in labels)
            {
                if (c <= 126) continue;
                Assert.IsTrue(font.Lookup(c, Face.Normal, out var normal), $"Missing U+{(int)c:X4} {c}");
                foreach (var face in Faces)
                {
                    Assert.IsTrue(font.Lookup(c, face, out var g));
                    Assert.AreEqual(normal.uv, g.uv);
                }
            }
        }

        [Test]
        public void AllGlyphRectanglesStayInsideAtlasAndDoNotSharePixels()
        {
            var atlas = font.Atlas;
            Assert.AreEqual(Size, atlas.width);
            Assert.AreEqual(Size, atlas.height);
            Assert.AreEqual(FilterMode.Bilinear, atlas.filterMode);
            Assert.AreEqual(TextureWrapMode.Clamp, atlas.wrapMode);
            Assert.AreEqual(1, atlas.mipmapCount);
            var used = new bool[Size * Size];
            used[0] = used[1] = used[Size] = used[Size + 1] = true;
            int count = 0;
            void Visit(char c, Face face)
            {
                if (!font.Lookup(c, face, out var g)) return;
                int x = Mathf.RoundToInt(g.uv.xMin * Size);
                int y = Mathf.RoundToInt(g.uv.yMin * Size);
                if (x < 0 || y < 0 || g.width <= 0 || g.height <= 0 ||
                    x + g.width > Size || y + g.height > Size ||
                    g.uv.xMin * Size != x || g.uv.yMin * Size != y ||
                    g.uv.width * Size != g.width || g.uv.height * Size != g.height)
                    Assert.Fail($"Invalid atlas rectangle for {face} U+{(int)c:X4} at {x},{y}");
                for (int j = y; j < y + g.height; ++j)
                    for (int i = x; i < x + g.width; ++i)
                    {
                        int p = i + j * Size;
                        if (used[p]) Assert.Fail($"Overlapping glyph {face} U+{(int)c:X4} at {i},{j}");
                        used[p] = true;
                    }
                ++count;
            }
            foreach (var face in Faces)
                for (int i = 33; i <= 126; ++i) Visit((char)i, face);
            // 中文与符号共用一个索引，只统计一次。
            for (int i = 127; i <= char.MaxValue; ++i) Visit((char)i, Face.Normal);
            Assert.GreaterOrEqual(count, 1800);
            TestContext.WriteLine($"Validated {count} isolated rectangles on the {Size} pixel atlas.");
        }

        [Test]
        public void RealPixelLineMeshHalvesNativePixelsAndPreservesTheSolidTexel()
        {
            var obj = new GameObject("Typeface QA", typeof(RectTransform), typeof(CanvasRenderer), typeof(PixelLine));
            try
            {
                var line = obj.GetComponent<PixelLine>();
                line.typeface = font;
                // 保留原始标准排版与原生点阵一一对应的坐标检查。
                line.Metrics = new TextMetrics(100, false);
                line.rectTransform.sizeDelta = new Vector2(240, 48);
                line.Box(0, 0, 240, 1, Color.white);
                Assert.AreEqual(36, line.Write("M档", 10, 17, Color.white, Face.Code));
                // 调用实际网格生成逻辑，使无图形设备的编辑器也能核对每个顶点。
                var draw = typeof(PixelLine).GetMethod("OnPopulateMesh", BindingFlags.NonPublic |
                    BindingFlags.Instance, null, new[] { typeof(VertexHelper) }, null);
                Assert.IsNotNull(draw);
                using (var mesh = new VertexHelper())
                {
                    draw.Invoke(line, new object[] { mesh });
                    Assert.AreEqual(12, mesh.currentVertCount);
                    UIVertex v = default;
                    mesh.PopulateUIVertex(ref v, 0);
                    Assert.AreEqual(1f / Size, v.uv0.x);
                    Assert.AreEqual(1f / Size, v.uv0.y);
                    foreach (char c in "M档")
                    {
                        Assert.IsTrue(font.Lookup(c, Face.Code, out var g));
                        int first = c == 'M' ? 4 : 8;
                        mesh.PopulateUIVertex(ref v, first);
                        Vector3 start = v.position;
                        Assert.AreEqual((c == 'M' ? 10 : 20) + g.left * .5f, start.x);
                        Assert.AreEqual(-17 - g.top * .5f, start.y);
                        mesh.PopulateUIVertex(ref v, first + 2);
                        Assert.AreEqual(g.width * .5f, v.position.x - start.x);
                        Assert.AreEqual(g.height * .5f, start.y - v.position.y);
                    }
                }
            }
            finally { Object.DestroyImmediate(obj); }
        }
    }
}
#endif
