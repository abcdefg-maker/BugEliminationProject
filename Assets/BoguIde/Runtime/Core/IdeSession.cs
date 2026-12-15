/*
 * @Author: your name
 * @Description: 独立工作区的文档、持久化与窗口生命周期
 * @Date: 2026-12-15 11:59:00
 */
using System;
using System.Collections.Generic;
using System.Linq;
using Bogu.Ide.Contracts;

namespace Bogu.Ide.Core
{
    // 工作区是文档唯一写入口。所有交互变更在同一推进线程串行处理。
    public sealed partial class IdeSession : IDisposable
    {
        // 启动时固定项目环境和外部服务。
        private readonly ProjectSpec project;
        private readonly ICompilerBackend backend;
        private readonly IDraftStore store;
        private readonly ISubmissionGateway gateway;
        private readonly Func<double> now;
        // 当前窗口的数据和成功保存基准。
        private Dictionary<string,Document> docs=new Dictionary<string,Document>();
        private Draft baseline;
        private bool en, editing, disposed, ran, closing, saving, replacing;
        private int batchSize;
        // UI 用修订号判断是否刷新，源版本只跟随有效编辑改变。
        public int Revision {get;private set;}
        public long SourceVersion {get;private set;}
        public string Message {get;private set;} = "";
        public bool IsClosed {get;private set;}
        public bool LoadFailed {get;private set;}
        public bool CanRecoverDraft=>LoadFailed && store is IBackupDraftStore backup && backup.HasBackup(project.Key);
        public bool IsMinimized {get;private set;}
        public bool NeedsCloseConfirmation => IsRunning || Submitting;
        // 自动补存一次操作一条事件。宿主自行决定彩蛋。
        public event Action<string,string[]> AutoSaved;
        public event Action Closed;
        // 文件及项目视图属性不暴露作者原始集合。
        public string ProjectId => project.Id;
        public string DefaultFile => project.DefaultFile;
        public string[] Files => project.Documents.Select(d=>d.Path).ToArray();
        public int MinInput => project.MinInput;
        public int MaxInput => project.MaxInput;
        public int[] PublicInputs => (int[])project.PublicInputs.Clone();
        public bool AllowCustom => project.AllowCustom;
        public bool CanDebug => project.EnableBreakpoints;
        public bool HasGraphics => project.EnableGraphics && project.Events.Length!=0;
        public bool ShowDeadlockAlert => project.ShowDeadlockAlert;
        public TerminalFit Fit => project.Fit;
        public bool HasChanges => docs.Values.Any(d=>d.Dirty);
        public int BatchSize { get=>batchSize; set { if(batchSize!=value){batchSize=value; Revision++;} } }

        // 语言变化只投影模板文字和视图，不移动保存点。
        public bool English
        {
            get=>en;
            set
            {
                if(en==value)return;
                en=value;
                foreach(var d in docs.Values)d.BreakGroup();
                Message="";
                Revision++;
            }
        }

        // 项目可设定首次运行后开放编辑。
        public bool Editing
        {
            get=>editing;
            set
            {
                if(value && project.RequireRunBeforeEdit && !ran){ Notice(L("请先运行一次","Run once to unlock editing.")); return; }
                if(editing!=value){ editing=value; Revision++; }
            }
        }

        // 可注入单调时钟，供归并边界和确定性测试使用。
        public IdeSession(ProjectSpec project,ICompilerBackend backend,IDraftStore store,ISubmissionGateway gateway=null,Func<double> clock=null,bool offerRecovery=false)
        {
            this.project=(project??throw new ArgumentNullException(nameof(project))).Freeze();
            this.backend=backend??throw new ArgumentNullException(nameof(backend));
            this.store=store??throw new ArgumentNullException(nameof(store));
            this.gateway=gateway;
            var timer=System.Diagnostics.Stopwatch.StartNew();
            now=clock??(()=>timer.Elapsed.TotalSeconds);
            IsClosed=true;
            if(offerRecovery)Reopen();
            else Open();
        }

        // 重建时先整体校验，损坏或迁移失败不覆盖既有草稿。
        private Dictionary<string,Document> Build(Draft draft)
        {
            var found=new HashSet<string>();
            var result=project.Documents.ToDictionary(f=>f.Path,f=>new Document(f,draft,found),StringComparer.Ordinal);
            if(found.Count!=draft.Values.Count || result.Values.Any(d=>d.Size>project.MaxFileChars) ||
                result.Values.Sum(d=>d.Size)>project.MaxProjectChars)
                throw new InvalidOperationException("Draft content or template mismatch.");
            return result;
        }

