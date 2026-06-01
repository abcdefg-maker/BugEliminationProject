using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using TMPro;

namespace BugElimination
{
    public class DialogueManager : MonoBehaviour
    {
        private const float PortraitLeftX = -300f;
        private const float PortraitRightX = 300f;

        [Header("UI 元素")]
        public TextMeshProUGUI nameText;
        public TextMeshProUGUI nameTextInBottom;
        public TextMeshProUGUI dialogueText;
        public Image characterImage;
        public GameObject dialoguePanel;
        public GameObject canvasForDialogue;

        [Header("对话参数")]
        public float typingSpeed = 0.03f;

        [Header("角色语音")]
        public AudioSource audioSource;
        public AudioClip defaultVoiceClip;

        [Header("选项分支 UI（节点图模式使用）")]
        public GameObject choicePanel;          // 选项面板根节点
        public Button choiceButtonPrefab;       // 选项按钮预制体（含一个 TextMeshProUGUI 子物体）
        public Transform choiceButtonParent;    // 选项按钮的父容器

        public System.Action onDialogueEnd;

        private AudioClip currentVoiceClip;
        private DialogueData currentDialogue;
        private int currentIndex;
        private bool isTyping;
        private Coroutine typingCoroutine;

        // 节点图模式状态
        private bool _nodeMode;
        private readonly Dictionary<string, DialogueNode> _nodeMap = new Dictionary<string, DialogueNode>();
        private DialogueNode _currentNode;
        private bool _awaitingChoice;
        private readonly List<GameObject> _choiceButtons = new List<GameObject>();

        private void Start()
        {
            canvasForDialogue.SetActive(false);

            if (audioSource == null)
            {
                audioSource = gameObject.AddComponent<AudioSource>();
                audioSource.playOnAwake = false;
                audioSource.loop = true;
            }
        }

        public void StartDialogue(DialogueData dialogue)
        {
            canvasForDialogue.SetActive(true);
            currentDialogue = dialogue;
            currentIndex = 0;
            _awaitingChoice = false;
            HideChoices();

            // 有节点图则走节点模式，否则照常播放线性 lines
            _nodeMode = (dialogue.nodes != null && dialogue.nodes.Count > 0);

            if (_nodeMode)
            {
                BuildNodeMap(dialogue);
                string startId = string.IsNullOrEmpty(dialogue.entryNodeId)
                    ? dialogue.nodes[0].nodeId
                    : dialogue.entryNodeId;
                EnterNode(startId);
            }
            else if (dialogue.lines != null && dialogue.lines.Count > 0)
            {
                ShowLine(dialogue.lines[currentIndex]);
            }
            else
            {
                // 无台词的“纯 flag 对话”：直接结束并应用 flag，避免空列表越界
                EndDialogue();
            }
        }

        // -------------------- 节点图 --------------------
        private void BuildNodeMap(DialogueData dialogue)
        {
            _nodeMap.Clear();
            foreach (var node in dialogue.nodes)
            {
                if (node == null || string.IsNullOrEmpty(node.nodeId)) continue;
                if (!_nodeMap.ContainsKey(node.nodeId))
                    _nodeMap[node.nodeId] = node;
                else
                    Debug.LogWarning($"【DialogueManager】重复的 nodeId：{node.nodeId}，已忽略后者。");
            }
        }

        private void EnterNode(string nodeId)
        {
            if (string.IsNullOrEmpty(nodeId) || !_nodeMap.TryGetValue(nodeId, out _currentNode))
            {
                EndDialogue();
                return;
            }

            currentIndex = 0;
            if (_currentNode.lines == null || _currentNode.lines.Count == 0)
            {
                // 空台词节点：直接进入末尾处理（选项/跳转/结束）
                AdvanceFromNodeEnd();
                return;
            }

            ShowLine(_currentNode.lines[currentIndex]);
        }

        private void AdvanceFromNodeEnd()
        {
            // 节点台词播完后：优先选项，其次自动跳转，否则结束整段对话
            if (_currentNode.choices != null && _currentNode.choices.Count > 0)
            {
                ShowChoices(_currentNode);
            }
            else if (!string.IsNullOrEmpty(_currentNode.nextNodeId))
            {
                EnterNode(_currentNode.nextNodeId);
            }
            else
            {
                EndDialogue();
            }
        }

        // -------------------- 台词显示（线性 / 节点共用）--------------------
        private void ShowLine(DialogueLine line)
        {
            if (typingCoroutine != null) StopCoroutine(typingCoroutine);

            nameText.text = line.speakerName;
            nameTextInBottom.text = line.speakerName;

            if (line.speakerPortrait != null)
            {
                characterImage.sprite = line.speakerPortrait;
                characterImage.gameObject.SetActive(true);
            }
            else
            {
                characterImage.gameObject.SetActive(false);
            }

            currentVoiceClip = line.voiceClip != null ? line.voiceClip : defaultVoiceClip;

            typingCoroutine = StartCoroutine(TypeSentence(line.text));
        }

