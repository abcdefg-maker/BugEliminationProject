using System.Collections.Generic;
using UnityEngine.Serialization;

namespace BugElimination
{
    public interface IDialogueStage
    {
        string UnlockFlag { get; }
        bool RequireUnlock { get; }
        DialogueData Dialogue { get; }
    }

    /// <summary>
    /// 通用的对话阶段配置项。
    /// 由 NPC、MultiDialogueTrigger 等共用，避免各自重复定义同结构的嵌套类。
    /// dialogueData 上的 [FormerlySerializedAs("dialogue")] 用于兼容 NPC 旧字段名，
    /// 合并后场景里已配置的引用不会丢失。
    /// </summary>
    [System.Serializable]
    public class DialogueStageEntry : IDialogueStage
    {
        public string unlockFlag;
        public bool requireUnlock;
        [FormerlySerializedAs("dialogue")]
        public DialogueData dialogueData;

        string IDialogueStage.UnlockFlag => unlockFlag;
        bool IDialogueStage.RequireUnlock => requireUnlock;
        DialogueData IDialogueStage.Dialogue => dialogueData;
    }

    public static class DialogueStageResolver
    {
        public static DialogueData Resolve<T>(List<T> stages) where T : IDialogueStage
        {
            DialogueData result = null;

            foreach (var stage in stages)
            {
                if (stage.RequireUnlock)
                {
                    if (GameStateManager.Instance != null &&
                        GameStateManager.Instance.CheckFlag(stage.UnlockFlag))
                    {
                        result = stage.Dialogue;
                    }
                }
                else
                {
                    result = stage.Dialogue;
                }
            }

            return result;
        }
    }
}
