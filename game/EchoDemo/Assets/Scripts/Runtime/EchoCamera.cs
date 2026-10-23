using UnityEngine;

namespace EchoDemo
{
    public class EchoCamera : MonoBehaviour
    {
        public Transform target; public Vector3 offset = new Vector3(0, 11f, -14f); public float follow = 5f;
        void LateUpdate()
        {
            if (!target) return;
            transform.position = Vector3.Lerp(transform.position, target.position + offset, 1 - Mathf.Exp(-follow * Time.deltaTime));
        }
    }
}
