/*
 * @Author: your name
 * @Description: 独立场景构建入口与平台检查，沿用本地构建目标，不修改场景清单
 * @Date: 2026-12-15 11:59:00
 */
using System;
using System.IO;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace Bogu.Ide.Editor
{
    // 编辑器中显式调用，批处理先检测模块，缺失时不触发下载。
    public static class SandboxBuild
    {
        private const string ScenePath="Assets/BoguIde/Scenes/IdeSandbox.unity";
        private static bool Available(BuildTarget target)=>
            BuildPipeline.IsBuildTargetSupported(BuildTargetGroup.Standalone,target);

        // 将实际模块状态保留作独立验收证据。
        public static void CheckPlatforms()
        {
            string status="Unity "+Application.unityVersion+"\nActive: "+EditorUserBuildSettings.activeBuildTarget+
                "\nStandaloneWindows64: "+Available(BuildTarget.StandaloneWindows64)+
                "\nStandaloneOSX: "+Available(BuildTarget.StandaloneOSX);
            Debug.Log(status);
            if(Application.isBatchMode)
            {
                Directory.CreateDirectory(".harness/reports");
                File.WriteAllText(".harness/reports/Platforms.txt",status+"\n");
            }
        }

        // 单场景独立包。每次构建使用新目录，避免覆盖上次产物和用户文件。
        [MenuItem("Tools/Bogu IDE/Build Windows x64 Sandbox")]
        public static void Windows()
        {
            Build(BuildTarget.StandaloneWindows64,"BoguIde.exe");
        }

        // 本机播放器用于隔离验证原生构建中的模块边界和 C 运行时。
        public static void Mac()
        {
            Build(BuildTarget.StandaloneOSX,"BoguIde.app");
        }

        private static void Build(BuildTarget target,string name)
        {
            if(!Available(target) || EditorUserBuildSettings.activeBuildTarget!=target)
                throw new InvalidOperationException("Install support and select this build target first: "+target);
            if(!File.Exists(ScenePath))throw new FileNotFoundException("Missing sandbox scene.",ScenePath);
            string folder=Path.Combine(".harness","builds",target+"-"+DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fff"));
            if(Directory.Exists(folder))throw new IOException("Output directory already exists.");
            Directory.CreateDirectory(folder);
            var report=BuildPipeline.BuildPlayer(new BuildPlayerOptions {
                scenes=new[]{ScenePath},target=target,locationPathName=Path.Combine(folder,name),
                options=BuildOptions.StrictMode
            });
            if(report.summary.result!=BuildResult.Succeeded)
                throw new InvalidOperationException("Sandbox player build failed: "+report.summary.result);
            Debug.Log("Sandbox player created: "+report.summary.outputPath);
        }
    }
}
