/*
 * @Author: your name
 * @Description: 正文和界面共用的点阵排版。先按半像素累加，最后才对齐逻辑坐标。
 * @Date: 2026-12-15
 */
using System;
using UnityEngine;

namespace Bogu.Ide.UnityUI
{
    [Serializable]
    public struct TextMetrics
    {
        // 默认值也是场景中未初始化的行所用的 100% 紧凑排版。
        [SerializeField] private int percent;
        [SerializeField] private bool standard;
        public int Percent => percent == 0 ? 100 : percent;
        public bool Compact => !standard;
        public float Factor => Percent * 0.01f;
        public TextMetrics(int zoomPercent, bool compact)
        {
            if (zoomPercent < 90 || zoomPercent > 120 || zoomPercent % 10 != 0)
                throw new ArgumentOutOfRangeException(nameof(zoomPercent));
            percent = zoomPercent;
            standard = !compact;
        }

        public int Scale(int value) => (value * Percent + 50) / 100;

        public int Advance2(char c, Face face)
        {
            if (char.IsLowSurrogate(c)) return 0;
            // 先缩放一个空格，制表符严格等于四格。
            if (c == '\t') return 4 * Advance2(' ', face);
            if (standard || face == Face.Small && (c == '。' || c == '、'))
                return Scale(IdeTypeface.Advance(c, face) * 2);
            return Scale(c > 126 ? 30 : face == Face.Code ? 19 : face == Face.Strong ? 18 : 16);
        }

        public int Width(string s, Face face = Face.Normal) => Width(s, 0, s?.Length ?? 0, face);

        public int Width(string s, int start, int count, Face face)
        {
            int width = 0;
            for (int i = start; i < start + count; i++) width += Advance2(s[i], face);
            return (width + 1) / 2;
        }

        // 字图中已有左右边距。紧凑模式下重定位字面，避免挤压笔画。
        internal float Inset(char c, Face face) =>
            (Advance2(c, face) * 0.5f - IdeTypeface.Advance(c, face) * Factor) * 0.5f;
    }
}
