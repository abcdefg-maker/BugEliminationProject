/*
 * @Author: your name
 * @Description: Unity 入口组装工作区和独立验证器，只推进当前窗口及其提交
 * @Date: 2026-12-15 11:59:00
 */
using System;
using System.IO;
using Bogu.Ide.Contracts;
using Bogu.Ide.Core;
using Bogu.Ide.CLanguage;
using Bogu.Ide.UnityUI;
using UnityEngine;

namespace Bogu.Ide.Entry
{
    // 场景根件保持激活，窗口隐藏不影响判定回执。
    [DisallowMultipleComponent, RequireComponent(typeof(IdeView))]
    public sealed class IdeHost : MonoBehaviour
    {
        [Header("独立样例")]
        public IdeProjectAsset projectAsset;
        [SerializeField] private bool english;
        [SerializeField] private bool enableSubmission=true, enableHiddenCases=true;
        [SerializeField] private bool persistDraft=true;
        [SerializeField, Range(0f,1f)] private float eventInterval=0.28f;
        // 只更新有变化的视图，非活动窗口仍能收到提交结果。
        private IdeView view;
        private ArchiveSubmission ownedGateway;
        private int rendered=-1;
        public IdeSession Session {get;private set;}
        // 宿主订阅后决定是否展示彩蛋或返回桌面。
        public event Action<string,string,string[]> AutoSaved;
        public event Action Closed;

        // 设计器只读模板，不加载玩家草稿，不执行 C。
        public static IdeSession CreatePreviewSession() =>
            new IdeSession(DemoProject.Create(),new CLanguageBackend(),new MemoryDraftStore());

        // 可用于外部无界面批量执行。调用方负责释放。
        public static ICompilerBackend CreateRunner()=>new CLanguageBackend();

        // 在 Start 前可以注入其他虚拟项目，存档策略和验证器由宿主持有。
        public void Open(ProjectSpec project,IDraftStore drafts,ISubmissionGateway submissions=null)
        {
            if(Session!=null && !Session.IsClosed)throw new InvalidOperationException("Close the current IDE session first.");
            Release();
            Bind(project,drafts,submissions);
        }

        // Unity 运行时只创建本次执行所需实例。
        private void Bind(ProjectSpec project,IDraftStore drafts,ISubmissionGateway submissions)
        {
            view=GetComponent<IdeView>();
            var backend=CreateRunner();
            try
            {
                Session=new IdeSession(project,backend,drafts,submissions,offerRecovery:true){English=english,EventInterval=eventInterval};
                Session.AutoSaved+=NotifySave;
                Session.Closed+=NotifyClose;
                view.Bind(Session);
                rendered=Session.Revision;
            }
            catch
            {
                Release();
                backend.Dispose();
                throw;
            }
        }

        // 独立样例的文件命名空间与正式游戏、批处理测试隔离。
        private void Start()
        {
            if(Session!=null)return;
            var sample=projectAsset?projectAsset.Create():DemoProject.Create();
            bool archive=sample.Events!=null && Array.IndexOf(sample.Events,"stamp")>=0;
            if(archive && projectAsset)sample.Extensions.AddRange(DemoProject.Create().Extensions);
            var root=Application.isEditor?
                Path.Combine(Path.GetDirectoryName(Application.dataPath),"Library","BoguIdeLocal"):
                Path.Combine(Application.persistentDataPath,"BoguIde","Standalone");
            IDraftStore store=persistDraft && !Application.isBatchMode?
                (IDraftStore)new FileDraftStore(root):new MemoryDraftStore();
            if(enableSubmission && archive)ownedGateway=new ArchiveSubmission(sample,CreateRunner(),store,enableHiddenCases);
            Bind(sample,store,ownedGateway);
        }

        private void NotifySave(string reason,string[] paths)=>AutoSaved?.Invoke(Session.ProjectId,reason,paths);
        private void NotifyClose()=>Closed?.Invoke();
        public void Minimize()=>Session?.Minimize();
        public void Restore()=>Session?.Restore();
        public bool RequestClose(bool confirm=false)=>Session==null || Session.Close(confirm);

        // 非缩放时间用于虚拟机的外部等待与演示。
        private void Update()
        {
            Session?.Advance(Time.unscaledDeltaTime);
        }

        private void LateUpdate()
        {
            if(Session==null || Session.Revision==rendered)return;
            rendered=Session.Revision;
            view.Refresh();
        }

        // 窗口销毁只撤销绑定，保存必须经过显式关闭路径。
        private void Release()
        {
            if(Session!=null)
            {
                if(view)view.Unbind();
                Session.AutoSaved-=NotifySave;
                Session.Closed-=NotifyClose;
                Session.Dispose();
                Session=null;
            }
            ownedGateway?.Dispose();
            ownedGateway=null;
        }
        private void OnDestroy()
        {
            Release();
            AutoSaved=null;
            Closed=null;
        }
    }
}