        // 只有显式重开才创建新一轮窗口状态。
        private void Open()
        {
            var saved=store.Load(project.Key);
            docs=Build(saved);
            baseline=saved;
            editing=project.StartEditing && !project.RequireRunBeforeEdit;
            ran=false;
            batchSize=project.InitialInput;
            RunInput=batchSize;
            IsClosed=IsMinimized=LoadFailed=false;
            Message="";
            Revision++;
        }
        public void Reopen()
        {
            if(!IsClosed || disposed)return;
            try { Open(); }
            catch(Exception e) { LoadFailed=true; Notice(L("草稿读取失败","Draft load failed")+" · "+e.Message); }
        }

        // 仅从损坏提示中的显式操作进入。未通过校验的原件不删除。
        public void RecoverDraft()
        {
            if(!IsClosed || disposed || !CanRecoverDraft)return;
            try
            {
                ((IBackupDraftStore)store).RecoverChecked(project.Key,d=>Build(d));
                Reopen();
            }
            catch(Exception e){Notice(L("备份恢复失败","Draft recovery failed")+" · "+e.Message);}
        }
        public void Notice(string message) { Message=message??""; Revision++; }
        private string L(string zh,string english)=>en?english:zh;
        public string Text(string path)=>docs.TryGetValue(path,out var d)?d.Text(en):"";
        public bool Dirty(string path)=>docs.TryGetValue(path,out var d) && d.Dirty;
        public bool ReadOnly(string path)=>!docs.TryGetValue(path,out var d) || d.ReadOnly;
        public int UndoCount(string path)=>docs.TryGetValue(path,out var d)?d.UndoCount:0;
        // 标识当前语言下的区域范围，调用者无需自行比对注释。
        public IEnumerable<Region> ChangedRegions(string path)=>docs.TryGetValue(path,out var d)?d.Changes(en):Array.Empty<Region>();
        public Region At(string path,int offset)=>docs.TryGetValue(path,out var d)?d.At(en,offset):null;
        public string[] Choices(string path,int offset)=>At(path,offset)?.Options??Array.Empty<string>();
        public void BreakUndoGroup(string path){if(docs.TryGetValue(path,out var d))d.BreakGroup();}

        // 文本变化使旧标记失效，运行中的快照继续持有自己的行号与变量。
        private bool Changed(string path,string before,bool changed)
        {
            if(!changed) return false;
            if(before!=Text(path))
            {
                Rebind(path,before,Text(path));
                SourceVersion++;
                Diagnostics.Clear();
                Message="";
                Revision++;
            }
            return true;
        }

        // 选区修改必须限定于一个区域。过期视图和副栏无法取得写权限。
        public bool Edit(string path,int start,int length,string text,EditAction action=EditAction.Auto,int expectedRevision=-1,bool secondary=false)
        {
            if(replacing || closing || !editing || secondary || IsClosed || IsMinimized || (expectedRevision>=0 && expectedRevision!=Revision)
                || !docs.TryGetValue(path,out var doc)) return false;
            var before=doc.Text(en);
            var remaining=Available(doc);
            return Changed(path,before,doc.Edit(en,start,length,text,now(),remaining,action));
        }

        // 历史、区域重置与键盘输入共用同一份实时容量。
        private int Available(Document doc)=>Math.Min(project.MaxFileChars-doc.Size,
            project.MaxProjectChars-docs.Values.Sum(d=>d.Size));

        // 可逆操作只作用于当前文档。
        private bool Change(string path,Func<Document,int,bool> apply)
        {
            if(replacing || closing || IsClosed || IsMinimized || !docs.TryGetValue(path,out var doc) || doc.ReadOnly) return false;
            string before=doc.Text(en);
            return Changed(path,before,apply(doc,Available(doc)));
        }
        public bool Undo(string path)=>Change(path,(d,n)=>d.Move(false,n));
        public bool Redo(string path)=>Change(path,(d,n)=>d.Move(true,n));
        public bool ResetFile(string path)=>Change(path,(d,n)=>d.Reset(n));
        public bool ResetRegion(string path,int offset)
        {
            var r=At(path,offset);
            return r!=null && Change(path,(d,n)=>d.Reset(n,r.Id));
        }

        // 先提交完整的新批次，再更新各文件保存点。订阅故障不改变写盘结果。
        private bool Persist(string path,string reason)
        {
            if(saving)return false;
            saving=true;
            try { return CommitDraft(path,reason); }
            finally { saving=false; }
        }

