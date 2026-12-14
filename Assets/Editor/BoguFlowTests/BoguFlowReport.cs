/*
 * @Author: your name
 * @Description: 核对波咕通关路径、交互结果和运行日志，生成分路线报告
 * @Date: 2026-12-14 16:03:24
 */
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Route = Bogu.EditorTests.BoguFlowRunner.Route;

namespace Bogu.EditorTests
{
    // 数据层，只读玩家日志，分别判定通关、回归行为与运行错误。
    internal static class BoguFlowReport
    {
        // 保持面板、运行进度、最终结果的路线名称一致。
        internal static string Title(Route route) => route == Route.EndingA ? "A · 螺丝钉与再次开始" :
            route == Route.EndingB ? "B · 意义与错误选区" : "迷宫死亡重试 → B · 意义";

        // 字段缺失返回 -1，防止不完整的日志被当作零错误。
        internal static int Count(string line, string key)
        {
            var match = Regex.Match(line, @"(?:^| )" + key + @"=(\d+)(?: |$)");
            return match.Success ? int.Parse(match.Groups[1].Value) : -1;
        }

        // 从独立玩家的实际事件中核对顺序，程序退出码只作为其中一项依据。
        internal static bool Append(StringBuilder report, Route route, string path, int exit)
        {
            report.AppendLine().AppendLine(Title(route));
            if (!File.Exists(path))
            {
                report.AppendLine($"未生成玩家日志，退出码 {exit}");
                return false;
            }
            var lines = File.ReadAllLines(path);
            var events = lines.Where(l => l.StartsWith("[FLOW] ")).ToList();
            string end = events.LastOrDefault(l => l.Contains(" END ")) ?? "";
            string branch = route == Route.EndingA ? "A" : "B";
            int errors = Count(end, "errors"), warnings = Count(end, "warnings");

            // 只有实际完成三天工作、指定分支对话、片尾和回到主菜单才记作通关。
            int cursor = 0;
            bool Next(string eventText)
            {
                int match = events.FindIndex(cursor, e => e.Contains(eventText));
                if (match < 0) return false;
                cursor = match + 1;
                return true;
            }
            bool clear = Next("MainMenu day=0 ENTER") && Next("OfficeScene day=1 ENTER") &&
                Next("WorkScene day=1 TASK_SOLVED 1") && Next("WorkScene day=2 TASK_SOLVED 2") &&
                Next("WorkScene day=3 TASK_SOLVED 3") && Next("PuzzleScene day=3 ENTER") &&
                Next("OfficeScene day=4 ENTER") && Next("ResultScene day=4 CHOICE " + branch) &&
                Next(" DIALOGUE 结局_" + branch + "_") && Next("ThanksScene day=4 CREDITS_REACHED " + branch) &&
                Next(" CREDITS_RETURN " + branch);
            report.AppendLine(clear ? "已通关，片尾后返回主菜单" : "未确认完整通关路径");
            if (errors >= 0 && warnings >= 0)
                report.AppendLine($"运行错误 {errors} 次    警告 {warnings} 次    日志 {Path.GetFileName(path)}");

            var issues = new List<string>();
            if (exit != 0 || !end.Contains(route == Route.EndingA ? " END RESTART_CHECK " : " END COMPLETE ") ||
                errors < 0 || warnings < 0 || Count(end, "rayFailures") != 0 || Count(end, "solved") != 3)
                issues.Add($"测试未正常完成或统计不符，退出码 {exit}\n{events.LastOrDefault()}");
            if (events.Any(e => e.Contains(" MISSING SCRIPT "))) issues.Add("场景存在丢失的脚本");
            foreach (var hit in events.Where(e => e.Contains(" CONFIRM R-label=False")))
                issues.Add($"第 {Count(hit, "day")} 天工作交互时未显示 R 键提示");

            // 核对各路线特有的操作结果，避免把“最终通关”当作全部检查通过。
            if (route == Route.EndingA && !Next(" RESTART_OK=True"))
                issues.Add("再次开始未恢复第一天初始状态");
            if (route == Route.EndingB && !events.Any(e => e.Contains(" INVALID_UNCHANGED=True")))
                issues.Add("错误选择未被拒绝或未执行");
            if (route == Route.Retry)
            {
                if (Count(end, "deaths") != 1 || !events.Any(e => e.Contains(" CAUGHT ")))
                    issues.Add("未完成一次预期的死亡重试");
                else if (!events.Any(e => e.Contains(" CHASE_RESUMED ")))
                    issues.Add("重试后未观察到怪物恢复追击");
            }
            else if (Count(end, "deaths") > 0) issues.Add("正常通关路线中发生意外死亡");

            foreach (string issue in issues) report.AppendLine("• " + issue);
            // 每条异常只统计首个项目栈帧，避免调用方和抛出位置被计算两次。
            const string marker = "/Assets/Scripts/";
            var spots = new List<string>();
            for (int i = 0; i < lines.Length; i++)
            {
                if (!lines[i].Contains("Exception:")) continue;
                string name = Regex.Match(lines[i], @"^[a-zA-Z0-9_.]+Exception(?=:)").Value;
                if (name.Length == 0) continue;
                string location = "";
                for (int k = i + 1; k < lines.Length && lines[k].StartsWith("  at "); k++)
                {
                    string frame = lines[k].Replace('\\', '/');
                    int index = frame.IndexOf(marker, System.StringComparison.Ordinal);
                    if (index < 0) continue;
                    location = "  " + frame.Substring(index + marker.Length).Trim();
                    break;
                }
                spots.Add(name + location);
            }
            foreach (var spot in spots.GroupBy(s => s).OrderByDescending(g => g.Count()).Take(5))
                report.AppendLine($"  {spot.Key}  × {spot.Count()}");
            return clear && issues.Count == 0 && errors == 0 && spots.Count == 0;
        }
    }
}
