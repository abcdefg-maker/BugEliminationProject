/*
 * @Author: your name
 * @Description: 本机共享的 IDE 文字偏好。视图独立重排，不向关卡提交任何编辑操作。
 * @Date: 2026-12-15
 */
using System;
using UnityEngine;

namespace Bogu.Ide.UnityUI
{
    public sealed partial class IdeView
    {
        public string TextPreferenceKey { get; set; } = "Bogu.Ide.Text.v1";
        public int ZoomPercent => Body.Percent;
        public bool CompactText => Body.Compact;
        public int CaretOffset => current?.Active?.cursor ?? 0;
        private TextMetrics Body { get; set; }
        private TextMetrics Ui { get; set; }
        private int CodeHeight => Body.Scale(22);
        private const int CodeLeft = 68, CodeTop = 2;

        private void ReadTextPreferences()
        {
            // 单键存放两个选项。编辑器构建场景时固定采用美术基准，不烘焙本机玩家设置。
            int value = Application.isPlaying && !string.IsNullOrEmpty(TextPreferenceKey)
                ? PlayerPrefs.GetInt(TextPreferenceKey, 100) : 100;
            if (value < -120 || value > 120 || Math.Abs(value) < 90 || value % 10 != 0)
            {
                Debug.LogWarning("Invalid IDE text preferences. Restoring the default layout.");
                value = 100;
            }
            SetMetrics(Math.Abs(value), value > 0);
        }

        private void SetMetrics(int percent, bool tight)
        {
            Body = new TextMetrics(percent, tight);
            Ui = new TextMetrics(100, tight);
            foreach (var p in GetComponentsInChildren<IdePanel>(true)) p.Metrics = Ui;
        }

        private void ChangeText(int percent, bool tight)
        {
            percent = Mathf.Clamp(percent, 90, 120);
            if (ZoomPercent == percent && CompactText == tight) return;
            bool followCaret = SourceFocused && Active != null && !Active.Markdown &&
                Active.Row >= Active.scroll && Active.Row < Active.scroll + CodePageRows(CurrentPanel, Active);
            SetMetrics(percent, tight);
            if (Application.isPlaying && !string.IsNullOrEmpty(TextPreferenceKey))
            {
                PlayerPrefs.SetInt(TextPreferenceKey, tight ? percent : -percent);
                PlayerPrefs.Save();
            }
            drag = null;
            if (SourceFocused && Active != null)
            {
                Load(Active);
                if (followCaret || Active.Markdown && Active.Count > 0) Reveal();
            }
        }

        private void TextOptions()
        {
            BeginMenu(menuX, menuY);
            menuIndex = (ZoomPercent - 90) / 10;
            for (int i = 90; i <= 120; i += 10)
            {
                int size = i;
                string hint = size == 100 ? "   Ctrl+0" : "";
                Item("  " + L("字号 ", "Size ") + size + "%" + hint,
                    () => ChangeText(size, CompactText), size == ZoomPercent);
            }
            Item("  " + L("紧凑字距", "Compact spacing"), () => ChangeText(ZoomPercent, true), CompactText);
            Item("  " + L("标准字距", "Standard spacing"), () => ChangeText(ZoomPercent, false), !CompactText);
        }

        private bool ZoomKey(KeyCode key)
        {
            switch (key)
            {
                case KeyCode.Equals: case KeyCode.Plus: case KeyCode.KeypadPlus:
                    ChangeText(ZoomPercent + 10, CompactText); return true;
                case KeyCode.Minus: case KeyCode.KeypadMinus:
                    ChangeText(ZoomPercent - 10, CompactText); return true;
                case KeyCode.Alpha0: case KeyCode.Keypad0:
                    ChangeText(100, CompactText); return true;
                default: return false;
            }
        }
    }
}
