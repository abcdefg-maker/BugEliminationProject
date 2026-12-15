# 验收复现

所有命令从本 Worktree 根目录执行。Unity 串行运行，下一个调用需等上一个进程退出。原始日志位于本地 reports，提交证据中将 Unity 测试 XML 的检出目录改为相对路径。

## 场景与自动化

- 使用本机 2023.2.20f1，附加 `-batchmode -projectPath "$PWD"`。核对目录并关闭同一检出目录的其他 Unity 实例。
- 编辑模式参数为 `-runTests -testPlatform EditMode -assemblyNames Bogu.Ide.EditMode -testResults "$PWD/.harness/reports/EditMode.xml"`。播放模式把三个 EditMode 都换成 PlayMode。保留测试运行器控制退出。
- 截图参数为 `-executeMethod Bogu.Ide.Editor.VisualReview.Run -screen-width 1920 -screen-height 1080`。需要图形设备，工具自行退出。先加载交付场景，进入 Play 后将画布临时绑定相机，按四个尺寸取 RenderTexture。退出时不保存测试布局。
- 平台检测参数为 `-executeMethod Bogu.Ide.Editor.SandboxBuild.CheckPlatforms -quit`。无需重建场景。仅需要重新导出布局时再用 SandboxBuilder.Build。
- 运行 `python3 .harness/validation/verify.py` 核对输入哈希、引用、插件和测试结果。依赖同版本 Unity 已导入的 uGUI 包缓存。

## 移植与独立播放器

在本 Worktree 下的空白临时目录仅复制 Assets/BoguIde、Assets/BoguIde.meta、ProjectSettings/ProjectVersion.txt 及验证目录保存的精简 Packages/manifest.json。Unity 另行产生该临时目录中的配置、缓存。没有复制原游戏脚本、项目配置、资源、启动场景或存档。

- 本机验证副本额外加入 Assets/Probe，复制 PlayerReview.cs.txt 为 PlayerReview.cs 和 Probe.asmdef.txt 为 Bogu.Ide.Probe.asmdef。使用 Mac 目标运行 `-executeMethod Bogu.Ide.Editor.SandboxBuild.Mac -quit`。测试播放器以 `-batchmode` 启动。程序执行结束自行退出，外层设置 80 秒超时。此入口只存在于临时副本。
- Windows 构建使用另一份无 Probe 的空白副本，项目目录名为 BoguIde，参数为 `-buildTarget Win64 -executeMethod Bogu.Ide.Editor.SandboxBuild.Windows -quit`。导出的单场景包用 package_windows.py 核验 PE、运行时 DLL 与压缩包 CRC，该脚本默认读本次交付使用的临时目录，输出同名文件存在时停止。
- 最终程序集独立稳定性复测可执行 `python3 .harness/validation/stability.py`。默认运行 5,100 轮，每 500 轮完整 GC 采样。加 `--soak` 执行 30 分钟实时时长的纯 Mono 验证。输出使用新建的临时目录。可通过 UNITY_CONTENTS 指定同版 Unity.app/Contents。
