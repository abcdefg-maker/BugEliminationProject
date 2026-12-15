/*
 * @Author: your name
 * @Description: 验收工具，在播放模式下用真实相机读取四种尺寸的窗口及调试、修复画面
 * @Date: 2026-12-15 11:59:00
 */
using System;
using System.IO;
using System.Linq;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UI;
using UnityEngine.EventSystems;
using UnityEditor;
using UnityEditor.SceneManagement;
using Bogu.Ide.Entry;
using Bogu.Ide.Core;
using Bogu.Ide.UnityUI;

namespace Bogu.Ide.Editor
{
    // 仅显式 -executeMethod 启动。验证在场景的临时播放实例进行，不保存任何布局变更。
    [InitializeOnLoad]
    public static class VisualReview
    {
        private const string Key="Bogu.Ide.Review.Pending";
        private const string Scene="Assets/BoguIde/Scenes/IdeSandbox.unity";
        private const string Output=".harness/reports/Snake/screens/";
        private static readonly Vector2Int[] Sizes={
            new Vector2Int(1920,1080),new Vector2Int(1280,720),
            new Vector2Int(2560,1440),new Vector2Int(1920,1200)
        };
        private static IdeHost host;
        private static IdeView view;
        private static Camera camera;
        private static Canvas canvas;
        private static RenderTexture target;
        private static int phase, firstFrame;
        private static double started;
        private static bool failed;

        // 进入播放时的域重载通过会话标记衔接。
        static VisualReview()
        {
            if(SessionState.GetBool(Key,false))Register();
        }

        public static void Run()
        {
            if(!Application.isBatchMode || !File.Exists(Scene))
                throw new InvalidOperationException("VisualReview requires the saved sandbox and batch mode.");
            if(SystemInfo.graphicsDeviceType==GraphicsDeviceType.Null)
                throw new InvalidOperationException("A graphics device is required for visual review.");
            Directory.CreateDirectory(Output);
            EditorSceneManager.OpenScene(Scene);
            SessionState.SetBool(Key,true);
            Register();
            EditorApplication.EnterPlaymode();
        }

        private static void Register()
        {
            started=EditorApplication.timeSinceStartup;
            EditorApplication.update-=Tick;
            EditorApplication.update+=Tick;
        }

        // 确保 CanvasScaler、布局与字型纹理都有机会进行正常的帧更新。
        private static void Tick()
        {
            if(EditorApplication.timeSinceStartup-started>120){Finish("Visual review timed out.");return;}
            if(!EditorApplication.isPlaying || EditorApplication.isCompiling || Time.frameCount<firstFrame)return;
            try
            {
                if(!host)
                {
                    host=UnityEngine.Object.FindFirstObjectByType<IdeHost>();
                    if(!host || host.Session==null){host=null;return;}
                    view=host.GetComponent<IdeView>();
                    // 视觉回归不读取或写入玩家的文字偏好。
                    view.TextPreferenceKey=null;
                    view.Bind(host.Session);
                    canvas=host.GetComponent<Canvas>();
                    camera=Camera.main;
                    Debug.Log("IDE play mode active. Device: "+SystemInfo.graphicsDeviceType);
                    UseTarget(Sizes[0]);
                    phase=1;
                    return;
                }
                var s=host.Session;
                if(s.IsRunning && !s.IsPaused)return;
                switch(phase)
                {
                    case 1:
                        Capture("Ready");
                        s.Run();
                        break;
                    case 2: case 3: case 4: case 5:
                        if(!s.Marks.SequenceEqual(new[]{1,2,3}) || s.LastResult==null)
                            throw new InvalidOperationException("Expected real initial stamp trace. "+s.ConsoleText);
                        Capture("Initial");
                        if(phase<5)UseTarget(Sizes[phase-1]);
                        else {UseTarget(Sizes[0]); s.ToggleBreakpoint(s.DefaultFile,8); s.Run();}
                        break;
                    case 6:
                        if(!s.IsPaused || s.ExecutionLine!=8 || s.MarkedCount!=0)
                            throw new InvalidOperationException("Event did not pause before the first call.");
                        Capture("Breakpoint");
                        s.ToggleBreakpoint(s.DefaultFile,8);
                        s.Stop();
                        s.Editing=true;
                        Replace(s,"start","0");
                        Replace(s,"end","count");
                        s.Run();
                        break;
                    case 7:
                        if(!s.Marks.SequenceEqual(Enumerable.Range(0,5)))throw new InvalidOperationException("Unexpected corrected trace.");
                        Capture("Corrected");
                        view.Submit();
                        break;
                    case 8:
                        if(s.Submitting)return;
                        if(!s.SubmissionText.Contains("已通过") && !s.SubmissionText.Contains("Passed"))
                            throw new InvalidOperationException("Sample submission did not pass: "+s.SubmissionText);
                        Capture("Submitted");
                        s.English=true;
                        break;
                    case 9:
                        Capture("English");
                        Replace(s,"count","const int count = ;");
                        s.Run();
                        break;
                    case 10:
                        if(!s.Diagnostics.Any(d=>!d.Warning))throw new InvalidOperationException("Missing compilation diagnostic.");
                        s.English=false;
                        break;
                    case 11:
                        Capture("Diagnostic");
                        if(!s.Close())throw new InvalidOperationException("Review close failed.");
                        view.Refresh();
                        s.Reopen();
                        if(!s.ResetProject())throw new InvalidOperationException("Review template reset failed.");
                        view.Refresh();
                        s.Run();
                        break;
                    case 12:
                        DragReference();
                        break;
                    case 13:
                        if(!view.reference.gameObject.activeInHierarchy)
                            throw new InvalidOperationException("Read-only reference did not open.");
                        Capture("Reference");
                        Press(KeyCode.P,EventModifiers.Control);
                        foreach(char c in "stamp.c")Press(KeyCode.None,EventModifiers.None,c);
                        break;
                    case 14:
                        Capture("QuickOpen");
                        Press(KeyCode.Escape);
                        ClickLabel(view.terminalHeader,"控制台");
                        ClickLabel(view.top,"查看");
                        ClickLabel(view.overlay,"文字设置");
                        break;
                    case 15:
                        Capture("TextOptions");
                        ClickLabel(view.overlay,"标准");
                        Press(KeyCode.Equals,EventModifiers.Control);
                        Press(KeyCode.Equals,EventModifiers.Control);
                        UseTarget(Sizes[1]);
                        break;
                    case 16:
                        if(view.ZoomPercent!=120 || view.CompactText)
                            throw new InvalidOperationException("Expected large standard text.");
                        Capture("LargeReference");
                        ClickLabel(view.top,"查看");
                        ClickLabel(view.overlay,"文字设置");
                        ClickLabel(view.overlay,"紧凑");
                        Press(KeyCode.Alpha0,EventModifiers.Control);
                        Press(KeyCode.Minus,EventModifiers.Control);
                        break;
                    case 17:
                        if(view.ZoomPercent!=90 || !view.CompactText)
                            throw new InvalidOperationException("Expected small compact text.");
                        Capture("SmallReference");
                        Finish(null);
                        return;
                }
                phase++;
                firstFrame=Time.frameCount+3;
            }
            catch(Exception e){Finish(e.ToString());}
        }

