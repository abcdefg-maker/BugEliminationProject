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

## 双倍密度字表

字形构建与游戏运行相互独立。仓库含制成的字表，打开 IDE 无需下载字体或安装工具。三种来源均保留 SIL OFL 1.1 许可和作者声明。生成时不使用系统字体。

| 来源 | 用途 | 取得文件的 SHA-256 |
|---|---|---|
| [Terminus 4.49 原始发行包](https://deb.debian.org/debian/pool/main/x/xfonts-terminus/xfonts-terminus_4.49.orig.tar.gz) | ter-u28b.bdf、ter-u32b.bdf、ter-u32n.bdf | d844fa91cf89ef9703cd0441748993f62c14051307843022d1c5e15388a27cff |
| [Noto Sans SC Medium 2.004](https://github.com/notofonts/noto-cjk/blob/main/Sans/SubsetOTF/SC/NotoSansSC-Medium.otf) | 中文与符号 | 7633f5a016d4dd95e685a69633d818aabc4644c4b08e26bd35b1b30c45ed5dda |
| [JetBrains Mono Medium 2.305](https://github.com/JetBrains/JetBrainsMono/blob/master/fonts/ttf/JetBrainsMono-Medium.ttf) | C 语言等宽代码 | d16e6dc99672734698d629705f617c79f6eb6040f5113efe3a145204dc988109 |

从工作树根目录运行 `python3 .harness/validation/font_charset.py` 输出字符清单。用支持 C++17 的编译器和 FreeType 编译 font_bake.cpp。将三个 BDF、NotoSansSC-Medium.otf 和 JetBrainsMono-Medium.ttf 放在构建时的当前目录。生成器从标准输入读入字符清单、向标准输出写出二进制，先保存为临时文件并检查退出码，再用于替换 Fonts/WorkspacePixels.bytes。字体文件、FreeType 版本及界面字符串的变化可能影响字表。

原始测试 XML 位于 .harness/tmp/type/original-xml。新版测试归档时只把检出目录转换成相对路径。复测前对比页可在 reports/FontComparison.html 打开。播放器复现时，Windows 打包脚本默认输出到 .harness/builds/HD。

## 蛇瞳绿版复测

新截图在 `.harness/reports/Snake/screens`。VisualReview 临时绑定空偏好键，仅改变当前播放实例的字号与字距。除原有画面外核对文字设置、120% 标准双栏和 90% 紧凑双栏。测试使用独立随机键。原始日志及 XML 在 `.harness/tmp/snake/Final*`。

沿用上文的隔离构建步骤，当前两个临时目录为 `.harness/tmp/snake/Windows/BoguIde` 与 `.harness/tmp/snake/Mac/BoguIde`，均无 Probe。用 `python3 .harness/validation/package_windows.py --snake` 打包到 builds/Snake，已有同名文件时会停止。可在工作树根目录运行 `shasum -a 256 -c .harness/reports/Snake/Art.sha256` 和 `shasum -a 256 -c .harness/reports/Snake/Packages.sha256` 分别核对素材及三个交付包。
