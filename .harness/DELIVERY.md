# 波咕内置 IDE · 独立版交付

2026 年 12 月 15 日。开发分支 `codex/ide-development`，模块代码提交 `e157e5b`，Unity 2023.2.20f1。

## 蛇瞳绿版

菜单「查看 → 文字设置」提供 90%、100%、110%、120% 四档正文字号和两档字距，默认 100% 紧凑。Ctrl 加滚轮或加减键切换字号，Ctrl+0 只还原字号。代码、README 和控制台正文一起缩放。工具栏及图形终端保持固定大小。选择结果在本机跨关卡保存，独立于草稿和撤销记录。双栏下长代码行可用 Shift 加滚轮横向查看。

[文字设置](reports/Snake/screens/TextOptions_1920x1080.png) · [120% 标准双栏](reports/Snake/screens/LargeReference_1280x720.png) · [90% 紧凑双栏](reports/Snake/screens/SmallReference_1280x720.png)

保留双倍密度像素字表及生僻字回退。早期 [字体改版对比](reports/FontComparison.html) 使用旧木框，旧包保留在 builds/HD。

## 试玩入口

- 本机可以直接打开 [BoguIde.app](builds/Snake/BoguIde-macOS/BoguIde.app)，也可取用 [macOS 通用包](builds/Snake/BoguIde-macOS.zip)。
- [Windows x64 版](builds/Snake/BoguIde-Windows-x64.zip) 要完整解压后运行 BoguIde.exe。
- 在 Unity 中打开当前 Worktree，双击 [IdeSandbox.unity](../Assets/BoguIde/Scenes/IdeSandbox.unity)，按 Play。场景与 6 个预制体均已保存。移植可用 [Unity 模块压缩包](builds/Snake/BoguIde-Unity.zip)。保留全部 meta。
- 构建包位于当前 Worktree 的 .harness/builds/Snake，按约定仅保留本地。源码、配置、测试、报告和 [复现说明](validation/README.md) 已纳入版本控制。

## 验证“首尾漏印”

进入后先按 F5。当前程序只为第 2、3、4 份档案盖章。点击编辑，调整第 7 行循环的起点和上界，让下标遍历 0 到 count 之前。重新运行后应五份各盖一次。点击「提交结果」验证其他输入。支持在第 8 行调用前停住，按 F10 观察下一次调用。

![首次运行](reports/Snake/screens/Initial_1280x720.png)

[双栏阅读](reports/Snake/screens/Reference_1920x1080.png) · [快速打开](reports/Snake/screens/QuickOpen_1920x1080.png) · [断点](reports/Snake/screens/Breakpoint_1920x1080.png) · [修复后](reports/Snake/screens/Corrected_1920x1080.png) · [提交通过](reports/Snake/screens/Submitted_1920x1080.png) · [英文模式](reports/Snake/screens/English_1920x1080.png) · [诊断定位](reports/Snake/screens/Diagnostic_1920x1080.png)

## 验收结论

| 核验 | 实测 |
|---|---|
| Unity 测试 | [EditMode 131 项](reports/EditMode.xml) 和 [PlayMode 28 项](reports/PlayMode.xml) 全通过，零跳过 |
| 交互 | 真实保存场景加载、指针事件、编辑与撤销、分屏、断点、控制台、坏档恢复、提交版本和最小化都经过测试 |
| 画面 | [15 张播放模式截图](reports/Snake/Render.txt)，覆盖 1280×720、1920×1080、2560×1440 和 1920×1200。已核对 [11 层框架与 36 个图标](reports/Snake/Art.sha256)，复测大字下的滚动条占位、完整行数与翻页。详情见 [独立 QA 复核](agents/qa.md) |
| 早期压力测试 | 500 次不同源码编译运行、10,000 次随机编辑、1,250 次越界粘贴、500 次异步取消、1,000 次标签切换、100 次关开。窗口行对象池维持 43 行 |
| 独立性 | [模块依赖检查](reports/Snake/Isolation.txt) 只依赖模块、内置组件和 uGUI。没有旧游戏程序集。早期 macOS Metal [播放器复测](reports/Player.txt) 覆盖启动、输出、清屏、内存错误、资源限额与重跑 |
| 早期稳定性 | 30 分钟 [首轮纯运行时长测](reports/Soak.txt) 与 [最终核心加速复测](reports/Profile.txt) 分开记录。前者用时 1,800.4 秒，完成 3,465 轮和 173 次重开。后者完成 5,100 轮及 254 次重开，预热后 11 次完整回收采样极差为 96 字节。两项都未模拟半小时的图形界面操作 |
| 交付校验 | [Windows x64 构建检查](reports/Snake/Windows.txt) 和 [三份压缩包摘要](reports/Snake/Packages.sha256)。macOS 本机通用包验证 arm64 与 x86_64，应用签名完整性检查通过 |

## 使用边界

- 这次范围是 M0–M4。宿主可订阅自动补存通知。正式 WorkScene、GameManager、虚拟桌面、工单 HUD、正式判定服务和剧情存档仍然独立。没有合并、推送或切换原工程分支。
- 运行器采用 CLanguage 0.23.230 及适配层，支持教学 C 子集。单步以关键事件为单位。样例的公开和自定义输入采用一个有符号整数。完整标准兼容、任意 C 工程、所有指针别名行为和任意宿主调用的超时均不作保证。
- Windows x64 在 macOS 交叉构建并静态检查，尚无 Windows 实机运行结论。macOS 独立运行测试针对先前版本。本版已通过 Unity Editor 实际渲染和独立包资源检查，未单独启动两个新版播放器。交付包已去掉测试入口。未手测原生输入法候选、系统剪贴板或实体键盘。非整数缩放下小字像素间距可能略有差异。
- 工程内已有字体与美术仅用于此次本地开发。公开发行前应核对原项目素材授权。

[作者操作手册](../Assets/BoguIde/Documentation/README.md) · [程序集和接入](ARCHITECTURE.md) · [语言及限制](agents/backend.md) · [独立 QA 矩阵](agents/qa.md) · [验收时间线](ACCEPTANCE.md)
