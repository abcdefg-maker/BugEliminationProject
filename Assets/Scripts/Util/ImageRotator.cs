using UnityEngine;

namespace BugElimination
{
    public class ImageRotator : MonoBehaviour
    {
        [Header("旋转设置")]
        [Tooltip("旋转轴（默认 Z 轴，适合 2D 平面旋转）")]
        public Vector3 rotationAxis = Vector3.forward;

        [Tooltip("旋转速度（度/秒）")]
        public float rotationSpeed = 90f;

        private void Update()
        {
            transform.Rotate(rotationAxis, rotationSpeed * Time.deltaTime, Space.Self);
        }
    }
}
