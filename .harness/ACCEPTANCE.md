# 验收账本
T01–T18、A01–A05 待执行。A06 需要修改原有场景与测试，按范围排除 M5，不计通过。
2026-12-15 11:58:11 Preflight.log 退出码 0，未运行产品测试。
2026-12-15 12:05:28 Mono 22 轮样例冒烟通过，长测使用独立编译副本，见 agents/qa.md。
2026-12-15 12:08:28 独立 Mono NUnit 首轮 70/75。后端修复后新增提交测试共 81/81，Unity 验收待测。
2026-12-15 12:09:09 Build1 退出码为 0，日志含 125 条 MissingComponentException，未通过。
2026-12-15 12:11:18 Visual1 Metal PlayMode 验证 3 印 → 首次断点 0 印 → 修复 5 印 → 提交。四种画幅，英文界面与错误提示已捕获。Edit1 81/81。
2026-12-15 12:15:29 Edit2 95/95，Play1 7/10（保留失败记录），Visual2 通过。IsBuildTargetSupported 实测 Windows x64 与 macOS 均可构建。
