/*
 * @Author: your name
 * @Description: 异步提交与交互执行分离，接受一次匹配的公开结果
 * @Date: 2026-12-15 11:59:00
 */
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Concurrent;
using System.Linq;
using Bogu.Ide.Contracts;

namespace Bogu.Ide.Core
{
    public sealed partial class IdeSession
    {
        // 每次提交保留独立快照，当前草稿仍可修改。
        private Submission submission;
        private Draft submittedDraft, passedDraft;
        private long submittedVersion;
        private bool submittedEnglish;
        private double submissionAge;
        private ConcurrentQueue<Receipt> mailbox;
        public bool Submitting => submission!=null;
        public bool CanSubmit => gateway!=null;
        public bool CanRestorePassed => passedDraft!=null && !Submitting;
        // 回执与预设说明分离，切换语言后即时重绘。
        private Func<string> describeSubmission;
        public string SubmissionText=>describeSubmission?.Invoke()??"";
        public bool SubmissionTimedOut => Submitting && submissionAge>=project.MaxWaitSeconds;

        // 固定版本，完成补存后才请求判定，不注入当前自定义输入。
        public void Submit()
        {
            if(closing || saving || IsClosed || IsMinimized || !CanSubmit || Submitting)return;
            submittedEnglish=en;
            var frozen=Capture();
            long version=SourceVersion;
            if(!Persist(null,"Submit") || IsClosed)return;
            submittedVersion=version;
            submittedDraft=baseline.Copy();
            submission=new Submission {
                Id=Guid.NewGuid().ToString("N"),ProjectId=project.Id,Version=project.Version,
                Files=new ReadOnlyDictionary<string,string>(frozen)
            };
            mailbox=new ConcurrentQueue<Receipt>();
            DispatchSubmission();
        }

        // 超时后复用原始编号查询，服务侧据此合并重复请求。
        public void RetrySubmission()
        {
            if(SubmissionTimedOut)DispatchSubmission();
        }

        private void DispatchSubmission()
        {
            submissionAge=0;
            describeSubmission=()=>L("正在判定","Validating")+" · v"+submittedVersion;
            Revision++;
            var box=mailbox;
            var id=submission.Id;
            try
            {
                gateway.Submit(submission,reply=>{
                    if(reply!=null && reply.Id==id)box.Enqueue(reply);
                });
            }
            catch(Exception){ SubmissionFault(); }
        }

        // 通信异常不等于测试不通过，保留同一提交身份。
        private void SubmissionFault()
        {
            submissionAge=project.MaxWaitSeconds;
            describeSubmission=()=>L("判定服务异常，可重试","Validation unavailable. Retry.");
            Revision++;
        }

        private void PollSubmission(double seconds)
        {
            if(!Submitting)return;
            try { (gateway as IPump)?.Tick(seconds); }
            catch(Exception){SubmissionFault();return;}
            if(!mailbox.TryDequeue(out var report))
            {
                if(!SubmissionTimedOut && (submissionAge+=seconds)>=project.MaxWaitSeconds)
                {
                    describeSubmission=()=>L("判定超时，请用同一版本重试","Validation timed out. Retry the same request.");
                    Revision++;
                }
                return;
            }
            // 只向当前相同源码发布有效编译标记。
            bool current=submission.Files.All(f=>docs[f.Key].Text(submittedEnglish)==f.Value);
            if(current && report.CompileErrors!=null && report.CompileErrors.Length!=0)
            {
                Diagnostics.Clear();
                Diagnostics.AddRange(report.CompileErrors);
                ArchiveDiagnostics();
                Append("\n"+L("提交","Submission")+" · v"+submittedVersion+"\n");
                recentErrors.AddRange(report.CompileErrors.Take(64));
            }
            if(report.Passed)passedDraft=current?null:submittedDraft;
            var acceptedSource=submission.Files;
            bool language=submittedEnglish;
            describeSubmission=()=>"v"+submittedVersion+" · "+(report.Passed?L("已通过","Passed"):
                report.Category=="Unavailable"?L("验证不可用","Unavailable"):L("未通过","Not passed"))+
                "\n"+(string.IsNullOrEmpty(report.Message)?Explain(report.Category):report.Message)+
                (acceptedSource.All(f=>docs[f.Key].Text(language)==f.Value)?"":"\n"+
                    L("结果属于提交时的版本，当前草稿已修改。","The draft differs from the submitted version."));
            submission=null;
            mailbox=null;
            submittedDraft=null;
            Revision++;
        }

        // 只解释验证器返回的公开分类。
        private string Explain(string category)
        {
            switch(category)
            {
                case "Coverage": return L("请核对处理范围和每份档案的盖章次数。","Review coverage and the number of stamps per record.");
                case "Pass": return L("所有必测用例通过。","All required cases passed.");
                case "Execution": return L("执行未正常结束，请先调试公开用例。","Execution interrupted. Debug a public case.");
                case "Unavailable": return L("判定服务不可用。","Validation unavailable.");
                case "Compile": return L("请先修复编译错误。","Resolve compiler errors first.");
                default: return "";
            }
        }

        // 恢复或保留均不修改外部的首次通过记录。
        public void RestorePassed()
        {
            if(CanRestorePassed && ReplaceProject(passedDraft.Copy()))KeepChanges();
        }
        public void KeepChanges(){passedDraft=null;Revision++;}
        private void ClearSubmission()
        {
            submission=null;
            submittedDraft=passedDraft=null;
            mailbox=null;
            describeSubmission=null;
        }
    }
}
