/*
 * @Author: your name
 * @Description: 仅消费公开事件的计数器，用于验证图形终端可替换性
 * @Date: 2026-12-15 12:15:30
 */
using System;
using Bogu.Ide.Core;
using Bogu.Ide.UnityUI;

namespace Bogu.Ide.Tests.Play
{
    // 只读取真实执行结果，不创建或推断任何业务数据。
    public sealed class CounterStage : TerminalStage
    {
        public int[] Latest { get; private set; } = Array.Empty<int>();

        public override int PageCount(int count) => 1;
        public override int EventPage(int index) => 0;
        public override void Show(int width, int height, int count, int[] calls, int page, TerminalFit fit)
        {
            Latest = (int[])calls.Clone();
        }
    }
}
