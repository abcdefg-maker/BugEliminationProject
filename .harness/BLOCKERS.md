# 外部限制
本机 Unity 2023.2.20f1 的 PlaybackEngines 仅发现 MacStandaloneSupport。Windows x64 构建和实机测试需要后续独立环境，禁止安装。
2026-12-15 11:58:11 Unity 首次导入在新检出目录自动清理四个旧 TMP SDF 字体缓存。已核对差异，排除提交，后续仅恢复自动产生的改动。
2026-12-15 12:19:34 更正先前模块目录判断。UnityEditor API 与 Hub/Editor/2023.2.20f1/PlaybackEngines 均已确认安装 WindowsStandaloneSupport，允许执行 Windows x64 Mono 构建。当前机器仍缺 Windows 系统供运行。
2026-12-15 12:31:41 本机可以交叉构建 Windows x64，缺 Windows 实机运行环境。四个自动导入形成的 TMP 差异已复原。
