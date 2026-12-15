/*
 * @Author: your name
 * @Description: 把设计基准切分成可在非播放状态检查的场景、窗口、面板、行和图形终端预制体。
 * @Date: 2026-12-15 12:00:00
 */

using System.IO;
using Bogu.Ide.Entry;
using Bogu.Ide.UnityUI;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using static Bogu.Ide.UnityUI.IdePanel;

namespace Bogu.Ide.Editor
{
    public static class SandboxBuilder
    {
        private const string Root = "Assets/BoguIde/";
        private const string Prefabs = Root + "Prefabs/";
        private const string ScenePath = Root + "Scenes/IdeSandbox.unity";

        [MenuItem("Tools/Bogu IDE/Rebuild Sandbox")]
        public static void Build()
        {
            if (!Application.isBatchMode && !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            var camera = new GameObject("Main Camera", typeof(Camera)).GetComponent<Camera>();
            camera.tag = "MainCamera";
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color32(18, 19, 20, 255);
            camera.orthographic = true;
            camera.transform.position = Vector3.back * 10;
            new GameObject("EventSystem", typeof(EventSystem), typeof(StandaloneInputModule));

            var frame = LoadLayers("Frame", 11);
            var terminal = LoadLayers("Terminal", 14);
            var label = SaveTemplate(MakeLine("PixelRow", MakeTypeface()));
            var tab = SaveTemplate(MakeLine("FileTab", label.typeface));
            var code = SaveTemplate(MakeLine("CodeRow", label.typeface));
            var sheet = SaveTemplate(Slice(null, "ArchivePaper", terminal[6], 384, 393, 58, 71));
            var actor = SaveTemplate(BuildStage(terminal, label, sheet));
            var root = Rect(null, "IdeSandbox");
            var canvas = root.gameObject.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            // 线性颜色空间下让着色器执行颜色转换，避免暗色窗格在顶点阶段被量化。
            canvas.vertexColorAlwaysGammaSpace = true;
            var scaler = root.gameObject.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(960, 540);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.Expand;
            root.gameObject.AddComponent<GraphicRaycaster>();
            var view = root.gameObject.AddComponent<IdeView>();
            var host = root.gameObject.AddComponent<IdeHost>();
            host.projectAsset = SandboxDefinition.GetOrCreate();
            view.figures = LoadLayers("Guide", 4);
            view.icons = LoadIcons();
            view.window = Rect(root, "Workspace");
            Center(view.window);
            for (int i = 0; i <= 3; i++)
                Slice(view.window, new[] { "Base", "Dividers", "Quick Open", "Navigation" }[i], frame[i], 0, 0, 960, 540);
            Slice(view.window, "Status Icons", frame[9], 0, 0, 960, 540);
            var top = Panel(view.window, "Menu Bar", label, 0);
            view.top = top;
            view.status = Panel(view.window, "Status", label, 0);
            view.activity = Panel(view.window, "Activity", label, 0x191A1B);
            Slice(view.activity.transform, "Activity Icons", frame[4], 0, 36, 47, 479, 0, 0);
            view.sidebar = Panel(view.window, "Explorer", label, 0x191A1B);
            view.sidebarMenu = Slice(view.sidebar.transform, "Explorer Actions", frame[5], 200, 48, 22, 11);
            view.tree = Panel(view.window, "Files and Results", label, 0x191A1B);
            view.outline = Panel(view.window, "Breakpoints and Outline", label, 0x191A1B);
            view.mainTabs = Panel(view.window, "Document Tabs", tab, 0x191A1B);
            view.tabAccent = Slice(view.mainTabs.transform, "Active Tab", frame[6], 232, 36, 136, 34, 0, 0);
            view.tools = Panel(view.window, "Editor Tools", label, 0x191A1B);
            Slice(view.tools.transform, "Run and Split", frame[7], 803, 44, 141, 18, 153, 8);
            view.referenceTabs = Panel(view.window, "Reference Tabs", tab, 0x191A1B);
            view.mainPath = Panel(view.window, "Breadcrumb", label, 0x121314);
            view.referencePath = Panel(view.window, "Reference Path", label, 0x121314);
            view.source = Panel(view.window, "Source", code, 0x121314);
            view.reference = Panel(view.window, "Read Only", code, 0x121314);
            view.terminalHeader = Panel(view.window, "Terminal Controls", label, 0x191A1B);
            view.dockTools = Slice(view.terminalHeader.transform, "Dock Tools", frame[8], 880, 359, 63, 22);
            view.dockSplit = Slice(view.terminalHeader.transform, "Split", frame[8], 793, 359, 18, 21);
            view.terminal = Panel(view.window, "Console and Cases", label, 0x191A1B);
            view.graphics = Panel(view.window, "Graphics Viewport", label, 0x17243B);
            view.stage = ((GameObject)PrefabUtility.InstantiatePrefab(actor.gameObject, view.graphics.transform)).GetComponent<ArchiveStage>();
            view.dividers = Panel(view.window, "Resize Handles", label, 0);
            view.dividers.background.raycastTarget = false;
            view.hoverLight = Rect(view.window, "Button Hover").gameObject.AddComponent<RawImage>();
            view.hoverLight.color = new Color32(228, 228, 228, 22);
            view.hoverLight.raycastTarget = false;
            view.hoverLight.gameObject.SetActive(false);
            // Frame10 是旧版装饰层的透明占位图，不参与当前窗口绘制。
            view.find = Panel(view.window, "Search", label, 0x202122);
            view.overlay = Panel(view.window, "Menu and Prompt", label, 0x202122);
            view.tooltip = Panel(view.window, "Hover", label, 0x202122);
            view.desktop = Rect(root, "Sandbox Launcher");
            Center(view.desktop);
            view.launcher = Panel(view.desktop, "Restore or Reopen", label, 0x202122);

            // 预览与运行使用相同的数据入口，场景不保存调试会话或真实执行的替代结果。
            using (var preview = IdeHost.CreatePreviewSession())
            {
                view.Bind(preview);
                view.Unbind();
            }
            PrefabUtility.SaveAsPrefabAssetAndConnect(root.gameObject, Prefabs + "IdeWindow.prefab", InteractionMode.AutomatedAction);
            if (!EditorSceneManager.SaveScene(scene, ScenePath)) throw new IOException("Could not save the IDE sandbox scene.");
            AssetDatabase.SaveAssets();
            Debug.Log("Bogu IDE sandbox built.");
        }

        private static Texture2D[] LoadLayers(string group, int length)
        {
            var layers = new Texture2D[length];
            for (int i = 0; i < length; i++)
            {
                string image = group == "Guide" ? new[] { "工单印章", "归档柜", "文件夹", "盖章机" }[i] : group + i.ToString("00");
                string path = Root + "Art/" + image + ".png";
                layers[i] = LoadTexture(path);
            }
            return layers;
        }

        private static Texture2D[] LoadIcons()
        {
            const string folder = Root + "Art/Icons/";
            var files = Directory.GetFiles(folder, "*.png");
            System.Array.Sort(files, System.StringComparer.Ordinal);
            var icons = new Texture2D[files.Length];
            for (int i = 0; i < files.Length; i++)
                icons[i] = LoadTexture(folder + Path.GetFileName(files[i]), true);
            return icons;
        }

        private static Texture2D LoadTexture(string path, bool readable = false)
        {
            var importer = (TextureImporter)AssetImporter.GetAtPath(path);
            if (!importer) throw new FileNotFoundException("Workspace texture is missing.", path);
            // 只有独立图标需要在运行时提取像素。框架和图形终端使用原有纹理切片。
            if (importer.textureType != TextureImporterType.Default || importer.isReadable != readable ||
                importer.textureCompression != TextureImporterCompression.Uncompressed ||
                importer.npotScale != TextureImporterNPOTScale.None || importer.mipmapEnabled ||
                importer.filterMode != FilterMode.Point || importer.wrapMode != TextureWrapMode.Clamp ||
                !importer.alphaIsTransparency)
            {
                importer.textureType = TextureImporterType.Default;
                importer.textureCompression = TextureImporterCompression.Uncompressed;
                importer.npotScale = TextureImporterNPOTScale.None;
                importer.mipmapEnabled = false;
                importer.filterMode = FilterMode.Point;
                importer.wrapMode = TextureWrapMode.Clamp;
                importer.alphaIsTransparency = true;
                importer.isReadable = readable;
                importer.SaveAndReimport();
            }
            return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
        }

        private static IdeTypeface MakeTypeface()
        {
            const string path = Root + "Art/IdeTypeface.asset";
            var font = AssetDatabase.LoadAssetAtPath<IdeTypeface>(path);
            if (!font)
            {
                font = ScriptableObject.CreateInstance<IdeTypeface>();
                AssetDatabase.CreateAsset(font, path);
            }
            const string fallback = Root + "Fonts/ipix_12px.ttf";
            var importer = (TrueTypeFontImporter)AssetImporter.GetAtPath(fallback);
            if (importer.fontRenderingMode != FontRenderingMode.HintedRaster)
            {
                importer.fontRenderingMode = FontRenderingMode.HintedRaster;
                importer.SaveAndReimport();
            }
            font.fallback = AssetDatabase.LoadAssetAtPath<Font>(fallback);
            font.glyphs = AssetDatabase.LoadAssetAtPath<TextAsset>(Root + "Fonts/WorkspacePixels.bytes");
            EditorUtility.SetDirty(font);
            return font;
        }

        private static T SaveTemplate<T>(T item) where T : Component
        {
            var prefab = PrefabUtility.SaveAsPrefabAsset(item.gameObject, Prefabs + item.name + ".prefab");
            Object.DestroyImmediate(item.gameObject);
            return prefab.GetComponent<T>();
        }

        private static RectTransform Rect(Transform parent, string name)
        {
            var t = (RectTransform)new GameObject(name, typeof(RectTransform)).transform;
            t.SetParent(parent, false);
            t.gameObject.layer = 5;
            Place(t, 0, 0, 960, 540);
            return t;
        }

        private static void Center(RectTransform t)
        {
            t.anchorMin = t.anchorMax = t.pivot = new Vector2(0.5f, 0.5f);
            t.anchoredPosition = Vector2.zero;
        }

        private static PixelLine MakeLine(string name, IdeTypeface face)
        {
            var t = Rect(null, name);
            Place(t, 0, 0, 960, 21);
            t.gameObject.AddComponent<CanvasRenderer>();
            var label = t.gameObject.AddComponent<PixelLine>();
            label.typeface = face;
            label.raycastTarget = false;
            var fallback = Rect(t, "ipix");
            fallback.anchorMax = Vector2.one;
            fallback.anchorMin = Vector2.zero;
            fallback.sizeDelta = Vector2.zero;
            fallback.gameObject.AddComponent<CanvasRenderer>();
            label.extra = fallback.gameObject.AddComponent<IpixFallback>();
            label.extra.owner = label;
            label.extra.raycastTarget = false;
            fallback.gameObject.SetActive(false);
            if (name == "CodeRow")
            {
                label.figure = Rect(t, "README Figure").gameObject.AddComponent<RawImage>();
                label.figure.raycastTarget = false;
                label.figure.gameObject.SetActive(false);
            }
            return label;
        }

        private static IdePanel Panel(Transform parent, string name, PixelLine row, int rgb)
        {
            var t = Rect(parent, name);
            var panel = t.gameObject.AddComponent<IdePanel>();
            panel.background = t.gameObject.AddComponent<RawImage>();
            panel.background.color = new Color32((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb, rgb == 0 ? (byte)0 : (byte)255);
            t.gameObject.AddComponent<RectMask2D>();
            panel.rowTemplate = row;
            return panel;
        }

        private static RawImage Slice(Transform parent, string name, Texture2D texture,
            int x, int y, int w, int h, int? dx = null, int? dy = null)
        {
            var t = Rect(parent, name);
            Place(t, dx ?? x, dy ?? y, w, h);
            var image = t.gameObject.AddComponent<RawImage>();
            image.texture = texture;
            image.uvRect = ArchiveStage.UV(x, y, w, h);
            image.raycastTarget = false;
            return image;
        }

        private static ArchiveStage BuildStage(Texture2D[] layers, PixelLine row, RawImage paper)
        {
            var root = Rect(null, "ArchiveStage");
            Place(root, 0, 0, 717, 127);
            var stage = root.gameObject.AddComponent<ArchiveStage>();
            stage.layers = layers;
            stage.paperTemplate = paper;
            stage.labelTemplate = row;
            var bg = stage.room = Slice(root, "Archive Room", layers[0], 241, 381, 717, 127, 0, 0);
            bg.rectTransform.anchorMin = Vector2.zero;
            bg.rectTransform.anchorMax = Vector2.one;
            bg.rectTransform.sizeDelta = Vector2.zero;
            var t = stage.actors = Rect(root, "Conveyor");
            Slice(t, "Belt", layers[1], 248, 461, 708, 45, 7, 80);
            Slice(t, "Press", layers[2], 252, 399, 111, 98, 11, 18);
            Slice(t, "File Cabinet", layers[3], 849, 430, 95, 67, 608, 49);
            Slice(t, "Folder", layers[4], 875, 403, 44, 30, 634, 22);
            for (int i = 0; i < 4; i++)
                stage.arrows.Add(Slice(t, "Direction " + (i + 1), layers[5], 453 + i * 95, 427, 15, 12, 212 + i * 95, 46));
            stage.Show(717, 127, 5, null, 0);
            return stage;
        }
    }
}
