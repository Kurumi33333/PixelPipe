using UnityEngine;

namespace EchoDemo
{
    /// <summary>Sizes a character once, for every clip alike: world height `target` belongs to the standing pose (`refPx`, the
    /// opaque rows of the idle sheet), and each clip is then drawn at exactly the pixel size the workbench approved.
    /// A crouched or battle pose is therefore lower than idle, a raised-arm attack taller, as the hand-tuned frames say
    /// (handbook §514; before that every clip was rescaled to the same height and the workbench sizes were nullified).</summary>
    public class EchoKeepHeight : MonoBehaviour
    {
        public float target = 2.5f, ppu = 32f;
        public float refPx;                                // standing height in pixels (idle sheet), baked by EchoBuilder
        public Texture2D[] clips; public float[] heightPx; // kept for older scenes; refPx is derived from the idle clips when unset

        void Awake()
        {
            if (refPx <= 0 && clips != null && heightPx != null)
                for (int i = 0; i < clips.Length && i < heightPx.Length; i++)
                    if (clips[i] && clips[i].name.StartsWith("idle_") && heightPx[i] > refPx) refPx = heightPx[i];
        }

        void LateUpdate()
        {
            if (refPx <= 0) return;
            float s = target / (refPx / ppu);
            var c = transform.localScale; float sx = Mathf.Sign(c.x == 0 ? 1 : c.x) * s;
            if (!Mathf.Approximately(c.x, sx) || !Mathf.Approximately(c.y, s)) transform.localScale = new Vector3(sx, s, s);
        }
    }
}
