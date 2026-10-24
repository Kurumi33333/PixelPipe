using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace EchoDemo
{
    /// <summary>Follow camera. Mouse wheel / [ ] zoom between 0.7x and 1.3x of the framing; during a conversation it pushes in
    /// (OT2 does the same). The depth-of-field focus distance follows, so the tilt-shift look holds at every zoom.</summary>
    public class EchoCamera : MonoBehaviour
    {
        public Transform target; public Vector3 offset = new Vector3(0, 11f, -14f); public float follow = 5f;
        public float zoom = 1f, talkZoom = 0.78f; float cur = 1f, baseFocus = -1f;
        DepthOfField dof;

        void Start()
        {
            foreach (var v in FindObjectsByType<Volume>(FindObjectsSortMode.None))
                if (v.sharedProfile && v.sharedProfile.TryGet(out DepthOfField d) && d.focusDistance.overrideState) { dof = d; baseFocus = d.focusDistance.value; break; }
        }

        void LateUpdate()
        {
            if (!target) return;
            float wheel = Input.mouseScrollDelta.y; if (Mathf.Abs(wheel) > 0.01f) zoom -= wheel * 0.06f;
            if (Input.GetKey(KeyCode.LeftBracket)) zoom -= Time.deltaTime * 0.5f; if (Input.GetKey(KeyCode.RightBracket)) zoom += Time.deltaTime * 0.5f;
            zoom = Mathf.Clamp(zoom, 0.7f, 1.3f);
            float want = EchoHud.InDialogue ? zoom * talkZoom : zoom;
            cur = Mathf.Lerp(cur, want, 1 - Mathf.Exp(-4f * Time.deltaTime));
            transform.position = Vector3.Lerp(transform.position, target.position + offset * cur, 1 - Mathf.Exp(-follow * Time.deltaTime));
            if (dof != null) dof.focusDistance.value = baseFocus * cur;
        }
    }
}
