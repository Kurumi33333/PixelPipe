using UnityEngine;

namespace EchoDemo
{
    /// <summary>Keeps a character the same world height whichever clip plays: clips of one character can be drawn at
    /// different native sizes (e.g. an idle from the design sheet at 140 px, walks at 75 px), so the sprite holder is
    /// rescaled per clip texture. Heights are measured in the editor (opaque pixel rows, max over the clip's frames).</summary>
    public class EchoKeepHeight : MonoBehaviour
    {
        public float target = 2.5f, ppu = 32f;
        public Texture2D[] clips; public float[] heightPx;
        SpriteRenderer sr; Texture last;

        void Awake() { sr = GetComponent<SpriteRenderer>(); }

        void LateUpdate()
        {
            if (!sr || !sr.sprite || sr.sprite.texture == last) return;
            last = sr.sprite.texture;
            int i = System.Array.IndexOf(clips, last);
            if (i < 0 || heightPx[i] <= 0) return;
            float s = target / (heightPx[i] / ppu);
            transform.localScale = new Vector3(Mathf.Sign(transform.localScale.x) * s, s, s);
        }
    }
}
