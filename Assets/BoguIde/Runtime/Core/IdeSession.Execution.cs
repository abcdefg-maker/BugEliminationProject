/*
 * @Author: your name
 * @Description: 交互执行、暂停恢复、断点重定位及诊断和控制台快照
 * @Date: 2026-12-15 11:59:00
 */
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Bogu.Ide.Contracts;

namespace Bogu.Ide.Core
{
    public sealed partial class IdeSession
    {
        // 每次运行持有一份源码，编辑与提交均不能改写它。
        private Dictionary<string,string> snapshot;
        // 快照按捕获时的语言比较，切换注释语言不构成玩家编辑。
        private bool snapshotEnglish;
        private RunRequest request;
        private IExecution machine;
        private RunContext environment;
        // 断点归当前项目，执行机单独持有其快照的绑定。
        private readonly HashSet<string> breakpoints=new HashSet<string>();
        private readonly StringBuilder console=new StringBuilder();
        // 暂停、事件与异步完成回执独立存放。
        private bool manual, hasOutput;
        // 宿主可按演示需要在相邻事件之间停留，其间仍处理暂停和停止。
        public double EventInterval {get;set;}
        private double remaining;
        private int visibleLines;
        private readonly List<Diagnostic> recentErrors=new List<Diagnostic>();
        private long lastEvent=-1;
        private Action queued;
        private string state="";
        public long RunId {get;private set;}
        public long SnapshotId {get;private set;}
        public int RunInput {get;private set;}
        public string ExecutionFile {get;private set;}="";
        public int ExecutionLine {get;private set;}
        public string ConsoleText => console.ToString()+string.Concat(recentErrors.Select(d=>FormatDiagnostic(d)));
        private string FormatDiagnostic(Diagnostic d)=>d.File+":"+d.Line+"  "+d.Code+"  "+DiagnosticText(d)+"\n";

        // 只给当前结构化诊断分配跳转区，历史文本与 C 程序打印的同名字符串没有跳转能力。
        public Diagnostic ConsoleDiagnosticAt(int utf16Offset)
        {
            int offset=utf16Offset-console.Length;
            if(offset<0)return null;
            foreach(var d in recentErrors)
            {
                int count=FormatDiagnostic(d).Length;
                if(offset<count)
                {
                    if(!Diagnostics.Contains(d) || string.IsNullOrEmpty(d.File) ||
                        !docs.ContainsKey(d.File) || d.Line<1 || d.Line>Text(d.File).Count(c=>c=='\n')+1)return null;
                    return d;
                }
                offset-=count;
            }
            return null;
        }

        // 展示区保留历史原文，释放其结构化跳转目标。
        private void ArchiveDiagnostics()
        {
            foreach(var old in recentErrors)Append(FormatDiagnostic(old));
            recentErrors.Clear();
        }

        // 使用来源和错误码解释诊断，保留库提供的英文细节。
        public string DiagnosticText(Diagnostic d)
        {
            if(en)return d.Message;
            string message;
            switch(d.Code)
            {
                case "DEADLOCK":message="外部模块确认发生死锁，已停止。等待关系如下。";break;
                case "DIV_ZERO":message="除数不能为零。";break;
                case "STACK":message="调用栈已满，请检查递归终止条件。";break;
                case "INSTRUCTIONS":message="执行步数达到上限，请检查循环条件。";break;
                case "TIMEOUT":message="外部调用等待超时。";break;
                case "OUTPUT":message="程序输出超出上限。";break;
                case "C1001":message="语法有误，请检查此处及上一行。";break;
                default:
                    switch(d.Source)
                    {
                        case ErrorSource.External:message="外部函数调用失败。";break;
                        case ErrorSource.Compiler:message="编译运行环境异常。";break;
                        case ErrorSource.Configuration:message="项目配置无效。";break;
                        case ErrorSource.Resource:message="程序超过资源限额。";break;
                        default:message=d.Warning?"程序产生警告。":"程序发生错误。";break;
                    }
                    break;
            }
            return message+"\n"+d.Message;
        }
        public string Status => IsMinimized?L("已最小化","Minimized"):
            IsPaused?L("已暂停","Paused"):IsWaiting?L("等待中","Waiting"):
            IsRunning?L("运行中","Running"):state=="ok"?L("运行结束","Finished"):
            state=="fail"?L("运行失败","Failed"):state=="stop"?L("已停止","Stopped"):L("就绪","Ready");
        // 当前观测值的 C 类型，按相同的监视名单过滤。
        private readonly Dictionary<string,string> variableTypes=new Dictionary<string,string>();
        public IReadOnlyDictionary<string,string> VariableTypes=>variableTypes;
        public bool IsRunning => machine!=null;
        public bool IsPaused => IsRunning && (manual || IsMinimized || machine.State==RunState.Breakpoint);
        public bool IsWaiting => machine?.State==RunState.Waiting;
        public bool SnapshotChanged => snapshot!=null && TextDiffers();
        public IEnumerable<string> Breakpoints => breakpoints.ToArray();
        public int[] Marks => environment?.Marks.ToArray()??Array.Empty<int>();
        public int MarkedCount => environment?.Marks.Count??0;
        public bool HasRun => snapshot!=null;
        public Dictionary<string,string> Variables {get;private set;}=new Dictionary<string,string>();
        public Dictionary<string,string> PreviousVariables {get;private set;}=new Dictionary<string,string>();
        public List<Diagnostic> Diagnostics {get;}=new List<Diagnostic>();
        public RunResult LastResult {get;private set;}

