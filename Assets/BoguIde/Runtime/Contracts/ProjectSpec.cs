/*
 * @Author: your name
 * @Description: 数据层的虚拟项目、权限、运行环境及可见的外部提交契约
 * @Date: 2026-12-15 11:59:00
 */
using System;
using System.Collections.Generic;
using System.Linq;
using Bogu.Ide.Contracts;

namespace Bogu.Ide.Core
{
    // 模板片段级别的五种写入权限。
    public enum EditKind { ReadOnly, Choice, Expression, Line, Block }
    // 图形终端由项目选择适配方式。
    public enum TerminalFit { Extend, Letterbox, Stretch }

    // 配置片段按顺序拼接，运行中以稳定标识持久化。
    public sealed class Piece
    {
        // 固定文本与英文投影。玩家文字始终走原文。
        public readonly string Text, English, Id;
        // 区域权限及合法候选集。
        public readonly EditKind Kind;
        public readonly string[] Options;

        // 入口统一换行，保留尾部空行。
        public Piece(string text, string id=null, EditKind kind=EditKind.ReadOnly, string[] options=null, string english=null)
        {
            Text = Normalize(text);
            English = english == null ? Text : Normalize(english);
            Id = id;
            Kind = kind;
            Options = options == null ? Array.Empty<string>() : (string[])options.Clone();
        }

        // 文档统一 UTF-16 偏移与 LF 行界。
        internal static string Normalize(string s) => (s ?? "").Replace("\r\n","\n").Replace('\r','\n');

        // 候选只接受完整值，表达式和单行不允许换行。
        internal bool Accepts(string s)
        {
            if (s == null || s.IndexOfAny(new[]{'\0','\r'}) >= 0) return false;
            if (Kind == EditKind.Choice) return Options.Contains(s);
            return Kind == EditKind.Block || Kind == EditKind.ReadOnly || !s.Contains("\n");
        }
    }

    // 文件以虚拟路径显示，持久化使用项目内稳定编号。
    public sealed class FileSpec
    {
        // 文件标识在改名时可保持不变。
        public readonly string Path;
        public string Id;
        // 片段按照模板顺序展开。
        public readonly Piece[] Parts;
        public FileSpec(string path, params Piece[] parts)
        {
            Path = Id = path;
            Parts = (Piece[])parts.Clone();
        }
    }

    // 视图读取的区域范围是本次修订的副本。
    public sealed class Region
    {
        public string Id;
        public EditKind Kind;
        public int Start, Length;
        public string[] Options;
    }

    // 每次执行的外部模型。在独立验证环境中不注册图形订阅。
    public sealed class RunContext
    {
        // 本次公开或验证输入。
        public int Input;
        // 依序记录业务事件，UI 只消费只读副本。
        public readonly List<int> Marks = new List<int>();
    }

    // 运行前创建函数闭包，静态编译产物只保留签名。
    public interface IProjectExtension
    {
        IEnumerable<FunctionSpec> Bind(RunContext environment);
    }

    // 项目数据与扩展由宿主注入，不引用 Unity 及剧情对象。
    public sealed class ProjectSpec
    {
        // 作者声明的项目及入口。
        public string Id, Version = "1", DefaultFile, Entry = "main";
        public string[] Sources = Array.Empty<string>(), IncludePaths = Array.Empty<string>();
        public List<FileSpec> Documents = new List<FileSpec>();
        // 编辑、调试和输入策略。
        public bool StartEditing, RequireRunBeforeEdit, EnableBreakpoints = true, AllowCustom = true;
        public bool ShowDeadlockAlert = true, EnableGraphics;
        public int[] PublicInputs = {5};
        public int InitialInput = 5, MinInput = 1, MaxInput = 99;
        public TerminalFit Fit = TerminalFit.Extend;
        public string[] Watches = Array.Empty<string>();
        // 由项目配置可参与调试的事件名。
        public string[] Events = Array.Empty<string>();
        public List<IProjectExtension> Extensions = new List<IProjectExtension>();
        // 项目默认限额。加载时对照硬限。
        public int MaxInstructions = 250000, MaxOutput = 32768, MaxStack = 64, MaxHeap = 8192;
        public int MaxFileChars = 65536, MaxProjectChars = 262144;
        public double MaxWaitSeconds = 30;
        // 同一存档槽内项目与模板版本共享草稿，标识各自转义。
        public string Key => Uri.EscapeDataString(Id) + "@" + Uri.EscapeDataString(Version);

