/*
 * @Author: your name
 * @Description: 带裁切的独立面板。静态行随场景保存，运行中仅按可见数量取用模板。
 * @Date: 2026-12-15 12:00:00
 */

using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace Bogu.Ide.UnityUI
{
    public sealed class IdePanel : MonoBehaviour
    {
        public PixelLine rowTemplate;
        public RawImage background;
        public List<PixelLine> rows = new List<PixelLine>();

        internal TextMetrics Metrics { get; set; }
        private int used;
        public int X { get; private set; }
        public int Y { get; private set; }
        public int W { get; private set; }
        public int H { get; private set; }

        public static void Place(RectTransform t, float x, float y, float width, float height)
        {
            t.anchorMin = t.anchorMax = t.pivot = Vector2.up;
            t.anchoredPosition = new Vector2(x, -y);
            t.sizeDelta = new Vector2(width, height);
        }

        public void StartPanel(int x, int y, int width, int height)
        {
            X = x; Y = y; W = width; H = height;
            used = 0;
            Place((RectTransform)transform, x, y, width, height);
            gameObject.SetActive(width > 0 && height > 0);
        }

        public PixelLine Row(int y = 0, int height = 0)
        {
            if (used == rows.Count)
            {
                var instance = Instantiate(rowTemplate, transform, false);
                instance.name = rowTemplate.name + " " + (used + 1).ToString("D2");
                rows.Add(instance);
            }
            var row = rows[used++];
            row.gameObject.SetActive(true);
            Place(row.rectTransform, 0, y, W, height == 0 ? H : height);
            row.ClearLine();
            row.Metrics = Metrics;
            return row;
        }

        public void Finish()
        {
            for (int i = used; i < rows.Count; i++) rows[i].gameObject.SetActive(false);
        }

        public void Hide() => gameObject.SetActive(false);
    }
}
