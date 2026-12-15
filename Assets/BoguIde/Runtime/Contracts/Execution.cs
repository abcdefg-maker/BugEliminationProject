/*
 * @Author: your name
 * @Description: IDE 公开契约，隔离编译器、会话与外部表现
 * @Date: 2026-12-15 11:59:00
 */
using System;
using System.Collections.Generic;

namespace Bogu.Ide.Contracts
{
    // 单次运行的可观察阶段，手动暂停由工作区停止推进来实现。
    public enum RunState { Running, Breakpoint, Waiting, Completed, Stopped, Failed }
    // 区分普通返回、外部故障与学生程序异常。
    public enum ErrorSource { Program, External, Compiler, Configuration, Resource }
    // 注册函数决定处理方式。
    public enum CallMode { Sync, Notify, Async }

    // 编译及执行时诊断，行列从 1 开始，0 表示未知。
    public sealed class Diagnostic
    {
        // 虚拟路径、英文原文、稳定错误码与函数名。
        public string File = "", Message = "", Code = "", Function = "";
        // 只在交付当前结果时赋值，不参与编译缓存。
        public long RunId;
        public string ProjectVersion = "";
        // 原始位置坐标。
        public int Line, Column;
        // 警告不阻止运行。
        public bool Warning;
        // 决定错误反馈渠道。
        public ErrorSource Source;
    }

    // 调用点的值副本，宿主不持有虚拟地址。
    public sealed class ExecutionEvent
    {
        // 运行、等待及事件顺序各有独立编号。
        public long RunId, RequestId, Sequence;
        // 调用目标、调用文件及所在函数。
        public string Name = "", File = "", Function = "";
        // 编译版本的事件位置。
        public int Line, Column;
        // 整数、浮点和字符串的参数投影。
        public int[] Arguments = Array.Empty<int>();
        public double[] Numbers = Array.Empty<double>();
        public string[] Strings = Array.Empty<string>();
        // 数组只按授权范围复制与写回。
        public Dictionary<int,int[]> Buffers = new Dictionary<int,int[]>();
        // 调试器按可见名称显示快照中的变量与类型。
        public Dictionary<string,string> Variables = new Dictionary<string,string>();
        public Dictionary<string,string> Types = new Dictionary<string,string>();
    }

    // 当前项目一次运行所使用的函数签名、参数权限和绑定。
    public sealed class FunctionSpec
    {
        // 签名为无分号的 C 函数声明。
        public string Header = "", Signature = "", Name = "";
        // 可在文件树公开所属头与只读中英文说明。隐藏时仍允许虚拟包含。
        public bool ShowHeader = true;
        public string Description = "", EnglishDescription = "";
        // 是否参与事件断点。
        public bool IsEvent = true;
        // 调用协议。
        public CallMode Mode;
        // 每个形参的长度和写权限。零为标量，负一为零结尾字符串。
        public int[] Lengths = Array.Empty<int>();
        public bool[] Writable = Array.Empty<bool>();
        // 同步返回值、注册状态和取消通知。
        public Func<ExecutionEvent,int> Invoke;
        public Func<bool> IsAvailable;
        public Action<long> Cancel;
    }

    // 对一次执行冻结源码与参数。断点集合由同一线程的调试控制器更新。
    public sealed class RunRequest
    {
        // 运行身份，作用域为当前执行服务。
        public long RunId;
        // 项目模板的业务版本独立于编译环境版本。
        public string ProjectVersion = "";
        // 虚拟文件和编译清单。
        public Dictionary<string,string> Files = new Dictionary<string,string>(StringComparer.Ordinal);
        public string[] Sources = Array.Empty<string>(), IncludePaths = Array.Empty<string>();
        // 入口、标准输入和编译环境版本。
        public string Entry = "main", Input = "", EnvironmentVersion = "1";
        // 首轮测试限额，可由项目在全局上限内覆盖。
        public int MaxInstructions = 250000, MaxStack = 1024, MaxOutput = 32768, MaxHeap = 8192;
        // 只计前台等待时间。
        public double MaxWaitSeconds = 30;
        // 首个关键事件前停住。
        public bool Step;
        // 文件路径加一基行号。
        public HashSet<string> Breakpoints = new HashSet<string>();
        // 本次绑定和外部消息通道。
        public List<FunctionSpec> Functions = new List<FunctionSpec>();
        public Action<ExecutionEvent> OnEvent;
        public Action<bool,string> OnOutput;
    }

    // 报告只描述执行事实，判定结果归宿主。
    public sealed class RunResult
    {
        // 编号与消耗计数。
        public long RunId, Instructions;
        // 返回值和堆字节。
        public int ExitCode, HeapBytes;
        // 每次运行独立的输出和诊断。
        public string Output = "", ErrorOutput = "";
        public List<Diagnostic> Diagnostics = new List<Diagnostic>();
    }

    // 宿主与无窗口验证器共用的入口。
    public interface IProgramRunner
    {
        // 每次产生全新机器。
        IExecution Start(RunRequest request);
    }

    // 窗口完全关闭时，显式清理可复用后端上的项目绑定。
    public interface IProjectCache
    {
        void ClearCache();
    }

    // 适配器管理项目级缓存及其生存期。
    public interface ICompilerBackend : IProgramRunner, IDisposable
    {
        // 可用于验证缓存键与失效时机。
        int CompilationCount { get; }
    }

    // 数据层执行句柄只在同一线程受控推进。
    public interface IExecution : IDisposable
    {
        // 机器状态、当前执行报告、待处理事件。
        RunState State { get; }
        RunResult Result { get; }
        ExecutionEvent Pending { get; }
        // 以指令上限和前台时间推进。
        void Advance(int budget, double deltaSeconds = 0);
        // 从一次已命中事件继续或停到下一事件。
        void Resume(bool step);
        // 匹配一次待处理请求后才可回填。
        bool Complete(long requestId, int result, string error = null);
        // 主动停止并取消未完成请求。
        void Stop();
    }
}