        // 克隆作者输入，隔离随后对清单和数组的修改。
        internal ProjectSpec Freeze()
        {
            var copy = (ProjectSpec)MemberwiseClone();
            copy.Sources = Sources.ToArray();
            copy.IncludePaths = IncludePaths.ToArray();
            copy.PublicInputs = PublicInputs.ToArray();
            copy.Watches = Watches.ToArray();
            copy.Events = Events.ToArray();
            copy.Extensions = Extensions.ToList();
            copy.Documents = Documents.Select(d=> new FileSpec(d.Path,d.Parts.Select(p=>
                new Piece(p.Text,p.Id,p.Kind,p.Options,p.English)).ToArray()){Id=d.Id}).ToList();
            copy.AddHeaders();
            copy.Validate();
            return copy;
        }

        // 扩展只在此处声明接口，不执行 Invoke。手工头保留原有的类型、常量及声明。
        private void AddHeaders()
        {
            var preview=new RunContext{Input=InitialInput};
            foreach(var extension in Extensions)
            foreach(var fn in extension.Bind(preview))
            {
                if(fn==null || !fn.ShowHeader || string.IsNullOrWhiteSpace(fn.Header))continue;
                string header=fn.Header;
                // 与编译时的包含目录优先级一致，避免短头名遮蔽同一手工头。
                var file=IncludePaths.Select(dir=>dir+"/"+header).Append(header)
                    .Select(path=>Documents.Find(f=>f.Path==path)).FirstOrDefault(f=>f!=null);
                if(file!=null && file.Parts.Any(p=>p.Kind!=EditKind.ReadOnly))
                    throw new ArgumentException("Extension header must be read-only: "+header);
                string signature=fn.Signature.Trim().TrimEnd(';').TrimEnd()+";";
                string prior=file==null?"":string.Concat(file.Parts.Select(p=>p.Text));
                string stripped=string.Concat(prior.Where(c=>!char.IsWhiteSpace(c)));
                if(stripped.Contains(string.Concat(signature.Where(c=>!char.IsWhiteSpace(c)))))continue;
                string prefix=prior.Length>0 && !prior.EndsWith("\n")?"\n":"";
                string notes=Note(fn.Description);
                string english=Note(fn.EnglishDescription);
                if(notes=="" && english!="")notes=english;
                if(english=="" && notes!="")english="// "+fn.Name+"\n";
                var piece=new Piece(prefix+notes+signature+"\n",english:prefix+english+signature+"\n");
                if(file==null)Documents.Add(new FileSpec(header,piece));
                else Documents[Documents.IndexOf(file)]=new FileSpec(file.Path,file.Parts.Append(piece).ToArray()){Id=file.Id};
            }
        }

        // 说明只能形成一行注释，不能向宏行或下一个声明追加内容。
        private static string Note(string value)=>string.IsNullOrWhiteSpace(value)?"":"// "+
            Piece.Normalize(value).Replace('\n',' ').Replace('\\','/')+"\n";

