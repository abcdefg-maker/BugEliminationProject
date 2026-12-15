/*
 * @Author: your name
 * @Description: 给用户输入、诊断及多语言界面补绘点阵表之外的文字。
 * @Date: 2026-12-15 12:00:00
 */

using System.Text;
using UnityEngine;
using UnityEngine.UI;

namespace Bogu.Ide.UnityUI
{
    [RequireComponent(typeof(CanvasRenderer))]
    public sealed class IpixFallback : MaskableGraphic
    {
        public PixelLine owner;
        private Font FontAsset => owner && owner.typeface ? owner.typeface.fallback : null;
        public override Texture mainTexture => FontAsset ? FontAsset.material.mainTexture : base.mainTexture;

        protected override void OnEnable()
        {
            base.OnEnable();
            Font.textureRebuilt += Rebuilt;
        }

        protected override void OnDisable()
        {
            Font.textureRebuilt -= Rebuilt;
            base.OnDisable();
        }

        private bool rendering;
        private void Rebuilt(Font font)
        {
            if (font == FontAsset && !rendering && !CanvasUpdateRegistry.IsRebuildingGraphics()) SetAllDirty();
        }

        protected override void OnPopulateMesh(VertexHelper mesh)
        {
            mesh.Clear();
            Font font = FontAsset;
            if (!font) return;
            var requested = new StringBuilder("?");
            foreach (var run in owner.runs)
                if (run.w == 0)
                    foreach (char c in run.text)
                        if (c > 126 && !owner.typeface.Lookup(c, run.face, out _)) requested.Append(c);
            rendering = true;
            try { font.RequestCharactersInTexture(requested.ToString(), 16, FontStyle.Normal); }
            finally { rendering = false; }
            // 本模块的动态字图只做最近邻采样，避免高倍率缩放混入相邻笔画。
            if (font.material.mainTexture) font.material.mainTexture.filterMode = FilterMode.Point;
            foreach (var run in owner.runs)
            {
                if (run.w != 0) continue;
                var metrics = owner.Metrics;
                float scale = metrics.Factor;
                float x = run.x + (run.half ? 0.5f : 0);
                foreach (char c in run.text)
                {
                    if (x >= rectTransform.rect.width) break;
                    if (x > -20 && c > 126 && !char.IsLowSurrogate(c) && !owner.typeface.Lookup(c, run.face, out _))
                    {
                        if (!font.GetCharacterInfo(c, out CharacterInfo g, 16))
                            font.GetCharacterInfo('?', out g, 16);
                        for (int i = 0; i <= (run.bold ? 1 : 0); i++)
                            PixelLine.Quad(mesh, x + metrics.Inset(c, run.face) + (g.minX + i) * scale,
                                -run.y + (g.maxY - 5) * scale, g.glyphWidth * scale, g.glyphHeight * scale,
                                run.ink, g.uvTopLeft, g.uvTopRight, g.uvBottomRight, g.uvBottomLeft, run.italic ? 3 : 0);
                    }
                    x += metrics.Advance2(c, run.face) * 0.5f;
                }
            }
        }
    }
}
