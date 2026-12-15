/*
 * @Author: your name
 * @Description: 独立可复用的文本行，按编辑器逻辑像素绘制文字、色块和像素图标。
 * @Date: 2026-12-15 12:00:00
 */

using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace Bogu.Ide.UnityUI
{
    [RequireComponent(typeof(CanvasRenderer))]
    public sealed class PixelLine : MaskableGraphic
    {
        [Serializable]
        public struct Run
        {
            public int x, y, w, h;
            public bool half;
            public string text;
            public Color32 ink;
            public Face face;
            public bool italic, bold;
        }

        [SerializeField] private TextMetrics metrics;
        public TextMetrics Metrics { get => metrics; set => metrics = value; }
        public IdeTypeface typeface;
        public IpixFallback extra;
        public RawImage figure;
        public List<Run> runs = new List<Run>();

        public override Texture mainTexture => typeface ? typeface.Atlas : base.mainTexture;

        public void ClearLine()
        {
            runs.Clear();
            if (figure && figure.gameObject.activeSelf) figure.gameObject.SetActive(false);
            SetVerticesDirty();
            if (extra && extra.gameObject.activeSelf) extra.gameObject.SetActive(false);
        }

        public void Box(int x, int y, int w, int h, Color32 ink)
        {
            if (w > 0 && h > 0) runs.Add(new Run { x = x, y = y, w = w, h = h, ink = ink });
        }

        public int Write(string value, int x, int y, Color32 ink, Face face = Face.Normal, bool bold = false, bool italic = false)
        {
            if (string.IsNullOrEmpty(value)) return x;
            WriteAt(value, x * 2, y, ink, face, bold, italic);
            return x + Metrics.Width(value, face);
        }

        // 分词着色不能在每个单词末尾取整，否则长行光标会逐渐偏离文字。
        internal void WriteAt(string value, int x2, int y, Color32 ink, Face face, bool bold = false, bool italic = false)
        {
            if (string.IsNullOrEmpty(value)) return;
            runs.Add(new Run { x = x2 >> 1, half = (x2 & 1) != 0, y = y, ink = ink, text = value, face = face, bold = bold, italic = italic });
            if (extra && !extra.gameObject.activeSelf)
            {
                foreach (char c in value)
                    if (c > 126 && !typeface.Lookup(c, face, out _))
                    {
                        extra.gameObject.SetActive(true);
                        break;
                    }
            }
        }

        public void Center(string value, int x, int y, Color32 ink, Face face = Face.Normal)
        {
            Write(value, x - Metrics.Width(value, face) / 2, y, ink, face);
        }

        public void Sign(int x, int y, string pattern, Color32 ink, int scale = 1)
        {
            int column = 0;
            foreach (char bit in pattern)
            {
                if (bit == '/') { column = 0; y += scale; continue; }
                if (bit == '1') Box(x + column * scale, y, scale, scale, ink);
                column++;
            }
        }

        // RectTransform 左上为零。所有文字使用同一套度量，确保鼠标定位与着色一致。
        protected override void OnPopulateMesh(VertexHelper mesh)
        {
            mesh.Clear();
            if (!typeface) return;
            float limit = rectTransform.rect.width;
            foreach (Run run in runs)
            {
                if (run.w > 0)
                {
                    var solid = IdeTypeface.SolidUv;
                    Quad(mesh, run.x, -run.y, run.w, run.h, run.ink, solid, solid, solid, solid);
                    continue;
                }
                float x = run.x + (run.half ? 0.5f : 0);
                foreach (char c in run.text)
                {
                    if (x >= limit) break;
                    if (x > -20 && c > ' ' && typeface.Lookup(c, run.face, out var g))
                    {
                        var uv = g.uv;
                        float unit = IdeTypeface.UnitsPerPixel * metrics.Factor;
                        float left = Mathf.Round((x + metrics.Inset(c, run.face) + g.left * unit) * 2) * 0.5f;
                        float top = Mathf.Round(g.top * unit * 2) * 0.5f;
                        for (int i = 0; i <= (run.bold ? 1 : 0); i++)
                            Quad(mesh, left + i * unit, -run.y - top,
                                g.width * unit, g.height * unit, run.ink,
                                new Vector2(uv.xMin, uv.yMax), uv.max, new Vector2(uv.xMax, uv.yMin), uv.min,
                                run.italic ? 3 : 0);
                    }
                    x += metrics.Advance2(c, run.face) * 0.5f;
                }
            }
        }

        internal static void Quad(VertexHelper mesh, float x, float y, float w, float h, Color32 ink,
            Vector2 tl, Vector2 tr, Vector2 br, Vector2 bl, int tilt = 0)
        {
            int start = mesh.currentVertCount;
            mesh.AddVert(new Vector3(x + tilt, y), ink, tl);
            mesh.AddVert(new Vector3(x + w + tilt, y), ink, tr);
            mesh.AddVert(new Vector3(x + w, y - h), ink, br);
            mesh.AddVert(new Vector3(x, y - h), ink, bl);
            mesh.AddTriangle(start, start + 1, start + 2);
            mesh.AddTriangle(start, start + 2, start + 3);
        }
    }
}
