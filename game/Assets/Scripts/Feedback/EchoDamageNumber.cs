using System.Collections;
using UnityEngine;

namespace EchoDemo
{
    /// <summary>Floating combat numbers in the pixel font (handbook §517). One look per meaning:
    ///   Hit    enemy takes damage: warm white, pops and lifts
    ///   Crit   bigger, white-hot cooling to gold, over the pixelfx "CRIT" starburst, with a short shake
    ///   Hurt   the player takes damage: red "-N" over the pixelfx damage burst
    ///   Heal   green "+N";  Dot  small orange tick;  Info  a word (弹开, 闪避, 蒸汽！);  Combo  the chain counter
    /// Every number has a dark outline so it reads on grass, stone and sky alike.</summary>
    public sealed class EchoDamageNumber : MonoBehaviour
    {
        public enum Style { Hit, Crit, Hurt, Heal, Dot, Info, Combo }
        static Font font; static Material mat;
        /// <summary>Vertex colour over the alpha-only font atlas; Sprites/Default would multiply by the atlas colour, which is black.</summary>
        public static Shader TextShader => Shader.Find("Echo/WorldText") ?? Shader.Find("Sprites/Default");
        static readonly Vector2[] Outline = { new Vector2(1, 0), new Vector2(-1, 0), new Vector2(0, 1), new Vector2(0, -1) };

        TextMesh main; TextMesh[] edge; Style style; Color col; Vector3 p0; float life, size, t; Vector2 drift;

        public static void Show(Vector3 at, string text, Style style, Color? colour = null)
        {
            var f = EchoFont.Source; if (!f) return;
            if (f != font) { font = f; mat = null; }
            if (!mat || mat.mainTexture != font.material.mainTexture) mat = new Material(TextShader) { mainTexture = font.material.mainTexture };
            var o = new GameObject("num"); var n = o.AddComponent<EchoDamageNumber>();
            n.style = style; n.col = colour ?? Colour(style);
            n.size = style == Style.Crit ? 1.55f : style == Style.Dot ? 0.7f : style == Style.Combo ? 0.8f : style == Style.Info ? 0.9f : 1f;
            n.life = style == Style.Crit ? 1.15f : style == Style.Dot ? 0.6f : 0.85f;
            n.p0 = at + (style == Style.Crit || style == Style.Combo ? Vector3.zero : new Vector3(Random.Range(-0.25f, 0.25f), Random.Range(-0.08f, 0.12f), 0));
            n.drift = new Vector2(style == Style.Hit || style == Style.Dot ? Random.Range(-0.35f, 0.35f) : 0f, style == Style.Crit ? 0.35f : 0.9f);
            n.edge = new TextMesh[Outline.Length];
            for (int i = 0; i < Outline.Length; i++) n.edge[i] = Text(o.transform, text, new Vector3(Outline[i].x, Outline[i].y, 0) * 0.035f + Vector3.forward * 0.01f, 80);
            n.main = Text(o.transform, text, Vector3.zero, 81);
            if (style == Style.Crit) EchoPixelFx.Play("crit-pop", at + Vector3.up * 0.12f, 2.6f, null, false, 0f, true, 79);
            else if (style == Style.Hurt) EchoPixelFx.Play("dmg-pop", at, 2.2f, null, false, 0f, false, 79);
            n.Step(0f);
        }

        static Color Colour(Style s) => s == Style.Crit ? new Color(1f, 0.86f, 0.36f) : s == Style.Hurt ? new Color(1f, 0.36f, 0.32f) : s == Style.Heal ? new Color(0.55f, 1f, 0.6f)
            : s == Style.Dot ? new Color(1f, 0.62f, 0.28f) : s == Style.Combo ? new Color(0.6f, 0.9f, 1f) : s == Style.Info ? new Color(0.92f, 0.92f, 0.95f) : new Color(1f, 0.95f, 0.72f);

        static TextMesh Text(Transform parent, string text, Vector3 local, int order)
        {
            var g = new GameObject("t"); g.transform.SetParent(parent, false); g.transform.localPosition = local;
            var tm = g.AddComponent<TextMesh>(); tm.font = font; tm.text = text; tm.fontSize = 48; tm.characterSize = 0.08f; tm.anchor = TextAnchor.MiddleCenter; tm.alignment = TextAlignment.Center;
            var r = g.GetComponent<MeshRenderer>(); r.sharedMaterial = mat; r.sortingOrder = order;
            return tm;
        }

        void Update() { t += Time.unscaledDeltaTime; if (t >= life) { Destroy(gameObject); return; } Step(t); }

        void Step(float time)
        {
            float k = time / life;
            // punch out big, spring to size, hold, then lift away and fade over the last 45 %
            float pop = time < 0.09f ? Mathf.Lerp(style == Style.Crit ? 2.3f : 1.7f, 0.92f, time / 0.09f) : time < 0.16f ? Mathf.Lerp(0.92f, 1f, (time - 0.09f) / 0.07f) : 1f;
            float fade = Mathf.Clamp01((1f - k) / 0.45f);
            Vector3 shake = style == Style.Crit && time < 0.22f ? new Vector3(Mathf.Sin(time * 190f), Mathf.Cos(time * 230f), 0) * (0.07f * (1f - time / 0.22f)) : Vector3.zero;
            float rise = Mathf.Max(0f, k - 0.25f) / 0.75f;
            transform.position = p0 + new Vector3(drift.x * k, drift.y * rise * rise + (style == Style.Hit || style == Style.Dot ? 0.5f * Mathf.Sin(Mathf.Min(1f, k * 2.2f) * Mathf.PI * 0.5f) : 0f), 0) + shake;
            var cam = Camera.main; if (cam) transform.rotation = cam.transform.rotation;
            transform.localScale = Vector3.one * (size * pop);
            var c = style == Style.Crit ? Color.Lerp(Color.white, col, Mathf.Clamp01(time / 0.2f)) : time < 0.06f ? Color.white : col;
            main.color = new Color(c.r, c.g, c.b, fade);
            var dark = new Color(0.13f, 0.06f, 0.06f, fade * 0.95f);
            for (int i = 0; i < edge.Length; i++) edge[i].color = dark;
        }
    }
}
