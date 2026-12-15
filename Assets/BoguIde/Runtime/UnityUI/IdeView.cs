/*
 * @Author: your name
 * @Description: 独立窗口入口。绑定只在运行期间有效，面板持有自己的滚动、焦点与预制体引用。
 * @Date: 2026-12-15 12:00:00
 */

using System;
using System.Collections.Generic;
using System.Linq;
using Bogu.Ide.Core;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Bogu.Ide.UnityUI
{
    public sealed partial class IdeView : MonoBehaviour, IPointerDownHandler, IPointerClickHandler,
        IBeginDragHandler, IDragHandler, IEndDragHandler, IScrollHandler, IPointerMoveHandler, IPointerExitHandler
    {
        [Header("初始布局 · 960 × 540")]
        [Range(186, 351)] public int sidebarEdge = 232;
        [Range(195, 396)] public int terminalTop = 353;
        [Range(0.35f, 0.7f)] public float primaryFraction = 0.5523f;
        [Range(0.35f, 0.7f)] public float graphicFraction = 0.53f;
        [Header("窗口")]
        public RectTransform window, desktop;
        public IdePanel top, status, activity, dividers, launcher;
        [Header("资源管理器")]
        public IdePanel sidebar, tree, outline;
        public RawImage sidebarMenu;
        [Header("文档")]
        public IdePanel mainTabs, referenceTabs, mainPath, referencePath, source, reference, tools;
        public RawImage tabAccent;
        [Header("终端")]
        public IdePanel terminalHeader, terminal, graphics;
        public TerminalStage stage;
        public RawImage dockTools, dockSplit;
        public RawImage hoverLight;
        [Header("浮层")]
        public IdePanel find, overlay, tooltip;

        // 对宿主开放只读视图坐标，避免外部持有可变页签对象。
        public string PrimaryPath => main?.Active?.path;
        public string SecondaryPath => other?.Active?.path;
        public string FocusName => focus.ToString();
        public string FullScreen => full.ToString();
        public int SelectionStart => current?.Active?.Start ?? 0;
        public int SelectionLength => current?.Active?.Count ?? 0;
        public string SelectedText
        {
            get
            {
                if (ConsoleFocused)
                {
                    int a = Mathf.Clamp(Math.Min(consoleAnchor, consoleEnd), 0, consoleText.Length);
                    int b = Mathf.Clamp(Math.Max(consoleAnchor, consoleEnd), a, consoleText.Length);
                    return consoleText.Substring(a, b - a);
                }
                return !SourceFocused || Active == null ? "" : Active.text.Substring(Active.Start, Active.Count);
            }
        }

        private IdeSession session;
        private Action onClosed;
        private bool GraphicsEnabled => session.HasGraphics && stage;
        private enum Focus { Source, Tree, Console, Find, Quick, Input, Terminal }
        private enum Side { Files, Search, Debug }
        private enum Page { Graphics, Console, Cases, Submission }
        private enum Full { None, Source, Terminal }
        private Focus focus;
        private Side side;
        private Page page;
        private Full full;
        private bool showSide, showDock, split, compact;
        private int edge, dockY, divider, splitX;
        private int left, paneWidth, bottom;
        private bool hadClosed, recoverConfirm;
        private string L(string zh, string en) => session.English ? en : zh;
        private const int Top = 36, Right = 960, Bottom = 515;
        private static Color32 Ink(int rgb) => new Color32((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb, 255);
        private static readonly Color32 Gold = Ink(0xe0b777), Ivory = Ink(0xcdd0d2), Text = Ink(0xcdd4db),
            White = Ink(0xecedee), Dim = Ink(0x9da3a8), Cyan = Ink(0x83c8ff), Violet = Ink(0xd5acfa),
            Green = Ink(0x89d185), Red = Ink(0xff8580), Lilac = Ink(0xe9abcc), Cream = Ink(0xffdc97),
            Shade = Ink(0x323538), Line = Ink(0x2a2b2c), Faint = Ink(0x454749), Panel = Ink(0x242526),
            Accent = Ink(0x36c58a);
        private string Fit(string s, int width, Face face = Face.Normal) => FitText(Ui, s, width, face);
        private string BodyFit(string s, int width, Face face = Face.Normal) => FitText(Body, s, width, face);

        private static string FitText(TextMetrics metrics, string s, int width, Face face)
        {
            if (string.IsNullOrEmpty(s) || width <= 0) return "";
            int w = 0, end = 0, dots = metrics.Width("..", face);
            for (int i = 0; i < s.Length; i++)
            {
                w += metrics.Advance2(s[i], face);
                if (w > width * 2) return width < dots ? "" : s.Substring(0, end) + "..";
                if (w <= (width - dots) * 2) end = i + 1;
            }
            return s;
        }

        private static string NameOf(string path) => path == null ? "" : path.Substring(path.LastIndexOf('/') + 1);

        public void Bind(IdeSession value)
        {
            if (value == null) throw new ArgumentNullException(nameof(value));
            Unbind();
            session = value;
            ReadTextPreferences();
            // 捕获本次绑定身份，避免旧宿主在关闭通知中换项目时清空新工作区。
            onClosed = () =>
            {
                if (!ReferenceEquals(session, value)) return;
                ClearSessionState();
                hadClosed = true;
                if (window)
                    foreach (var row in window.GetComponentsInChildren<PixelLine>(true)) row.ClearLine();
            };
            session.Closed += onClosed;
            recoverConfirm = false;
            if (!session.IsClosed) ResetLayout();
            Refresh();
        }

        public void Unbind()
        {
            if (session == null) return;
            if (onClosed != null) session.Closed -= onClosed;
            onClosed = null;
            ClearSessionState();
            session = null;
        }

        private void OnDestroy() => Unbind();

        // 关窗通知可能与重新打开同帧发生，不依赖中间是否渲染过启动器。
        private void ClearSessionState()
        {
            targets.Clear();
            Dismiss();
            drag = hover = null;
            main = current = new Tabs();
            other = new Tabs();
            backward.Clear();
            forward.Clear();
            collapsed.Clear();
            expanded.Clear();
            visibleFiles.Clear();
            results.Clear();
            query = scope = referenceQuery = treeFile = null;
            consoleText = custom = "";
            consoleAnchor = consoleEnd = 0;
            lastError = null;
            recoverConfirm = false;
            ReleaseComposition();
        }

        private void ResetLayout()
        {
            hadClosed = compact = split = false;
            showSide = showDock = true;
            edge = sidebarEdge;
            dockY = terminalTop;
            divider = edge + Mathf.RoundToInt((Right - edge) * primaryFraction);
            splitX = edge + Mathf.RoundToInt((Right - edge) * graphicFraction);
            side = Side.Files;
            full = Full.None;
            focus = Focus.Source;
            page = GraphicsEnabled ? Page.Graphics : Page.Console;
            ResetDocuments();
            ResetTools();
            ResetTerminal();
        }

        // 每次刷新重建命中范围，不在每帧重建文本或实例化业务对象。
        public void Refresh()
        {
            if (session == null) return;
            targets.Clear();
            hover = null;
            tooltip.Hide();
            if (hoverLight) hoverLight.gameObject.SetActive(false);
            bool visible = !(session.IsMinimized || session.IsClosed);
            window.gameObject.SetActive(visible);
            desktop.gameObject.SetActive(!visible);
            if (!visible)
            {
                hadClosed |= session.IsClosed;
                menu.Clear();
                if (session.LoadFailed)
                {
                    DrawDraftFailure();
                    return;
                }
                launcher.StartPanel(315, 239, 330, 62);
                var launch = launcher.Row();
                launch.Box(0, 0, 330, 2, Gold);
                launch.Center(session.ProjectId, 165, 18, White, Face.Strong);
                launch.Center(session.IsClosed ? L("重新打开 IDE", "Reopen IDE") : L("还原工作区", "Restore workspace"), 165, 43, Cyan);
                Button(launcher, 0, 0, 330, 62, () => { if (session.IsClosed) session.Reopen(); else session.Restore(); });
                launcher.Finish();
                return;
            }
            if (hadClosed) ResetLayout();
            SyncRun();
            window.localScale = Vector3.one * (compact ? 0.85f : 1f);
            left = showSide && full == Full.None ? edge : 48;
            bottom = showDock && full == Full.None ? dockY : Bottom;
            paneWidth = Right - left;
            DrawTop();
            DrawSidebar();
            DrawEditors();
            DrawDock();
            DrawStatus();
            DrawHandles();
            DrawFind();
            DrawPopup();
        }

        // 存档故障不加载空工程。玩家可先重试，确认后才尝试恢复最近的备份。
        private void DrawDraftFailure()
        {
            bool canRecover = session.CanRecoverDraft;
            int h = canRecover ? 176 : 136;
            launcher.StartPanel(234, 270 - h / 2, 492, h);
            var sheet = launcher.Row();
            sheet.Box(0, 0, 492, 2, Gold);
            sheet.Center(L("草稿读取失败", "Could not read the draft"), 246, 23, Red);
            var text = Wrap(session.Message, 450);
            for (int i = 0; i < Math.Min(2, text.Count); i++) sheet.Write(text[i], 21, 49 + i * 20, Ivory, Face.Small);
            int y = h - 44;
            if (canRecover)
            {
                sheet.Center(L("恢复操作会用上份有效备份替换当前草稿。", "Recovery replaces this draft with its previous backup."), 246, 102, Gold, Face.Small);
                sheet.Box(254, y, 214, 29, Panel);
                sheet.Center(recoverConfirm ? L("确认恢复", "Confirm recovery") : L("恢复上份备份", "Restore previous backup"), 361, y + 14, Gold, Face.Small);
                Button(launcher, 254, y, 214, 29, () =>
                {
                    if (!recoverConfirm) { recoverConfirm = true; return; }
                    recoverConfirm = false;
                    session.RecoverDraft();
                });
            }
            int w = canRecover ? 214 : 444;
            sheet.Box(24, y, w, 29, Shade);
            sheet.Center(recoverConfirm ? L("取消", "Cancel") : L("点此重试", "Retry"), 24 + w / 2, y + 14, Cyan);
            Button(launcher, 24, y, w, 29, () =>
            {
                if (recoverConfirm) recoverConfirm = false;
                else session.Reopen();
            });
            launcher.Finish();
        }

        private void DrawHandles()
        {
            dividers.StartPanel(0, 0, 960, 540);
            var lines = dividers.Row();
            lines.Box(47, Top, 1, Bottom - Top, Line);
            if (showSide && full == Full.None)
                Divider(lines, edge, Top, Bottom - Top, true, x => edge = Mathf.Clamp(x, 186, 351), sidebarEdge);
            if (full != Full.Terminal && other.Active != null)
                Divider(lines, left + source.W, Top, bottom - Top, true,
                    x => divider = Mathf.Clamp(x, left + 216, Right - 195), left + Mathf.RoundToInt(paneWidth * primaryFraction));
            if (showDock && full == Full.None)
                Divider(lines, left, bottom, paneWidth, false, y => dockY = Mathf.Clamp(y, 195, 396), terminalTop);
            if (showDock && full != Full.Source && split)
                Divider(lines, left + graphics.W, terminal.Y, terminal.H, true, x => splitX = Mathf.Clamp(x, left + 190, Right - 190), left + Mathf.RoundToInt(paneWidth * graphicFraction));
            dividers.Finish();
        }

        private void Divider(PixelLine line, int x, int y, int length, bool vertical, Action<int> resize, int reset)
        {
            int w = vertical ? 1 : length, h = vertical ? length : 1;
            line.Box(x - (vertical ? 1 : 0), y - (vertical ? 0 : 1), w, h, Line);
            var handle = Button(dividers, x - (vertical ? 3 : 0), y - (vertical ? 0 : 3),
                vertical ? 6 : length, vertical ? length : 6, null, L("拖动调整 · 双击还原", "Drag to resize · double-click to reset"));
            handle.Click = () => { if (clicks >= 2) resize(reset); };
            handle.Drag = p => resize(Mathf.RoundToInt(vertical ? p.x : p.y));
        }

        // 优先级由绘制次序决定，避免透明装饰和越界标签截获鼠标。
        private sealed class Target
        {
            internal Rect rect;
            internal Action Click, Context, Middle, Down;
            internal Action<int> Scroll;
            internal Action<Vector2> Drag, Drop;
            internal string Tip;
            internal Func<Vector2, string> Detail;
            internal bool popup;
            internal int actionIndex = -1;
        }

        private readonly List<Target> targets = new List<Target>();
        private Target hover, drag;
        private Vector2 mouse;
        private int clicks;
        private float hoverAt;
        private bool popupDrawing;
        private static bool Control => Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl) ||
            Input.GetKey(KeyCode.LeftCommand) || Input.GetKey(KeyCode.RightCommand);
        private static bool Shift => Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);

        private Target Button(IdePanel p, int x, int y, int w, int h, Action action, string tip = null)
        {
            int x1 = Mathf.Max(0, x), y1 = Mathf.Max(0, y);
            int x2 = Mathf.Min(p.W, x + w), y2 = Mathf.Min(p.H, y + h);
            var t = new Target
            {
                rect = new Rect(p.X + x1, p.Y + y1, Mathf.Max(0, x2 - x1), Mathf.Max(0, y2 - y1)),
                Click = action, Tip = tip, popup = popupDrawing
            };
            if (x2 > x1 && y2 > y1) targets.Add(t);
            return t;
        }

        private Target AtPointer(PointerEventData e, bool wheel = false)
        {
            if (session == null) return null;
            RectTransform parent = window.gameObject.activeSelf ? window : desktop;
            RectTransformUtility.ScreenPointToLocalPointInRectangle(parent, e.position, e.pressEventCamera, out var local);
            mouse = new Vector2(local.x + 480, 270 - local.y);
            for (int i = targets.Count - 1; i >= 0; i--)
                if (targets[i].rect.Contains(mouse) && (!wheel || targets[i].Scroll != null)) return targets[i];
            return null;
        }

        public void OnPointerDown(PointerEventData e)
        {
            var t = AtPointer(e);
            if (menu.Count > 0 && (t == null || !t.popup)) return;
            if (e.button != PointerEventData.InputButton.Left || t?.Down == null) return;
            t.Down();
            Refresh();
        }

        public void OnPointerClick(PointerEventData e)
        {
            var t = AtPointer(e);
            if (session == null || e.dragging) return;
            if (menu.Count > 0 && (t == null || !t.popup))
            {
                if (!modal) Dismiss();
                Refresh();
                return;
            }
            if (t == null) return;
            clicks = e.clickCount;
            if (e.button == PointerEventData.InputButton.Right) t.Context?.Invoke();
            else if (e.button == PointerEventData.InputButton.Middle) t.Middle?.Invoke();
            else t.Click?.Invoke();
            Refresh();
        }

        public void OnBeginDrag(PointerEventData e)
        {
            if (e.button != PointerEventData.InputButton.Left || menu.Count > 0) return;
            var pos = e.position;
            e.position = e.pressPosition;
            drag = AtPointer(e);
            e.position = pos;
        }

        public void OnDrag(PointerEventData e)
        {
            if (drag?.Drag == null) return;
            AtPointer(e);
            drag.Drag(mouse);
            Refresh();
        }

        public void OnEndDrag(PointerEventData e)
        {
            AtPointer(e);
            drag?.Drop?.Invoke(mouse);
            drag = null;
            Refresh();
        }

        public void OnScroll(PointerEventData e) => HandleScroll(e, Control);

        public void HandleScroll(PointerEventData e, bool control)
        {
            if (session == null || session.IsClosed || session.IsMinimized || e.scrollDelta.y == 0) return;
            var t = AtPointer(e, true);
            if (control && menu.Count == 0)
            {
                if (mouse.x < 0 || mouse.x >= 960 || mouse.y < 0 || mouse.y >= 540) return;
                ChangeText(ZoomPercent + 10 * Math.Sign(e.scrollDelta.y), CompactText);
                Refresh();
                return;
            }
            if (t == null || menu.Count > 0 && !t.popup) return;
            t.Scroll(Math.Sign(-e.scrollDelta.y));
            Refresh();
        }

        public void OnPointerMove(PointerEventData e)
        {
            var t = AtPointer(e);
            if (hover == t && t?.Detail == null) return;
            if (t != null && t.actionIndex >= 0 && t.actionIndex != menuIndex)
            {
                menuIndex = t.actionIndex;
                Refresh();
                return;
            }
            if (hoverLight)
            {
                bool light = t != null && menu.Count == 0 && t.Click != null && t.rect.height <= 46 && t.rect.width < 380;
                hoverLight.gameObject.SetActive(light);
                if (light) IdePanel.Place(hoverLight.rectTransform, t.rect.x, t.rect.y, t.rect.width, t.rect.height);
            }
            hover = t;
            hoverAt = Time.unscaledTime + 0.38f;
            tooltip.Hide();
        }

        public void OnPointerExit(PointerEventData e)
        {
            if (hoverLight) hoverLight.gameObject.SetActive(false);
            hover = null;
            tooltip.Hide();
        }

        private void Update()
        {
            if (session == null) return;
            UpdateComposition();
            if (hover == null || drag != null || Time.unscaledTime < hoverAt) return;
            string hint = hover.Detail?.Invoke(mouse) ?? hover.Tip;
            hover = null;
            if (string.IsNullOrEmpty(hint)) return;
            var lines = Wrap(hint, 415);
            int w = lines.Max(s => Ui.Width(s, Face.Small)) + 18;
            int h = Mathf.Min(15, lines.Count) * 20 + 10;
            tooltip.StartPanel(Mathf.Clamp((int)mouse.x + 9, 0, 949 - w),
                Mathf.Clamp((int)mouse.y + 16, 0, 530 - h), w, h);
            for (int i = 0; i < lines.Count && i < 15; i++)
                tooltip.Row(5 + i * 20, 20).Write(lines[i], 9, 10, White, Face.Small);
            tooltip.Finish();
        }

        private List<string> Wrap(string value, int width) => WrapText(Ui, value, width);
        private List<string> BodyWrap(string value, int width) => WrapText(Body, value, width);
        private static List<string> WrapText(TextMetrics metrics, string value, int width)
        {
            var result = new List<string>();
            foreach (string s in (value ?? "").Split('\n'))
            {
                int w = 0, start = 0;
                for (int i = 0; i < s.Length; i++)
                {
                    int n = metrics.Advance2(s[i], Face.Small);
                    if (w + n > width * 2 && i > start)
                    {
                        result.Add(s.Substring(start, i - start));
                        w = 0;
                        start = i;
                    }
                    w += n;
                }
                result.Add(s.Substring(start));
            }
            return result;
        }
    }
}
