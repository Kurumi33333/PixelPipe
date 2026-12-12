using UnityEngine;

namespace EchoDemo
{
    /// <summary>The pixelfx "Exclamation" over a creature's head: locked on by something big, danger, or a charged attack coming (handbook §532).</summary>
    public static class EchoAlert
    {
        static readonly System.Collections.Generic.Dictionary<int, float> last = new System.Collections.Generic.Dictionary<int, float>();

        /// <param name="headY">height of the head above the transform's feet</param><param name="gap">minimum seconds between two marks on the same creature</param>
        public static void Show(Transform who, float headY, float gap = 1.2f, bool sound = false)
        {
            if (!who) return;
            int id = who.GetInstanceID();
            if (last.TryGetValue(id, out float t) && Time.time - t < gap) return;
            last[id] = Time.time;
            var fx = EchoPixelFx.Play("exclamation", who.position + Vector3.up * headY, 3.0f);
            if (!fx) return;
            fx.transform.SetParent(who, true);
            if (sound) EchoSfx.Play("alert", 0.55f);
        }
    }
}
