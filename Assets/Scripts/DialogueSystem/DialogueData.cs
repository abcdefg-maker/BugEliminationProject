using UnityEngine;
using System.Collections.Generic;

namespace BugElimination
{
    [System.Serializable]
    public class DialogueLine
    {
        public string speakerName;       // 说话者名字
        [TextArea(2, 5)]
        public string text;              // 该句台词
        public Sprite speakerPortrait;   // 说话者头像
        public AudioClip voiceClip;      // 说话者语音（可选）
    }

    /// <summary>
    /// 节点末尾的一个分支选项：点击后跳转到 targetNodeId 指定的节点。
    /// </summary>
    [System.Serializable]
    public class DialogueChoice
    {
        public string choiceText;                          // 选项按钮显示文本
        public string targetNodeId;                        // 点击后跳转的目标节点 id（空=结束对话）
        public string requireFlag;                         // 可选：仅当该 flag 存在时才显示此选项（空=无条件显示）
        public List<string> flagsToSet = new List<string>();    // 可选：选择后设置的 flag
        public List<string> flagsToRemove = new List<string>(); // 可选：选择后移除的 flag
    }

    /// <summary>
    /// 对话节点：一段台词 + 末尾的跳转方式（选项分支 或 自动跳转）。
    /// </summary>
    [System.Serializable]
    public class DialogueNode
    {
        public string nodeId;                                       // 节点唯一 id
        public List<DialogueLine> lines = new List<DialogueLine>(); // 该节点台词（复用 DialogueLine）
        public List<DialogueChoice> choices = new List<DialogueChoice>(); // 末尾选项；为空则走 nextNodeId 自动跳转
        public string nextNodeId;                                   // 无选项时自动跳到的节点 id（空=对话结束）
    }

    [CreateAssetMenu(fileName = "DialogueData", menuName = "Dialogue/DialogueData")]
    public class DialogueData : ScriptableObject
    {
        [Header("线性对话（多角色台词，按顺序播放）")]
        public List<DialogueLine> lines = new List<DialogueLine>();

        [Header("节点图（可选，新分支系统；非空时优先于 lines）")]
        [Tooltip("配置任意数量节点即可在对话内部分叉；为空则照常播放上面的 lines")]
        public List<DialogueNode> nodes = new List<DialogueNode>();
        [Tooltip("起始节点 id；留空则取 nodes[0]")]
        public string entryNodeId;

        [Header("剧情事件控制（整段对话结束时触发）")]
        [Tooltip("对话结束后需要设置为 true 的 flag 列表")]
        public List<string> flagsToSet = new List<string>();

        [Tooltip("对话结束后需要移除的 flag 列表")]
        public List<string> flagsToRemove = new List<string>();
    }
}
