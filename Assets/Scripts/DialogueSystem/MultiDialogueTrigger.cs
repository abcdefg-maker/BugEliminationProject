using System.Collections.Generic;
using UnityEngine;

namespace BugElimination
{
    public class MultiDialogueTrigger : MonoBehaviour
    {
        [Header("�Ի�ϵͳ����")]
        public DialogueManager dialogueManager;          // ��� DialogueManager
        public List<DialogueStageEntry> dialogueStages;  // ��ζԻ�

        private void OnTriggerEnter2D(Collider2D other)
        {
            if (!other.CompareTag(GameConstants.Tags.Player)) return;

            DialogueData selected = GetCurrentDialogue();
            if (selected != null)
            {
                dialogueManager.StartDialogue(selected);
            }
            else
            {
                Debug.Log("û�з��������ĶԻ����Բ��š�");
            }
        }

        private DialogueData GetCurrentDialogue()
        {
            return DialogueStageResolver.Resolve(dialogueStages);
        }
    }
}
