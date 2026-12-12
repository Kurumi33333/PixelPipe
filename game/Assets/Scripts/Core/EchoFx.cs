using UnityEngine;

namespace EchoDemo
{
    /// <summary>Shared runtime effect helpers: a soft-disc material (Sprites/Default, so no extra shader in the build), a ring sprite, one-shot bursts.</summary>
    public static class EchoFx
    {
        static Material glow, pm; static Sprite disc, ring;
        public static Material Glow { get { if (!glow) glow = new Material(Shader.Find("Sprites/Default")); return glow; } }

        public static Sprite Disc
        {
            get
            {
                if (disc) return disc;
                var t = new Texture2D(64, 64, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
                for (int y = 0; y < 64; y++) for (int x = 0; x < 64; x++) { float d = Vector2.Distance(new Vector2(x, y), new Vector2(31.5f, 31.5f)) / 31.5f; float a = Mathf.Clamp01(1 - d); t.SetPixel(x, y, new Color(1, 1, 1, Mathf.Clamp01(a * a * 1.4f))); }
                t.Apply(); return disc = Sprite.Create(t, new Rect(0, 0, 64, 64), new Vector2(0.5f, 0.5f), 64f);
            }
        }

        public static Sprite Ring
        {
            get
            {
                if (ring) return ring;
                var t = new Texture2D(128, 128, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
                for (int y = 0; y < 128; y++) for (int x = 0; x < 128; x++) { float d = Vector2.Distance(new Vector2(x, y), new Vector2(63.5f, 63.5f)) / 63.5f; float a = Mathf.Clamp01(1 - Mathf.Abs(d - 0.9f) * 14f); t.SetPixel(x, y, new Color(1, 1, 1, a)); }
                t.Apply(); return ring = Sprite.Create(t, new Rect(0, 0, 128, 128), new Vector2(0.5f, 0.5f), 64f);
            }
        }

        /// <summary>Particle material: Sprites/Default with the soft disc texture.</summary>
        public static Material SpriteMat() { if (!pm) pm = new Material(Shader.Find("Sprites/Default")) { mainTexture = Disc.texture }; return pm; }

        /// <summary>One-shot burst of soft particles at a point (world space, fades out, optional gravity).</summary>
        public static void Burst(Vector3 pos, Color col, int n, float speed, float size, float life, float gravity = 0.4f, float spreadUp = 0.6f)
        {
            var o = new GameObject("burst"); o.transform.position = pos; var ps = o.AddComponent<ParticleSystem>(); ps.Stop();
            var m = ps.main; m.loop = false; m.playOnAwake = false; m.startLifetime = new ParticleSystem.MinMaxCurve(life * 0.6f, life); m.startSpeed = new ParticleSystem.MinMaxCurve(speed * 0.4f, speed);
            m.startSize = new ParticleSystem.MinMaxCurve(size * 0.6f, size); m.startColor = col; m.gravityModifier = gravity; m.simulationSpace = ParticleSystemSimulationSpace.World; m.maxParticles = Mathf.Max(8, n);
            var em = ps.emission; em.enabled = false;
            var sh = ps.shape; sh.shapeType = ParticleSystemShapeType.Sphere; sh.radius = 0.15f;
            var vel = ps.velocityOverLifetime; vel.enabled = true; vel.space = ParticleSystemSimulationSpace.World; vel.x = new ParticleSystem.MinMaxCurve(0, 0); vel.z = new ParticleSystem.MinMaxCurve(0, 0); vel.y = new ParticleSystem.MinMaxCurve(0, spreadUp * speed);
            var sz = ps.sizeOverLifetime; sz.enabled = true; sz.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(new Keyframe(0, 1), new Keyframe(1, 0.2f)));
            var cl = ps.colorOverLifetime; cl.enabled = true;
            var g = new Gradient(); g.SetKeys(new[] { new GradientColorKey(Color.white, 0), new GradientColorKey(Color.white, 1) }, new[] { new GradientAlphaKey(1, 0), new GradientAlphaKey(0, 1) }); cl.color = g;
            var r = o.GetComponent<ParticleSystemRenderer>(); r.sharedMaterial = SpriteMat(); r.renderMode = ParticleSystemRenderMode.Billboard;
            ps.Emit(n); Object.Destroy(o, life + 0.6f);
        }

        /// <summary>A continuous emitter on a parent, pointing up (flames, smoke, drips).</summary>
        public static ParticleSystem Emitter(Transform parent, Vector3 local, Color col, float rate, float life, float speed, float size, float gravity, float radius = 0.2f, float angle = 12f)
        {
            var o = new GameObject("emit"); o.transform.SetParent(parent, false); o.transform.localPosition = local; o.transform.localRotation = Quaternion.Euler(-90, 0, 0);
            var ps = o.AddComponent<ParticleSystem>(); ps.Stop();
            var m = ps.main; m.loop = true; m.startLifetime = new ParticleSystem.MinMaxCurve(life * 0.6f, life); m.startSpeed = new ParticleSystem.MinMaxCurve(speed * 0.6f, speed); m.startSize = new ParticleSystem.MinMaxCurve(size * 0.6f, size);
            m.startColor = col; m.gravityModifier = gravity; m.simulationSpace = ParticleSystemSimulationSpace.World; m.maxParticles = 120;
            var em = ps.emission; em.rateOverTime = rate;
            var sh = ps.shape; sh.shapeType = ParticleSystemShapeType.Cone; sh.angle = angle; sh.radius = radius;
            var sz = ps.sizeOverLifetime; sz.enabled = true; sz.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(new Keyframe(0, 0.6f), new Keyframe(0.3f, 1f), new Keyframe(1, 0.1f)));
            var cl = ps.colorOverLifetime; cl.enabled = true;
            var g = new Gradient(); g.SetKeys(new[] { new GradientColorKey(Color.white, 0), new GradientColorKey(Color.white, 1) }, new[] { new GradientAlphaKey(0, 0), new GradientAlphaKey(1, 0.15f), new GradientAlphaKey(0, 1) }); cl.color = g;
            var r = o.GetComponent<ParticleSystemRenderer>(); r.sharedMaterial = SpriteMat(); r.renderMode = ParticleSystemRenderMode.Billboard;
            return ps;
        }
    }
}
