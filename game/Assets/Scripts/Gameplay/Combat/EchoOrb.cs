using UnityEngine;

namespace EchoDemo
{
    /// <summary>The water-ball projectile: flies level above the ground, stops on the first solid (or at max range), then splashes.
    /// Size, speed, damage, splash radius and shove all scale with the charge (0..1).</summary>
    public class EchoOrb : MonoBehaviour
    {
        Vector3 dir; float speed, radius, charge, travelled, range, dmgMul = 1f, areaMul = 1f; int form, element; readonly System.Collections.Generic.HashSet<EchoTarget> hitSet = new();

        public static void Launch(Vector3 from, Vector3 dir, float charge, float maxDist, int form = 0)
        {
            var o = new GameObject("orb"); o.transform.position = from; var b = o.AddComponent<EchoOrb>();
            b.dir = dir; b.charge = charge; b.speed = Mathf.Lerp(15f, 10f, charge); b.radius = Mathf.Lerp(0.22f, 0.7f, charge); b.range = Mathf.Min(Mathf.Lerp(14f, 20f, charge), maxDist); b.form = form; b.element = form == 3 ? 1 : form == 4 ? 2 : 0;
            if (form == 1) { b.speed = Mathf.Lerp(24f, 30f, charge); b.radius = Mathf.Lerp(0.12f, 0.26f, charge); b.range = Mathf.Min(Mathf.Lerp(18f, 26f, charge), maxDist + 4f); b.dmgMul = 2.2f; b.areaMul = 0.45f; }   // compressed: small, fast, hard
            else if (form == 3) { b.speed = Mathf.Lerp(12f, 9f, charge); b.radius = Mathf.Lerp(0.25f, 0.55f, charge); b.range = Mathf.Min(Mathf.Lerp(13f, 18f, charge), maxDist); }   // fire: a hot slow ball
            else if (form == 4) { b.speed = Mathf.Lerp(20f, 24f, charge); b.radius = Mathf.Lerp(0.35f, 0.6f, charge); b.range = Mathf.Min(Mathf.Lerp(11f, 17f, charge), maxDist + 3f); }   // wind: a piercing gust
            else if (form == 2) { b.speed = Mathf.Lerp(9f, 7f, charge); b.radius = Mathf.Lerp(0.4f, 0.9f, charge); b.range = Mathf.Min(Mathf.Lerp(7f, 11f, charge), maxDist); b.dmgMul = 0.45f; b.areaMul = 1.9f; }   // mist: slow, short, wide, soaks a crowd
            var visual = new GameObject("Visual"); visual.transform.SetParent(o.transform, false);
            string effect = form == 3 ? "fireball" : form == 4 ? "wind-blade" : form == 2 ? "water-mist" : form == 1 ? "water-bolt" : "water-orb";
            float height = form == 3 ? Mathf.Lerp(2.8f, 4.2f, charge) : form == 4 ? Mathf.Lerp(2.2f, 3.2f, charge) : form == 2 ? Mathf.Lerp(2.4f, 4f, charge) : form == 1 ? Mathf.Lerp(1.4f, 2.4f, charge) : Mathf.Lerp(1.3f, 2.5f, charge);
            var fx = EchoPixelFx.Attach(visual, effect, height, true, false, form == 0 ? 24f : 0f, form == 0, 70);
            if (fx && form != 0) fx.FaceDirection(dir);
        }

        void Update()
        {
            float step = speed * Time.deltaTime; var p = transform.position;
            if (Physics.SphereCast(p, radius * 0.8f, dir, out var hit, step + 0.05f, ~(1 << EchoTerrain.WalkLayer), QueryTriggerInteraction.Ignore)) { Impact(hit.point - dir * radius * 0.5f); return; }
            if (element == 2)   // the gust passes through, hurting each target once
                foreach (var t in EchoTarget.All.ToArray())
                    if (t.Hp > 0 && !hitSet.Contains(t) && Vector2.Distance(new Vector2(p.x, p.z), new Vector2(t.transform.position.x, t.transform.position.z)) < radius + 0.9f)
                    { hitSet.Add(t); t.Gust(Mathf.RoundToInt(Mathf.Lerp(12, 30, charge) * Random.Range(0.9f, 1.1f)), dir); EchoPixelFx.Play("wind-impact", t.transform.position + Vector3.up, 2f); EchoStory.Fire("magic_hit"); EchoSfx.Play("whoosh", 0.4f, 1.4f); }
            p += dir * step; travelled += step;
            float gy = EchoTerrain.Height(p.x, p.z); p.y = Mathf.Lerp(p.y, gy + 1.05f, 0.35f);   // hugs the ground a little above it
            transform.position = p;
            if (travelled > range) Impact(p);
        }

        void Impact(Vector3 at)
        {
            if (element == 2) { EchoPixelFx.Play("wind-impact", at, 2.5f); EchoWorld.Blast(at, 1.2f, 0, dir, 2); Destroy(gameObject); return; }
            if (element == 1)
            {
                EchoSfx.Play("hit", 0.7f, 0.7f); EchoSfx.Play("hiss", 0.35f, 1.5f); EchoCamera.Punch(0.01f + charge * 0.03f, 0.04f);
                EchoWorld.Blast(new Vector3(at.x, EchoTerrain.Height(at.x, at.z), at.z), Mathf.Lerp(1.0f, 2.2f, charge), Mathf.RoundToInt(Mathf.Lerp(10, 36, charge) * Random.Range(0.9f, 1.15f)), dir, 1);
                EchoPixelFx.Play("fire-impact", new Vector3(at.x, EchoTerrain.Height(at.x, at.z), at.z), Mathf.Lerp(4f, 6f, charge));
                Destroy(gameObject); return;
            }
            var d = Mathf.Lerp(1.0f, 3.0f, charge) * areaMul; EchoSfx.Play("splashsoil", 0.5f + charge * 0.3f, 1.1f - charge * 0.3f);
            EchoWorld.Splash(new Vector3(at.x, EchoTerrain.Height(at.x, at.z), at.z), d, Mathf.RoundToInt(Mathf.Lerp(10, 48, charge) * dmgMul * Random.Range(0.9f, 1.15f)), Mathf.Lerp(2.5f, 7f, charge) * (form == 1 ? 0.5f : 1f), dir);
            EchoPixelFx.Play("splash", new Vector3(at.x, EchoTerrain.Height(at.x, at.z), at.z), Mathf.Lerp(2.5f, 4.5f, charge));
            Destroy(gameObject);
        }
    }
}
