/*
 * @Author: your name
 * @Description: 创建样例的可编辑模板，重复搭建时保持作者对资产的修改
 * @Date: 2026-12-15 11:59:00
 */
using UnityEditor;
using UnityEngine;
using Bogu.Ide.Entry;
using Bogu.Ide.Core;

namespace Bogu.Ide.Editor
{
    public static class SandboxDefinition
    {
        // 首次新建后由作者编辑该资产。重建场景时保持稳定的 GUID。
        public static IdeProjectAsset GetOrCreate()
        {
            const string path="Assets/BoguIde/Config/StampBatch.asset";
            var asset=AssetDatabase.LoadAssetAtPath<IdeProjectAsset>(path);
            if(asset)return asset;
            asset=ScriptableObject.CreateInstance<IdeProjectAsset>();
            asset.Import(DemoProject.Create());
            AssetDatabase.CreateAsset(asset,path);
            AssetDatabase.SaveAssets();
            return asset;
        }
    }
}