        private bool TextDiffers()=>snapshot.Any(p=>p.Value!=docs[p.Key].Text(snapshotEnglish));
        public string SnapshotText(string path)=>snapshot!=null && snapshot.TryGetValue(path,out var text)?text:"";
        private Dictionary<string,string> Capture()=>docs.ToDictionary(p=>p.Key,p=>p.Value.Text(en));
        private static string Key(string path,int line)=>path+":"+line;
        public bool HasBreakpoint(string path,int line)=>breakpoints.Contains(Key(path,line));

        // 只绑定项目允许的事件调用，精确停点由编译适配器验证。
        private static string[] EventLines(string text)
        {
            try {return NonCode.Replace(text,m=>Regex.Replace(m.Value,@"[^\n]"," ")).Split('\n');}
            catch(RegexMatchTimeoutException){return Array.Empty<string>();}
        }

        private bool Eligible(string line)
        {
            return project.Events.Any(name=>Regex.IsMatch(line,@"\b"+Regex.Escape(name)+@"\s*\("));
        }
        public void ToggleBreakpoint(string path,int line)
        {
            if(!CanDebug || !project.Sources.Contains(path))return;
            string key=Key(path,line);
            if(!breakpoints.Remove(key))
            {
                var lines=EventLines(Text(path));
                if(line<=0 || line>lines.Length || !Eligible(lines[line-1]))
                { Notice(L("该行没有关键事件","No event at this line.")); return; }
                breakpoints.Add(key);
            }
            if(request!=null && !SnapshotChanged)
            {
                request.Breakpoints.Clear();
                request.Breakpoints.UnionWith(breakpoints);
            }
            Revision++;
        }

        // 运行快照使用独立的断点集合，不能以当前草稿行号覆盖。
        public bool SnapshotBreakpoint(string path,int line)=>request!=null && request.Breakpoints.Contains(Key(path,line));
        public void ToggleSnapshotBreakpoint(string path,int line)
        {
            if(request==null || !CanDebug)return;
            if(!SnapshotChanged){ToggleBreakpoint(path,line);return;}
            var rows=EventLines(SnapshotText(path));
            if(line<1 || line>rows.Length || !Eligible(rows[line-1]))return;
            if(!request.Breakpoints.Remove(Key(path,line)))request.Breakpoints.Add(Key(path,line));
            Revision++;
        }

        // 按共同前后缀换算行号，当前位置仍需是相同类型的关键调用。
        private void Rebind(string path,string oldText,string newText)
        {
            if(breakpoints.Count==0)return;
            var before=oldText.Split('\n');
            var after=newText.Split('\n');
            var calls=EventLines(newText);
            int tail=0;
            while(tail<Math.Min(before.Length,after.Length) && before[before.Length-1-tail]==after[after.Length-1-tail])tail++;
            var keys=breakpoints.Where(k=>k.StartsWith(path+":",StringComparison.Ordinal)).ToArray();
            foreach(var k in keys)breakpoints.Remove(k);
            foreach(var k in keys)
            {
                int n=int.Parse(k.Substring(path.Length+1));
                if(n>before.Length-tail)n+=after.Length-before.Length;
                if(n>0 && n<=calls.Length && Eligible(calls[n-1]))breakpoints.Add(Key(path,n));
                else Notice(L("断点未绑定","Breakpoint unbound."));
            }
        }