        // 配置问题在打开时显式拒绝，完全不访问宿主文件系统。
        internal void Validate()
        {
            if (string.IsNullOrWhiteSpace(Id) || string.IsNullOrWhiteSpace(Version) || string.IsNullOrWhiteSpace(Entry))
                throw new ArgumentException("Missing virtual project identity or entry.");
            if (MaxFileChars < 1 || MaxFileChars > 262144 || MaxProjectChars < 1 || MaxProjectChars > 1048576 ||
                MaxInstructions < 1 || MaxInstructions > 2000000 || MaxOutput < 1 || MaxOutput > 262144 ||
                MaxStack < 1 || MaxStack > 256 || MaxHeap < 1 || MaxHeap > 65536 ||
                !(MaxWaitSeconds > 0 && MaxWaitSeconds <= 300))
                throw new ArgumentException("Resource options exceed hard limits.");
            if (!ValidInput(InitialInput) || PublicInputs.Length == 0 || PublicInputs.Any(n=>n<MinInput || n>MaxInput))
                throw new ArgumentException("Invalid input range.");
            var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var ids = new HashSet<string>();
            long total = 0;
            foreach (var d in Documents)
            {
                if (!SafePath(d.Path) || !paths.Add(d.Path) || !SafePath(d.Id) || !ids.Add(d.Id))
                    throw new ArgumentException("Invalid or duplicate file: " + d.Path);
                var regions = new HashSet<string>();
                long size=0;
                foreach (var p in d.Parts)
                {
                    if (!Enum.IsDefined(typeof(EditKind),p.Kind) || !p.Accepts(p.Text) ||
                        (p.Kind != EditKind.ReadOnly && (!SafePath(p.Id) || !regions.Add(p.Id) || p.Text != p.English)))
                        throw new ArgumentException("Invalid region in " + d.Path);
                    size += Math.Max(p.Text.Length,p.English.Length);
                }
                total+=size;
                if (size > MaxFileChars || total > MaxProjectChars) throw new ArgumentException("Source size exceeded.");
            }
            if (!Documents.Any(d=>d.Path==DefaultFile) || Sources.Length == 0 || Sources.Distinct().Count()!=Sources.Length ||
                Sources.Any(s=>!Documents.Any(d=>d.Path==s) || !s.EndsWith(".c",StringComparison.OrdinalIgnoreCase)) ||
                IncludePaths.Any(d=>!SafePath(d)))
                throw new ArgumentException("Invalid compile manifest or default file.");
        }

        // 允许子目录，拒绝绝对路径、空段和目录穿越。
        private static bool SafePath(string s) => !string.IsNullOrWhiteSpace(s) && s.IndexOfAny(new[]{'\\',':','\0','\n','\r','|'})<0 &&
            s.Split('/').All(x=>x.Length>0 && x!="." && x!="..");

        // 公开样例独立于自定义输入开关。
        internal bool ValidInput(int value) => value>=MinInput && value<=MaxInput && (AllowCustom || PublicInputs.Contains(value));

        // 一次调用使用全新的扩展绑定和资源计数。
        public RunRequest Request(IDictionary<string,string> files, RunContext context, long runId)
        {
            var request = new RunRequest {
                Files = new Dictionary<string,string>(files), Sources = Sources.ToArray(), IncludePaths = IncludePaths.ToArray(),
                ProjectVersion = Version, EnvironmentVersion = Key, Entry = Entry, RunId = runId,
                Input = context.Input.ToString(System.Globalization.CultureInfo.InvariantCulture) + "\n",
                MaxOutput = MaxOutput, MaxInstructions = MaxInstructions, MaxHeap = MaxHeap, MaxStack = MaxStack, MaxWaitSeconds = MaxWaitSeconds
            };
            foreach(var extension in Extensions) request.Functions.AddRange(extension.Bind(context));
            return request;
        }
    }

    // 验证器只收到只读版本，交互运行的变量、历史与自定义输入均留在本地。
    public sealed class Submission
    {
        public string Id, ProjectId, Version;
        public IReadOnlyDictionary<string,string> Files;
    }

    // 只允许公开的结果与提示，运行日志由验证环境自行销毁。
    public sealed class Receipt
    {
        public string Id, Category, Message;
        public bool Passed;
        public Diagnostic[] CompileErrors = Array.Empty<Diagnostic>();
    }

    // 单次异步提交。回执按提交编号去重。
    public interface ISubmissionGateway
    {
        void Submit(Submission submission, Action<Receipt> complete);
    }

    // 独立验证环境由宿主逐帧推进，最小化期间仍可提交。
    public interface IPump
    {
        void Tick(double deltaSeconds);
    }
}