        private IEnumerator TypeSentence(string sentence)
        {
            isTyping = true;
            dialogueText.text = "";

            if (currentVoiceClip != null && audioSource != null)
            {
                audioSource.clip = currentVoiceClip;
                audioSource.Play();
            }

            foreach (char letter in sentence)
            {
                dialogueText.text += letter;
                yield return new WaitForSeconds(typingSpeed);
            }

            if (audioSource != null && audioSource.isPlaying)
            {
                audioSource.Stop();
            }

            isTyping = false;
        }

        public void NextSentence()
        {
            if (isTyping) return;
            if (_awaitingChoice) return;

            currentIndex++;

            if (_nodeMode)
            {
                if (_currentNode != null && currentIndex < _currentNode.lines.Count)
                    ShowLine(_currentNode.lines[currentIndex]);
                else
                    AdvanceFromNodeEnd();
            }
            else
            {
                if (currentIndex < currentDialogue.lines.Count)
                    ShowLine(currentDialogue.lines[currentIndex]);
                else
                    EndDialogue();
            }
        }

        // -------------------- 选项分支 --------------------
        private void ShowChoices(DialogueNode node)
        {
            if (audioSource != null && audioSource.isPlaying) audioSource.Stop();

            _awaitingChoice = true;
            ClearChoiceButtons();

            if (choicePanel != null) choicePanel.SetActive(true);

            if (choiceButtonPrefab == null || choiceButtonParent == null)
            {
                Debug.LogError("【DialogueManager】未配置 choiceButtonPrefab / choiceButtonParent，无法显示选项。");
                return;
            }

            foreach (var choice in node.choices)
            {
                // 按 requireFlag 过滤：未满足条件的选项不显示
                if (!string.IsNullOrEmpty(choice.requireFlag))
                {
                    if (GameStateManager.Instance == null ||
                        !GameStateManager.Instance.CheckFlag(choice.requireFlag))
                        continue;
                }

                Button btn = Instantiate(choiceButtonPrefab, choiceButtonParent);
                btn.gameObject.SetActive(true);

                var label = btn.GetComponentInChildren<TextMeshProUGUI>();
                if (label != null) label.text = choice.choiceText;

                DialogueChoice captured = choice; // 闭包捕获当前选项
                btn.onClick.AddListener(() => OnChoiceSelected(captured));

                _choiceButtons.Add(btn.gameObject);
            }
        }

        private void OnChoiceSelected(DialogueChoice choice)
        {
            ApplyFlags(choice.flagsToSet, choice.flagsToRemove);

            _awaitingChoice = false;
            HideChoices();

            if (string.IsNullOrEmpty(choice.targetNodeId))
                EndDialogue();
            else
                EnterNode(choice.targetNodeId);
        }

        private void HideChoices()
        {
            ClearChoiceButtons();
            if (choicePanel != null) choicePanel.SetActive(false);
        }

        private void ClearChoiceButtons()
        {
            foreach (var go in _choiceButtons)
                if (go != null) Destroy(go);
            _choiceButtons.Clear();
        }

        // -------------------- 结束 / flag --------------------
        private void EndDialogue()
        {
            if (audioSource != null && audioSource.isPlaying) audioSource.Stop();

            _awaitingChoice = false;
            HideChoices();

            // 对话结束后修改剧情状态
            if (currentDialogue != null)
                ApplyFlags(currentDialogue.flagsToSet, currentDialogue.flagsToRemove);

            canvasForDialogue.SetActive(false);

            onDialogueEnd?.Invoke();
            onDialogueEnd = null;
        }

        /// <summary>
        /// 统一的 flag 应用：先 set 后 remove。节点选项与对话结束共用。
        /// </summary>
        private void ApplyFlags(List<string> toSet, List<string> toRemove)
        {
            bool hasWork = (toSet != null && toSet.Count > 0) || (toRemove != null && toRemove.Count > 0);
            if (!hasWork) return;

            if (GameStateManager.Instance == null)
            {
                Debug.LogError("【DialogueManager】GameStateManager.Instance 为 null，无法应用 flag。");
                return;
            }

            if (toSet != null)
                foreach (var flag in toSet) GameStateManager.Instance.SetFlag(flag);

            if (toRemove != null)
                foreach (var flag in toRemove) GameStateManager.Instance.RemoveFlag(flag);
        }

        private void Update()
        {
            if (_awaitingChoice) return;
            if (dialoguePanel.activeSelf && Input.GetMouseButtonDown(0))
            {
                NextSentence();
            }
        }

        public void SetCharacterSide(bool isLeft)
        {
            RectTransform rt = characterImage.GetComponent<RectTransform>();
            Vector2 pos = rt.anchoredPosition;
            pos.x = isLeft ? PortraitLeftX : PortraitRightX;
            rt.anchoredPosition = pos;
        }
    }
}
