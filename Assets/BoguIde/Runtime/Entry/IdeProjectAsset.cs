/*
 * @Author: your name
 * @Description: 设计资产记录项目、编译清单、预算与独立的内容片段
 * @Date: 2026-12-15 11:59:00
 */
using System;
using System.Linq;
using Bogu.Ide.Core;
using UnityEngine;

namespace Bogu.Ide.Entry
{
    // 提供可编辑项目模板，保存时只保存模板数据，运行前转换为独立纯 C# 值。
    [CreateAssetMenu(fileName="VirtualProject",menuName="Bogu IDE/Virtual Project")]
    public sealed class IdeProjectAsset : ScriptableObject
    {
        [Serializable]
        public sealed class Fragment
        {
            // 区域 ID 用于更换语言和草稿恢复，静态片段允许为空。
            public string id;
            public EditKind access;
            [TextArea(1,12)] public string text;
            public bool localize;
            [TextArea(1,12)] public string english;
            public string[] options;

            // 英文副本只替换预设的只读内容。
            internal Piece Build()=>new Piece(text,id,access,options,localize?english:null);
        }

        [Serializable]
        public sealed class VirtualFile
        {
            // 重命名路径后，原文件标识仍可映射既有区域。
            public string fileId, path;
            public Fragment[] fragments;
        }

        [Header("项目标识与编译清单")]
        public string projectId="project", contentVersion="1", defaultFile="src/main.c", entryPoint="main";
        public string[] sources={"src/main.c"}, includePaths={"include"};
        public VirtualFile[] files=Array.Empty<VirtualFile>();
        [Header("输入与视图")]
        public int initialInput=5, minimum=1, maximum=99;
        public int[] publicInputs={5};
        public bool allowCustom=true, startEditing, requireRunBeforeEdit, enableBreakpoints=true;
        public bool enableGraphics, showDeadlockAlert=true;
        public TerminalFit terminalFit;
        public string[] events=Array.Empty<string>(), watches=Array.Empty<string>();
        [Header("项目预算，受全局硬上限约束")]
        public int instructions=250000, outputChars=32768, stackDepth=64, heapBytes=8192;
        public int fileChars=65536, projectChars=262144;
        public float waitSeconds=30;

        // 从作者配置创建新项目，运行扩展、验证服务和进度另由宿主提供。
        public ProjectSpec Create()
        {
            var value=new ProjectSpec{
                Id=projectId,Version=contentVersion,Entry=entryPoint,DefaultFile=defaultFile,
                Sources=sources.ToArray(),IncludePaths=includePaths.ToArray(),
                InitialInput=initialInput,MinInput=minimum,MaxInput=maximum,PublicInputs=publicInputs.ToArray(),
                StartEditing=startEditing,RequireRunBeforeEdit=requireRunBeforeEdit,EnableBreakpoints=enableBreakpoints,
                EnableGraphics=enableGraphics,ShowDeadlockAlert=showDeadlockAlert,
                AllowCustom=allowCustom,Fit=terminalFit,Events=events.ToArray(),Watches=watches.ToArray(),
                MaxInstructions=instructions,MaxOutput=outputChars,MaxStack=stackDepth,MaxHeap=heapBytes,
                MaxFileChars=fileChars,MaxProjectChars=projectChars,MaxWaitSeconds=waitSeconds
            };
            foreach(var f in files)
            {
                if(f==null || f.fragments==null)throw new ArgumentException("Missing file template.");
                value.Documents.Add(new FileSpec(f.path,f.fragments.Select(p=>p.Build()).ToArray()){
                    Id=string.IsNullOrEmpty(f.fileId)?f.path:f.fileId
                });
            }
            return value;
        }

        // 从纯数据导入模板，创建资源后可独立调整每个字段。
        public void Import(ProjectSpec p)
        {
            projectId=p.Id; contentVersion=p.Version; entryPoint=p.Entry; defaultFile=p.DefaultFile;
            sources=p.Sources.ToArray(); includePaths=p.IncludePaths.ToArray();
            publicInputs=p.PublicInputs.ToArray(); initialInput=p.InitialInput; minimum=p.MinInput; maximum=p.MaxInput;
            startEditing=p.StartEditing; requireRunBeforeEdit=p.RequireRunBeforeEdit; enableBreakpoints=p.EnableBreakpoints;
            enableGraphics=p.EnableGraphics; showDeadlockAlert=p.ShowDeadlockAlert;
            allowCustom=p.AllowCustom; terminalFit=p.Fit;
            events=p.Events.ToArray(); watches=p.Watches.ToArray();
            instructions=p.MaxInstructions; outputChars=p.MaxOutput; stackDepth=p.MaxStack; heapBytes=p.MaxHeap;
            fileChars=p.MaxFileChars; projectChars=p.MaxProjectChars; waitSeconds=(float)p.MaxWaitSeconds;
            files=p.Documents.Select(f=>new VirtualFile{path=f.Path,fileId=f.Id,fragments=f.Parts.Select(s=>new Fragment{
                id=s.Id,text=s.Text,access=s.Kind,options=s.Options.ToArray(),localize=s.English!=s.Text,
                english=s.English!=s.Text?s.English:""
            }).ToArray()}).ToArray();
        }
    }
}
