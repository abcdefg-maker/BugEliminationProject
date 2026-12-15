/*
 * @Author: your name
 * @Description: 独立示例验证器，隔离用例与可见执行环境，原子记录首次通过源码
 * @Date: 2026-12-15 11:59:00
 */
using System;
using System.Collections.Generic;
using System.Linq;
using Bogu.Ide.Contracts;
using Bogu.Ide.Core;

namespace Bogu.Ide.Entry
{
    // 仅样例宿主了解盖章规则。常规运行与编辑器不持有此处的输入集和判定状态。
    public sealed class ArchiveSubmission : ISubmissionGateway, IPump, IProjectCache, IDisposable
    {
        // 独立编译服务不会借用窗口的调试现场。
        private readonly ICompilerBackend runner;
        private readonly IDraftStore records;
        private readonly ProjectSpec project;
        private readonly int[] cases;
        private readonly int publicCount;
        // 最近一次判定回执允许同一标识重试。
        private Receipt last;
        private Submission pending;
        private Action<Receipt> callback;
        private IExecution active;
        private RunContext model;
        private int cursor;
        private long run;
        private bool disposed;

        // 样例的额外验证批次仅注册于外部服务。
        public ArchiveSubmission(ProjectSpec project,ICompilerBackend runner,IDraftStore store,bool hidden)
        {
            this.project=project;
            this.runner=runner;
            records=store;
            publicCount=project.PublicInputs.Length;
            cases=hidden?project.PublicInputs.Concat(new[]{2,9,17}).Distinct().ToArray():project.PublicInputs.ToArray();
        }

        // 一次只持有一个待处理版本，重复请求更新接收者。
        public void Submit(Submission submission,Action<Receipt> complete)
        {
            if(disposed)throw new ObjectDisposedException(nameof(ArchiveSubmission));
            if(last!=null && last.Id==submission.Id){complete(last);return;}
            if(submission.ProjectId!=project.Id || submission.Version!=project.Version)
                throw new ArgumentException("Project version mismatch.");
            if(pending!=null)
            {
                if(pending.Id!=submission.Id)throw new InvalidOperationException("Validation in progress.");
                callback=complete;
                return;
            }
            cursor=0;
            pending=submission;
            callback=complete;
        }

        // 每帧最多执行一个批次的一段指令，所有输入共享编译产物并独立分配内存。
        public void Tick(double deltaSeconds)
        {
            if(pending==null || disposed)return;
            try
            {
                if(active==null)
                {
                    model=new RunContext{Input=cases[cursor]};
                    var source=pending.Files.ToDictionary(x=>x.Key,x=>x.Value,StringComparer.Ordinal);
                    active=runner.Start(project.Request(source,model,++run));
                }
                active.Advance(2048,deltaSeconds);
                if(active.State==RunState.Running || active.State==RunState.Waiting)return;
                bool hidden=cursor>=publicCount;
                var r=active.Result;
                if(active.State!=RunState.Completed)
                {
                    // 只传公开来源文件的编译诊断。运行环境的原始文本与输入留在此处。
                    var diagnostics=!hidden && r.Instructions==0?r.Diagnostics.Where(d=>d.Source==ErrorSource.Program &&
                        !string.IsNullOrEmpty(d.File) && pending.Files.ContainsKey(d.File)).ToArray():Array.Empty<Diagnostic>();
                    if(r.Diagnostics.Any(d=>d.Source==ErrorSource.Compiler || d.Source==ErrorSource.Configuration))
                        Finish("Unavailable");
                    else Finish(diagnostics.Length>0?"Compile":"Execution",diagnostics);
                    return;
                }
                // 逐件且仅处理一次，允许实现选择不同遍历顺序。
                var marks=model.Marks;
                if(r.ExitCode!=0 || marks.Count!=model.Input || marks.Distinct().Count()!=model.Input ||
                    marks.Any(i=>i<0 || i>=model.Input))
                {
                    Finish("Coverage");
                    return;
                }
                active.Dispose();
                active=null;
                if(++cursor!=cases.Length)return;
                // 通过标识与通过源码位于同一份检查点，成功写入之后才通知表现层。
                var key="pass:"+project.Key;
                var value=records.Load(key);
                if(value.Revision==0)
                {
                    value.Revision=1;
                    value.Values["submission"]=pending.Id;
                    value.Values["version"]=pending.Version;
                    foreach(var item in pending.Files)value.Values["source:"+item.Key]=item.Value;
                    records.Commit(key,0,value);
                }
                Finish("Pass");
            }
            catch(Exception){ Finish("Unavailable"); }
        }

        // 白名单分类由界面本地化，不返回数量、回调数据或程序输出。
        private void Finish(string kind,Diagnostic[] diagnostics=null)
        {
            var current=pending;
            if(current==null)return;
            active?.Dispose();
            active=null;
            model=null;
            last=new Receipt{Id=current.Id,Passed=kind=="Pass",Category=kind,
                CompileErrors=diagnostics??Array.Empty<Diagnostic>()};
            var receiver=callback;
            pending=null;
            callback=null;
            receiver(last);
        }

        // 窗口正常关闭时清除编译镜像与回执。尚未完成的判定由验证器持有。
        public void ClearCache()
        {
            if(pending!=null || disposed)return;
            last=null;
            (runner as IProjectCache)?.ClearCache();
        }

        // 宿主销毁时解除未完成回调。
        public void Dispose()
        {
            if(disposed)return;
            disposed=true;
            callback=null;
            active?.Dispose();
            active=null;
            runner.Dispose();
        }
    }
}
