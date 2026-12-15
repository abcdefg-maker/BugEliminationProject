/*
 * @Author: your name
 * @Description: 项目可替换的图形终端挂点，只消费本次可见的执行数据。
 * @Date: 2026-12-15 12:00:00
 */

using Bogu.Ide.Core;
using UnityEngine;

namespace Bogu.Ide.UnityUI
{
    public abstract class TerminalStage : MonoBehaviour
    {
        // 页数与事件落点由展示模块解释，工作区不参与业务判定。
        public virtual string PageLabel(bool english) => english ? "Visual" : "图形终端";
        public virtual string CountLabel(bool english) => english ? "Events" : "事件";
        public abstract int PageCount(int count);
        public abstract int EventPage(int index);
        public abstract void Show(int width, int height, int count, int[] calls, int page, TerminalFit fit = TerminalFit.Extend);
    }
}