        private bool CommitDraft(string path,string reason)
        {
            if(IsClosed || (path!=null && !docs.ContainsKey(path)))return false;
            var staged=new Dictionary<string,string[]>();
            var candidate=baseline.Copy();
            foreach(var doc in docs.Values)
            {
                if(path!=null && doc.Path!=path)continue;
                doc.BreakGroup();
                if(doc.Dirty)staged[doc.Path]=doc.Stage(candidate);
            }
            if(staged.Count==0)return true;
            // 单文件保存的其他文件仍来自上次落盘。验证组合后的实际存档再推进修订。
            if(path!=null)
            {
                try { Build(candidate); }
                catch(InvalidOperationException)
                {
                    Notice(L("保存后将超出项目容量，请一起保存全部文件。",
                        "The saved project would be too large. Save all files together."));
                    return false;
                }
            }
            candidate.Revision++;
            try { store.Commit(project.Key,baseline.Revision,candidate.Copy()); }
            catch(Exception e){ Notice(L("保存失败，请重试","Save failed. Retry")+" · "+e.Message);return false; }
            baseline=candidate;
            foreach(var item in staged)docs[item.Key].Confirm(item.Value);
            Message="";
            Revision++;
            if(reason!=null && AutoSaved!=null)
                foreach(Action<string,string[]> f in AutoSaved.GetInvocationList())
                    try { f(reason,staged.Keys.ToArray()); }
                    catch(Exception e){ Notice(L("保存通知失败","Save notification failed")+" · "+e.Message); }
            return true;
        }
        public bool Save(string path=null)=>Persist(path,null);
        public bool CloseFile(string path)=>path!=null && Persist(path,"CloseFile");

        // 项目重置和恢复通过版本共享一次原子替换。判定中不允许整体替换。
        private bool ReplaceProject(Draft next)
        {
            if(saving || closing || Submitting || IsClosed || IsMinimized)return false;
            saving=replacing=true;
            try { return CommitReplacement(next); }
            finally { saving=replacing=false; }
        }

        // 整体替换期间不接受存储层回调中的二次编辑，避免新输入被覆盖。
        private bool CommitReplacement(Draft next)
        {
            next.Revision=baseline.Revision+1;
            Dictionary<string,Document> rebuilt;
            try
            {
                rebuilt=Build(next);
                Stop();
                store.Commit(project.Key,baseline.Revision,next.Copy());
            }
            catch(Exception e){Notice(L("无法保存项目","Project save failed")+" · "+e.Message);return false;}
            baseline=next;
            docs=rebuilt;
            ClearRun();
            Diagnostics.Clear();
            breakpoints.Clear();
            SourceVersion++;
            Notice("");
            return true;
        }
        public bool ResetProject()=>ReplaceProject(new Draft());

        // 单独记录最小化维度，保留原来暂停与断点原因。
        public void Minimize(){if(!IsClosed){IsMinimized=true;Revision++;}}
        public void Restore(){if(!IsClosed){IsMinimized=false;Revision++;}}

        // 正常关闭需要先确认调试状态和保存成功。
        public bool Close(bool confirm=false)
        {
            if(IsClosed)return true;
            if(Submitting){Notice(L("请等待判定结束","Waiting for submission."));return false;}
            if(IsRunning && !confirm)return false;
            if(closing || saving)return false;
            closing=true;
            try
            {
                if(!Persist(null,"Close") || HasChanges)return false;
                Shutdown();
            }
            finally { closing=false; }
            if(Closed!=null) foreach(Action listener in Closed.GetInvocationList())
                try { listener(); } catch(Exception e){ Notice(e.Message); }
            return true;
        }

        // 释放窗口内所有临时内容。宿主持有的验证服务独立存活。
        private void Shutdown()
        {
            IsClosed=true;
            IsMinimized=false;
            editing=false;
            ClearRun();
            ClearConsole();
            breakpoints.Clear();
            Diagnostics.Clear();
            ClearSubmission();
            (backend as IProjectCache)?.ClearCache();
            (gateway as IProjectCache)?.ClearCache();
            docs.Clear();
            baseline=null;
            Revision++;
        }

        // 异常销毁不能发出成功保存通知。
        public void Dispose()
        {
            if(disposed)return;
            disposed=true;
            if(!IsClosed)Shutdown();
            backend.Dispose();
            AutoSaved=null;
            Closed=null;
        }
    }
}
