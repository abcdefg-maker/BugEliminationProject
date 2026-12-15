/*
 * @Author: your name
 * @Description: 独立盖章终端视图。按真实事件显示档案、印记、重印次数及分页。
 * @Date: 2026-12-15 12:00:00
 */

using System.Collections.Generic;
using UnityEngine;
using Bogu.Ide.Core;
using UnityEngine.UI;

namespace Bogu.Ide.UnityUI
{
    public sealed class ArchiveStage : TerminalStage
    {
        public RectTransform actors;
        public RawImage room;
        public RawImage paperTemplate;
        public Texture2D[] layers;
        public List<RawImage> papers = new List<RawImage>();
        public List<RawImage> arrows = new List<RawImage>();
        public PixelLine labelTemplate;
        public List<PixelLine> numbers = new List<PixelLine>();
        public List<RawImage> seals = new List<RawImage>();

        public static Rect UV(int x, int y, int width, int height)
            => new Rect(x / 960f, 1f - (y + height) / 540f, width / 960f, height / 540f);

        // 每页最多五张档案。额外档案复用原纸张，替换序号，不改变判定结果。
        public override string PageLabel(bool english) => english ? "Archive" : "图形终端";
        public override string CountLabel(bool english) => english ? "Marks" : "已盖章";
        public override int PageCount(int count) => Mathf.Max(1, (count - 1) / 5 + 1);
        public override int EventPage(int index) => Mathf.Max(0, index / 5);

        public override void Show(int width, int height, int count, int[] calls, int page, TerminalFit fit = TerminalFit.Extend)
        {
            float zoom = Mathf.Min(width / 717f, height / 127f);
            float sx = fit == TerminalFit.Stretch ? width / 717f : zoom;
            float sy = fit == TerminalFit.Stretch ? height / 127f : zoom;
            actors.localScale = new Vector3(sx, sy, 1);
            float x0 = (width - 717 * sx) / 2, y0 = (height - 127 * sy) / 2;
            IdePanel.Place(actors, x0, y0, 717, 127);
            if (fit == TerminalFit.Letterbox) IdePanel.Place(room.rectTransform, x0, y0, 717 * sx, 127 * sy);
            else IdePanel.Place(room.rectTransform, 0, 0, width, height);
            int showing = Mathf.Clamp(count - 5 * page, 0, 5);
            var hits = new int[5];
            if (calls != null)
                foreach (int index in calls)
                {
                    int i = index - 5 * page;
                    if (i >= 0 && i < showing) hits[i]++;
                }

            for (int i = 0; i < 5; i++)
            {
                if (i == papers.Count)
                {
                    var paper = Instantiate(paperTemplate, actors, false);
                    paper.name = "Archive " + (i + 1);
                    papers.Add(paper);
                    var seal = Instantiate(paperTemplate, paper.transform, false);
                    seal.name = "Stamp";
                    seals.Add(seal);
                    var number = Instantiate(labelTemplate, paper.transform, false);
                    number.name = "Sequence and copies";
                    numbers.Add(number);
                }
                var sheet = papers[i];
                sheet.gameObject.SetActive(i < showing);
                if (i < 4) arrows[i].gameObject.SetActive(i + 1 < showing);
                if (i >= showing) continue;

                int x = 143 + 95 * i + (5 - showing) * 47;
                IdePanel.Place(sheet.rectTransform, x, 12, 58, 71);
                sheet.texture = layers[6 + i];
                sheet.uvRect = UV(384 + i * 95, 393, 58, 71);
                if (i < 4) IdePanel.Place(arrows[i].rectTransform, x + 69, 46, 15, 12);

                var mark = seals[i];
                mark.gameObject.SetActive(hits[i] > 0);
                int dx = i == 2 ? 19 : i == 3 ? 17 : 18;
                int dy = i == 2 ? 30 : i == 3 ? 32 : 31;
                int source = i == 4 ? 1 : Mathf.Clamp(i, 1, 3);
                mark.texture = layers[10 + source];
                mark.uvRect = UV(384 + source * 95 + dx, 393 + dy, 31, 31);
                IdePanel.Place(mark.rectTransform, dx, dy, 31, 31);

                var label = numbers[i];
                IdePanel.Place(label.rectTransform, 0, 0, 58, 71);
                label.ClearLine();
                if (page > 0)
                {
                    label.Box(16, 7, 26, 16, new Color32(255, 243, 207, 255));
                    label.Center((page * 5 + i + 1).ToString("00"), 29, 15, new Color32(85, 64, 46, 255), Face.Strong);
                }
                if (hits[i] > 1)
                {
                    label.Box(6, 49, 46, 16, new Color32(133, 58, 50, 245));
                    label.Center("x" + hits[i], 29, 57, Color.white, Face.Small);
                }
            }
        }
    }
}
