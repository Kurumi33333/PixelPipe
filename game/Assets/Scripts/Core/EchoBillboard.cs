using UnityEngine;

namespace EchoDemo
{
    /// <summary>Upright billboard: tilts with the camera pitch, never rolls (Octopath-style).</summary>
    [ExecuteAlways]
    public class EchoBillboard : MonoBehaviour
    {
        void LateUpdate()
        {
            var cam = Camera.main; if (!cam) return;
            transform.rotation = Quaternion.Euler(cam.transform.eulerAngles.x, 0, 0);
        }
    }
}