        // 界面命令走玩家实际使用的键盘和拖放入口。
        private static void Press(KeyCode key,EventModifiers modifiers=EventModifiers.None,char character='\0')
        {
            if(!view.HandleKey(new Event{type=EventType.KeyDown,keyCode=key,modifiers=modifiers,character=character}))
                throw new InvalidOperationException("Review key was ignored: "+key);
        }
        private static void ClickLabel(IdePanel panel,string text)
        {
            foreach(var row in panel.rows.Where(r=>r.gameObject.activeInHierarchy))
            foreach(var item in row.runs)
            {
                if(item.text==null || !item.text.Contains(text))continue;
                var offset=row.rectTransform.anchoredPosition;
                var local=new Vector3(panel.X+offset.x+item.x+3-480,270-panel.Y+offset.y-item.y,0);
                var point=RectTransformUtility.WorldToScreenPoint(camera,view.window.TransformPoint(local));
                var click=new PointerEventData(EventSystem.current){
                    position=point,pressPosition=point,clickCount=1,
                    pointerPressRaycast=new RaycastResult{module=canvas.GetComponent<GraphicRaycaster>()}
                };
                view.OnPointerClick(click);
                return;
            }
            throw new InvalidOperationException("Missing review command: "+text);
        }
        private static void DragReference()
        {
            Vector2 Point(float x,float y)=>RectTransformUtility.WorldToScreenPoint(camera,
                view.window.TransformPoint(new Vector3(x-480,270-y,0)));
            var data=new PointerEventData(EventSystem.current){
                pressPosition=Point(560,53),position=Point(812,176),dragging=true,
                pointerPressRaycast=new RaycastResult{module=canvas.GetComponent<GraphicRaycaster>()}
            };
            view.OnBeginDrag(data);
            view.OnDrag(data);
            view.OnEndDrag(data);
        }

        // 使用与编辑器相同的区域接口修改示例，不写入模板。
        private static void Replace(IdeSession session,string id,string value)
        {
            string path=session.DefaultFile;
            for(int i=0;i<=session.Text(path).Length;i++)
            {
                var region=session.At(path,i);
                if(region==null || region.Id!=id)continue;
                if(session.Edit(path,region.Start,region.Length,value,EditAction.Replace))return;
                break;
            }
            throw new InvalidOperationException("Could not edit region "+id);
        }

        // 离屏渲染复用场景相机和真实 Canvas，避免修改用户的 Game View 设置。
        private static void UseTarget(Vector2Int size)
        {
            if(target){camera.targetTexture=null;target.Release();UnityEngine.Object.Destroy(target);}
            target=new RenderTexture(size.x,size.y,24,RenderTextureFormat.ARGB32);
            target.Create();
            camera.targetTexture=target;
            canvas.renderMode=RenderMode.ScreenSpaceCamera;
            canvas.worldCamera=camera;
            canvas.planeDistance=5;
            firstFrame=Time.frameCount+4;
        }

        private static void Capture(string label)
        {
            view.Refresh();
            Canvas.ForceUpdateCanvases();
            var previous=RenderTexture.active;
            var texture=new Texture2D(target.width,target.height,TextureFormat.RGB24,false);
            try
            {
                camera.Render();
                RenderTexture.active=target;
                texture.ReadPixels(new Rect(0,0,target.width,target.height),0,0);
                texture.Apply();
                var logical=((RectTransform)canvas.transform).rect;
                var filename=label+"_"+target.width+"x"+target.height+".png";
                File.WriteAllBytes(Output+filename,texture.EncodeToPNG());
                Debug.Log("IDE captured "+filename+" logical="+logical+" scale="+canvas.scaleFactor+" calls="+host.Session.MarkedCount);
            }
            finally
            {
                RenderTexture.active=previous;
                UnityEngine.Object.Destroy(texture);
            }
        }

        private static void Finish(string error)
        {
            failed=error!=null;
            EditorApplication.update-=Tick;
            SessionState.EraseBool(Key);
            if(camera)camera.targetTexture=null;
            if(target)target.Release();
            if(failed)Debug.LogError("IDE review failed: "+error);
            else Debug.Log("IDE review passed.");
            EditorApplication.Exit(failed?1:0);
        }
    }
}
