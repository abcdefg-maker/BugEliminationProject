# 独立 IDE 交接

本地分支 `codex/ide-development`，起点 `d19e45c`。保留当前 Worktree，不切换原工程。原场景归档点 `1caf3b5`，双倍字体版代码为 `4b16fa8`。查看 [试玩与验收](DELIVERY.md)，重测前先读 [复现说明](validation/README.md)。

## 接手入口

- 项目入口位于 Assets/BoguIde/Scenes/IdeSandbox.unity。只需打开场景并播放。当前样例项目资产是 Assets/BoguIde/Config/StampBatch.asset。
- [使用说明](../Assets/BoguIde/Documentation/README.md) 包含调试、修复和关卡配置方式。[架构](ARCHITECTURE.md) 解释依赖和资源归属。需要程序级接入时从 IdeHost.Open、IdeHost.AutoSaved、ISubmissionGateway 和 IProjectExtension 入手。
- [任务与归属](TASKS.json)、[锁](LOCKS.json)、[开发记录](PROGRESS.md)、[限制](BLOCKERS.md) 和 [独立检查](agents/qa.md) 供中断恢复或后续版本使用。已完成的阶段没有常驻进程依赖。
- 最终场景、程序集和源码都在版本库。新版构建包只在工作树本地 .harness/builds/HD，移除工作树前应另行保存所需成品。临时隔离副本中的 Unity 缓存与重复构建已清理。若需复现，将验证步骤中的构建目标指向临时副本。不要在用户原工程中执行。
- 主工程 Editor 配置、包清单、旧场景及现有游戏脚本没有变更。首轮自动导入清理四份旧字体缓存，这些改动已经逐文件核对并复原。
- M5、旧模式回归 A06、外部判定服务、剧情存档和真实桌面入口均未启动。它们属于后续接入工作。
