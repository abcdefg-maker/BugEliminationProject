/*
 * @Author: your name
 * @Description: 文字档位、紧凑列宽与半像素累积的独立布局验收
 * @Date: 2026-12-15 15:33:54
 */
#if UNITY_EDITOR
using System.Reflection;
using Bogu.Ide.UnityUI;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;
using NUnit.Framework;

namespace Bogu.Ide.Tests.Editor
{
    public sealed class TextMetricsTests
    {
        [TestCase(true, 16, 16, 18, 19, 30)]
        [TestCase(false, 18, 16, 20, 20, 32)]
        public void OriginalScaleUsesTheSpecifiedHalfPixelAdvances(bool compact, int normal,
            int small, int strong, int code, int han)
        {
            var m = new TextMetrics(100, compact);
            for (int i = 32; i <= 126; ++i)
            {
                Assert.AreEqual(normal, m.Advance2((char)i, Face.Normal));
                Assert.AreEqual(small, m.Advance2((char)i, Face.Small));
                Assert.AreEqual(strong, m.Advance2((char)i, Face.Strong));
                Assert.AreEqual(code, m.Advance2((char)i, Face.Code));
            }
            foreach (var f in new[] { Face.Normal, Face.Small, Face.Strong, Face.Code })
                Assert.AreEqual(han, m.Advance2('档', f));
            Assert.AreEqual(code * 4, m.Advance2('\t', Face.Code));
            Assert.AreEqual(0, m.Width("", Face.Code));
            Assert.AreEqual(compact ? 29 : 30, m.Width("i=1", Face.Code));
            Assert.AreEqual(compact ? 57 : 60, m.Width("i<123;", Face.Code));
            Assert.AreEqual(compact ? 34 : 36, m.Width("A档i", Face.Code));
            Assert.AreEqual(compact ? 950 : 1000, m.Width(new string('M', 100), Face.Code));
        }

        [TestCase(90, 20, 17, 18)]
        [TestCase(100, 22, 19, 20)]
        [TestCase(110, 24, 21, 22)]
        [TestCase(120, 26, 23, 24)]
        public void ZoomKeepsCodeColumnPositionsAlignedWithRowHeight(int zoom, int height,
            int expectedCompact, int expectedStandard)
        {
            foreach (bool compact in new[] { true, false })
            {
                var m = new TextMetrics(zoom, compact);
                int step = compact ? expectedCompact : expectedStandard;
                Assert.AreEqual(height, m.Scale(22));
                Assert.AreEqual(step, m.Advance2(';', Face.Code));
                // 先累计半像素再取整，避免列数越多，光标与文字间的偏差越大。
                for (int i = 1; i <= 80; ++i)
                    Assert.AreEqual((step * i + 1) / 2, m.Width(new string('i', i), Face.Code));
            }
            // 控件使用固定度量，不受正文字号变化影响。
            Assert.AreEqual(36, IdeTypeface.Width("File"));
            Assert.AreEqual(32, IdeTypeface.Width("查看"));
        }

        [TestCase(90, 17, 18)]
        [TestCase(100, 19, 20)]
        [TestCase(110, 21, 22)]
        [TestCase(120, 23, 24)]
        public void ScaledMeshUsesActualGlyphSizesAndAccumulatesHalfPixels(int zoom, int tight, int standard)
        {
            var font = AssetDatabase.LoadAssetAtPath<IdeTypeface>("Assets/BoguIde/Art/IdeTypeface.asset");
            Assert.IsTrue(font.Lookup('M', Face.Code, out var glyph));
            var draw = typeof(PixelLine).GetMethod("OnPopulateMesh", BindingFlags.NonPublic |
                BindingFlags.Instance, null, new[] { typeof(VertexHelper) }, null);
            Assert.IsNotNull(draw);
            var obj = new GameObject("Text layout QA", typeof(RectTransform), typeof(CanvasRenderer), typeof(PixelLine));
            try
            {
                var line = obj.GetComponent<PixelLine>();
                line.typeface = font;
                line.rectTransform.sizeDelta = new Vector2(400, 64);
                foreach (bool compact in new[] { true, false })
                {
                    line.ClearLine();
                    line.Metrics = new TextMetrics(zoom, compact);
                    int step = compact ? tight : standard;
                    Assert.AreEqual(10 + (step * 3 + 1) / 2, line.Write("MMM", 10, 20, Color.white, Face.Code));
                    using (var mesh = new VertexHelper())
                    {
                        draw.Invoke(line, new object[] { mesh });
                        Assert.AreEqual(12, mesh.currentVertCount);
                        UIVertex vertex = default;
                        mesh.PopulateUIVertex(ref vertex, 0);
                        Vector3 first = vertex.position;
                        mesh.PopulateUIVertex(ref vertex, 2);
                        Assert.AreEqual(glyph.width * zoom / 200f, vertex.position.x - first.x, .001f);
                        Assert.AreEqual(glyph.height * zoom / 200f, first.y - vertex.position.y, .001f);
                        mesh.PopulateUIVertex(ref vertex, 8);
                        // 三个字的首字至尾字恰有两格间距，不能对每一字符单独舍入。
                        Assert.AreEqual(step, vertex.position.x - first.x, .001f);
                    }
                }
            }
            finally { Object.DestroyImmediate(obj); }
        }
    }
}
#endif