        // 显示缓存与执行额度独立，控制台不消费历史输入。
        private void Append(string s)
        {
            if(string.IsNullOrEmpty(s)) return;
            console.Append(s);
            foreach(char c in s)if(c=='\n')visibleLines++;
            int trim=0;
            while(trim<console.Length && (visibleLines>1000 || console.Length-trim>65536))
            {
                if(console[trim]=='\n')visibleLines--;
                trim++;
            }
            if(trim>0)console.Remove(0,trim);
            Revision++;
        }
        public void ClearConsole(){ console.Clear(); visibleLines=0; recentErrors.Clear(); Revision++; }

        // 同一运行的有序输出由后端逐段推送。
        private void Output(long run,bool error,string chunk)
        {
            if(run!=RunId || request==null)return;
            hasOutput=true;
            Append((error?"[stderr] ":"")+chunk);
        }

        // 把调用前变量截取为只读展示值。一次事件只移动一次差异基准。
        private void Observe(ExecutionEvent ev)
        {
            if(request==null || ev==null || ev.RunId!=RunId || !project.Events.Contains(ev.Name) || lastEvent==ev.Sequence)return;
            lastEvent=ev.Sequence;
            PreviousVariables=Variables;
            Variables=new Dictionary<string,string>();
            variableTypes.Clear();
            foreach(var type in ev.Types)
                if(project.Watches.Length==0 || project.Watches.Contains(type.Key))variableTypes[type.Key]=type.Value;
            foreach(var pair in ev.Variables)
                if(project.Watches.Length==0 || project.Watches.Contains(pair.Key))Variables[pair.Key]=pair.Value;
            for(int i=0;i<ev.Arguments.Length;i++)Variables[ev.Name+"["+i+"]"]=ev.Arguments[i].ToString();
            ExecutionFile=ev.File;
            ExecutionLine=ev.Line;
            Revision++;
        }

        // 先验证输入并保存当前稿，再建立新运行。编译失败不会切回旧产物。
        public void Run()
        {
            if(closing || saving || IsClosed || IsMinimized)return;
            if(!project.ValidInput(batchSize)){Notice(L("输入不在项目范围内","Input outside project range."));return;}
            bool again=RunId!=0;
            Stop();
            bool language=en;
            var files=Capture();
            long version=SourceVersion;
            int input=batchSize;
            if(!Persist(null,again?"Rerun":"Run") || IsClosed)return;
            ClearRun();
            ArchiveDiagnostics();
            snapshotEnglish=language;
            snapshot=files;
            SnapshotId=version;
            RunInput=input;
            var id=++RunId;
            ran=true;
            Message="";
            Diagnostics.Clear();
            environment=new RunContext{Input=input};
            Append((console.Length>0?"\n":"")+"["+DateTime.Now.ToString("HH:mm:ss")+"]  #"+id+"  v"+version+"  ·  "+project.Id+"\n");
            try
            {
                request=project.Request(files,environment,id);
                request.Breakpoints=new HashSet<string>(breakpoints);
                request.OnOutput=(error,chunk)=>Output(id,error,chunk);
                request.OnEvent=Observe;
                machine=backend.Start(request);
                Inspect();
            }
            catch(Exception ex){ Fault(ex); }
            Revision++;
        }

        // 单次推进有界。等待期间单独计时，窗口隐藏期间只推进独立判定。
        public void Advance(double deltaSeconds=0.016)
        {
            if(IsClosed)return;
            PollSubmission(Math.Max(0,deltaSeconds));
            if(machine==null || IsPaused)return;
            try
            {
                var ack=queued;
                queued=null;
                ack?.Invoke();
                if(machine==null)return;
                var prior=machine.State;
                if(remaining>0 && (remaining-=Math.Max(0,deltaSeconds))>0)return;
                if(EventInterval<=0 || IsWaiting)machine.Advance(1024,Math.Max(0,deltaSeconds));
                else
                {
                    int previous=MarkedCount;
                    for(int n=0;n<256 && machine!=null && machine.State==RunState.Running;n++)
                    {
                        machine.Advance(1);
                        if(MarkedCount!=previous){remaining=EventInterval;break;}
                    }
                }
                if(prior!=machine.State)Revision++;
                Inspect();
            }
            catch(Exception e){Fault(e);}
        }

        // 异步调用由宿主在主线程提交，暂停时暂存第一份匹配的回执。
        public bool Complete(long run,long requestId,int result,string error=null)
        {
            if(run!=RunId || !IsWaiting || machine.Pending?.RequestId!=requestId || queued!=null)return false;
            if(!IsPaused)return machine.Complete(requestId,result,error);
            queued=()=>{ if(run==RunId && machine!=null)machine.Complete(requestId,result,error); };
            return true;
        }

        // 只接受宿主明确确认的当前等待环，不能从等待时长推断死锁。
        public bool ReportDeadlock(long run,long requestId,string relationship)
        {
            if(run!=RunId || !IsWaiting || machine.Pending?.RequestId!=requestId || queued!=null ||
                string.IsNullOrWhiteSpace(relationship))return false;
            var ev=machine.Pending;
            string detail=relationship.Substring(0,Math.Min(relationship.Length,1024));
            Action conclude=()=>{
                if(run!=RunId || machine==null || machine.Pending?.RequestId!=requestId)return;
                var d=new Diagnostic{RunId=run,ProjectVersion=project.Version,Source=ErrorSource.External,
                    Code="DEADLOCK",File=ev.File,Line=ev.Line,Column=ev.Column,Function=ev.Name,
                    Message="Deadlock reported by host: "+detail};
                var old=machine;
                request=null;
                state="fail";
                try
                {
                    old.Stop();
                    LastResult=old.Result;
                    LastResult.Diagnostics.Add(d);
                    recentErrors.Add(d);
                    if(!SnapshotChanged)Diagnostics.Add(d);
                    Append("\n"+StatusText(state)+"\n");
                }
                finally { Release(); }
            };
            if(IsPaused)queued=conclude;
            else conclude();
            return true;
        }

        // 命中前读值，结束后复制结果并解除回调。
        private void Inspect()
        {
            if(machine.State==RunState.Breakpoint || machine.State==RunState.Waiting)Observe(machine.Pending);
            if(machine.State==RunState.Running || machine.State==RunState.Breakpoint || machine.State==RunState.Waiting)return;
            var result=machine.Result;
            LastResult=result;
            bool ok=machine.State==RunState.Completed;
            state=ok?"ok":machine.State==RunState.Stopped?"stop":"fail";
            if(!hasOutput){Append(result.Output);Append(result.ErrorOutput);}
            if(!SnapshotChanged)Diagnostics.AddRange(result.Diagnostics);
            recentErrors.AddRange(result.Diagnostics.Take(64));
            if(ok && environment.Marks.Count>0)
                Append("\n"+L("盖章","Stamped")+"   "+string.Join("  ",environment.Marks.Select(i=>(i+1).ToString("D2")))+"\n");
            Append(ok?"\nexit code "+result.ExitCode+"\n":"\n"+StatusText(state)+"\n");
            Release();
        }
        private string StatusText(string value)=>value=="stop"?L("已停止","Stopped"):L("运行失败","Failed");

        // 未处理适配器错误独立标注，不当作 C 程序返回值。
        private void Fault(Exception e)
        {
            state="fail";
            var d=new Diagnostic{RunId=RunId,ProjectVersion=project.Version,Source=ErrorSource.Compiler,Code="IDE_ENGINE",Message=e.Message};
            if(!SnapshotChanged)Diagnostics.Add(d);
            Append(d.Code+"  "+d.Message+"\n");
            Release();
        }

        public void Pause(){ if(IsRunning && !IsPaused){manual=true;Revision++;} }
        public void Continue(){ Resume(false); }
        public void Step(){ Resume(true); }
        private void Resume(bool step)
        {
            if(machine==null || IsMinimized || (!IsPaused && !step))return;
            manual=false;
            try { machine.Resume(step); Inspect(); }
            catch(Exception e){Fault(e);}
            Revision++;
        }

        // 先解除所属执行身份，取消回调不能重新驱动旧现场。
        private void Release()
        {
            var old=machine;
            machine=null;
            queued=null;
            request=null;
            manual=false;
            old?.Dispose();
            Revision++;
        }
        public void Stop()
        {
            if(machine==null)return;
            var old=machine;
            request=null;
            state="stop";
            try { old.Stop(); Append("\n"+StatusText(state)+"\n"); }
            finally {Release();}
        }

        // 重跑或关闭时释放运行现场，历史输出由工作区单独管理。
        private void ClearRun()
        {
            Stop();
            LastResult=null;
            environment=null;
            snapshot=null;
            state="";
            ExecutionFile="";
            ExecutionLine=0;
            lastEvent=-1;
            remaining=0;
            hasOutput=false;
            Variables.Clear();
            PreviousVariables.Clear();
            variableTypes.Clear();
        }
    }
}
