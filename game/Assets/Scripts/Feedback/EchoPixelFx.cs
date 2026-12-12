using System.Collections.Generic;
using UnityEngine;

namespace EchoDemo
{
    /// <summary>Plays a PixelFX sprite sheet (Resources/Pixelfx/NAME.png + NAME.json, MIT, patch-gg/pixelfx) on a SpriteRenderer.
    /// Preserves the workbench palette, timing and anchor, with optional roll and flip.</summary>
    [RequireComponent(typeof(SpriteRenderer))]
    public sealed class EchoPixelFx : MonoBehaviour
    {
        [System.Serializable] class Root { public Meta meta; }
        [System.Serializable] class Meta { public Inner pixelfx; }
        [System.Serializable] class Inner { public float fps; public bool loop; public int frames; public int[] frameSize; public int[] pivot; public int columns; }

        sealed class Sheet { public Sprite[] frames, glow; public float fps; public bool loop; }
        static readonly Dictionary<string, Sheet> cache = new Dictionary<string, Sheet>();
        static Material mat;

        SpriteRenderer sr, glowSr, shadeSr, haloSr; Sheet sheet; float t; bool destroyOnEnd;
        public float RollDegrees; public bool Billboard = true;
        /// <summary>Playback speed (1 = the sheet's own fps) and the frame in view: creatures hold, hurry and sync their movement to a loop (handbook §546).</summary>
        public float Speed = 1f;
        public int Frame => sheet == null ? 0 : Mathf.Min((int)t, sheet.frames.Length - 1);
        public int FrameCount => sheet == null ? 0 : sheet.frames.Length;
        public void Seek(int frame) { if (sheet != null) t = Mathf.Clamp(frame, 0, sheet.frames.Length - 1) + 0.01f; }
        public float FrameHeightPx => sheet == null ? 0f : sheet.frames[0].rect.height;

        /// <summary>Spawn a free-standing effect. height = world units for one frame's height.</summary>
        public static EchoPixelFx Play(string name, Vector3 pos, float height, bool? loop = null, bool flipX = false, float cropBottom = 0f, bool centrePivot = false, int order = 74)
        {
            var go = new GameObject("PixelFx-" + name);
            go.transform.position = pos;
            var fx = Attach(go, name, height, loop, flipX, cropBottom, centrePivot, order);
            if (!fx) Destroy(go);
            return fx;
        }

        public static EchoPixelFx Attach(GameObject go, string name, float height, bool? loop = null, bool flipX = false, float cropBottom = 0f, bool centrePivot = false, int order = 74)
        {
            var fx = go.GetComponent<EchoPixelFx>() ?? go.AddComponent<EchoPixelFx>();
            fx.sr = go.GetComponent<SpriteRenderer>();
            fx.sheet = Load(name, cropBottom, centrePivot);
            if (fx.sheet == null) { Destroy(fx); return null; }
            fx.sr.sharedMaterial = BodyFor(name); fx.sr.sortingOrder = order; fx.sr.color = Color.white; fx.sr.flipX = flipX;
            fx.sr.sprite = fx.sheet.frames[0];
            fx.t = 0f;
            fx.SetHeight(height);
            fx.AddGlow(name); fx.AddHalo(name);
            fx.destroyOnEnd = !(loop ?? fx.sheet.loop);
            return fx;
        }

        public static bool Preload(string name) => Load(name, 0f, false) != null;

        static readonly System.Collections.Generic.Dictionary<string, Material> occl = new System.Collections.Generic.Dictionary<string, Material>();
        static Material Occluded(Material src, float push)
        {
            string k = src.GetInstanceID() + "|" + push; Material m;
            if (!occl.TryGetValue(k, out m) || !m) { m = new Material(src) { name = src.name + " occluded" }; m.SetFloat("_ZT", 4f); m.SetFloat("_Push", push); occl[k] = m; }
            return m;
        }
        /// <summary>Let scenery in front (a bridge parapet, a wall) hide this effect: depth-tested, pulled `push` metres to the camera so the ground at its feet does not cut it (§552).</summary>
        public void Occlude(float push)
        {
            sr.sharedMaterial = Occluded(sr.sharedMaterial, push);
            if (glowSr) glowSr.sharedMaterial = Occluded(glowSr.sharedMaterial, push);
            if (shadeSr) shadeSr.sharedMaterial = Occluded(shadeSr.sharedMaterial, push);
            if (haloSr) haloSr.sharedMaterial = Occluded(haloSr.sharedMaterial, push);
        }

        public void SetSortingOrder(int order)
        {
            if (sr) sr.sortingOrder = order;
            if (glowSr) glowSr.sortingOrder = order + 1;
            if (shadeSr) shadeSr.sortingOrder = order - 1;
            if (haloSr) haloSr.sortingOrder = order - 1;
        }

        static Material shadeMat;
        static Material ShadeMat => shadeMat ? shadeMat : shadeMat = new Material(Shader.Find("Echo/PixelShade"));
        // The light layer is added on top of the scene. On the bright ground a full-strength add washes the body out
        // (the library demos on a dark backdrop), so each sheet has its own strength (handbook §544/§545):
        // hits and sparks keep their punch, translucent bodies (bubbles, mist, water) get less.
        static readonly System.Collections.Generic.Dictionary<string, float> glowGain = new System.Collections.Generic.Dictionary<string, float>
        {
            { "blunt-hit", 0.85f }, { "cast-hit", 0.85f }, { "crit-hit", 0.85f }, { "hit-spark", 0.85f }, { "hit-lines", 0.85f }, { "parry", 0.85f },
            { "sword-slash", 0.8f }, { "punch-thrust", 0.8f }, { "collect-burst", 0.8f }, { "fire-impact", 0.8f }, { "exclamation", 0.9f },
            { "water-orb", 0.45f }, { "water-mist", 0.4f }, { "water-jet", 0.5f }, { "wave-crash", 0.4f }, { "splash", 0.45f },
            { "poof", 0.4f }, { "mob-poof", 0.4f }, { "curse", 0.5f }, { "status-stunned", 0.6f },
        };
        static readonly System.Collections.Generic.Dictionary<float, Material> glowMats = new System.Collections.Generic.Dictionary<float, Material>();
        static Material GlowFor(string name)
        {
            float g; if (!glowGain.TryGetValue(name, out g)) g = 0.55f;
            Material m; if (!glowMats.TryGetValue(g, out m) || !m) glowMats[g] = m = MakeGlow(0f, g);
            return m;
        }
        static Material MakeGlow(float blur, float gain) { var m = new Material(Shader.Find("Echo/PixelGlow")); m.SetFloat("_Blur", blur); m.SetFloat("_Gain", gain); return m; }

        static bool IsLivingCritter(string n) =>
            !string.IsNullOrEmpty(n) && n.StartsWith("critter-") && n != "critter-wisp" && n != "critter-ghost";

        /// <summary>The glow layer of the sheet (name-light.png): drawn additively over the scene, sharp and as a soft halo (handbook §538).</summary>
        void AddGlow(string name)
        {
            if (IsLivingCritter(name)) return;   // ambient animals use scene lighting (_Lit), never additive spell glow
            if (sheet == null || sheet.glow == null) return;
            glowSr = MakeLayer("glow", GlowFor(name), sr.sortingOrder + 1);   // exactly the library's own composite: light added on top, no blur (§539)
            glowSr.sprite = sheet.glow[0];
            shadeSr = MakeLayer("shade", ShadeMat, sr.sortingOrder - 1); shadeSr.sprite = sheet.frames[0];   // dark pad under the glow (§540)
        }

        // §602 halo: the body's own shape blurred wide in the element colour, added under it (element effects only).
        static readonly System.Collections.Generic.Dictionary<string, Material> haloMats = new System.Collections.Generic.Dictionary<string, Material>();
        public static float HaloGain = 1.6f, HaloRadius = 7f;
        void AddHalo(string name)
        {
            var tn = Tint(name); if (tn.a <= 0f) return;
            Material m; if (!haloMats.TryGetValue(name, out m) || !m)
            { m = new Material(Shader.Find("Echo/PixelHalo")) { name = "PixelFx halo " + name }; m.SetColor("_Tint", new Color(tn.r, tn.g, tn.b, 1f)); haloMats[name] = m; }
            m.SetFloat("_Gain", HaloGain); m.SetFloat("_Rad", HaloRadius);
            haloSr = MakeLayer("halo", m, sr.sortingOrder - 1); haloSr.sprite = sr.sprite;
        }

        SpriteRenderer MakeLayer(string n, Material m, int order)
        {
            var g = new GameObject(n); g.transform.SetParent(transform, false);
            var r = g.AddComponent<SpriteRenderer>(); r.sharedMaterial = m; r.sortingOrder = order; return r;
        }

        public void SetHeight(float height)
        {
            if (sheet == null) return;
            var frame = sheet.frames[0];
            transform.localScale = Vector3.one * (height / frame.rect.height) * frame.pixelsPerUnit;
        }

        /// <summary>Project a world-space attack direction onto the billboard, keeping the tail behind its leading edge.</summary>
        public void FaceDirection(Vector3 direction)
        {
            var cam = Camera.main;
            float x = cam ? Vector3.Dot(direction, cam.transform.right) : direction.x;
            float y = cam ? Vector3.Dot(direction, cam.transform.up) : direction.z;
            bool left = x < 0f;
            sr.flipX = left;
            RollDegrees = Mathf.Atan2(y, Mathf.Abs(x)) * Mathf.Rad2Deg * (left ? -1f : 1f);
        }

        // §598 HDR emission of the body's brightest pixels (the scene Bloom, threshold 1.0, turns it into a glow): impact flashes and magic burn hot,
        // translucent water and smoke only a little, so they stay readable on the bright ground. 1 = no emission.
        static readonly System.Collections.Generic.Dictionary<string, float> emit = new System.Collections.Generic.Dictionary<string, float>
        {
            { "blunt-hit", 3.4f }, { "cast-hit", 3.4f }, { "crit-hit", 4.2f }, { "hit-spark", 3.8f }, { "hit-lines", 3.2f }, { "parry", 3.8f },
            { "sword-slash", 3.2f }, { "punch-thrust", 3.0f }, { "collect-burst", 3.4f }, { "fire-impact", 3.6f }, { "exclamation", 3.0f },
            { "level-up", 3.6f }, { "heal", 3.0f }, { "curse", 2.6f }, { "status-stunned", 2.4f },
            { "crit-pop", 1.25f }, { "dmg-pop", 1.15f },
            { "water-orb", 2.2f }, { "water-jet", 2.2f }, { "splash", 1.8f }, { "wave-crash", 1.6f }, { "water-mist", 1.3f },
            { "poof", 1.0f }, { "mob-poof", 1.0f },
            { "critter-bird", 1.0f }, { "critter-butterfly", 1.0f }, { "critter-frog", 1.0f }, { "critter-bat", 1.0f }, { "critter-snake", 1.0f }, { "critter-slime", 1.0f },
            { "critter-ghost", 1.3f }, { "critter-wisp", 1.8f },
        };
        const float EmitDefault = 2.6f;   // custom-palette effects (charge, muzzle, burst, fireball, wind ...) are all magic: hot by default
        static readonly System.Collections.Generic.Dictionary<string, Material> bodyMats = new System.Collections.Generic.Dictionary<string, Material>();
        // §599 element tint for whitish hot cores (a = strength): effects whose palette tops out near white would otherwise glow white.
        public static Color Tint(string n)
        {
            if (n.Contains("fire") || n.Contains("torch")) return new Color(1f, .5f, .12f, .9f);
            if (n.Contains("water") || n.Contains("splash") || n.Contains("wave")) return new Color(.2f, .65f, 1f, .9f);
            if (n.Contains("wind")) return new Color(.4f, 1f, .7f, .85f);
            if (n.Contains("heal") || n.Contains("level")) return new Color(.55f, 1f, .5f, .5f);
            if (n.Contains("poison")) return new Color(.55f, 1f, .25f, .6f);
            if (n.Contains("lightning")) return new Color(.6f, .6f, 1f, .6f);
            if (n.Contains("ice")) return new Color(.5f, .85f, 1f, .6f);
            if (!n.StartsWith("critter-") && n != "crit-pop" && n != "dmg-pop" && (n.Contains("crit") || n.Contains("collect") || n.Contains("spark"))) return new Color(1f, .78f, .25f, .5f);
            return new Color(1, 1, 1, 0);
        }
        static Material BodyFor(string name)
        {
            float e; if (!emit.TryGetValue(name, out e)) e = EmitDefault;
            bool lit = IsLivingCritter(name);
            var tn = Tint(name); string k = e + "|" + tn + "|" + (lit ? "lit" : "fx");
            Material m; if (!bodyMats.TryGetValue(k, out m) || !m) { m = new Material(Shader.Find("Echo/PixelSprite")) { name = "PixelFx body " + k }; m.SetFloat("_Emit", e); m.SetColor("_Tint", tn); m.SetFloat("_Lit", lit ? 1f : 0f); if (lit) m.renderQueue = (int)UnityEngine.Rendering.RenderQueue.AlphaTest; bodyMats[k] = m; }
            return m;
        }   // ZTest Always: a vertical billboard standing on the ground is not clipped by the terrain in front of its lower half (§541)

        static Sheet Load(string name, float cropBottom, bool centrePivot)
        {
            string key = name + "|" + cropBottom + "|" + centrePivot;
            if (cache.TryGetValue(key, out var hit)) return hit;
            var tex = Resources.Load<Texture2D>("Pixelfx/" + name);
            var json = Resources.Load<TextAsset>("Pixelfx/" + name);
            if (!tex || !json) { Debug.LogWarning("[PixelFx] missing sheet " + name); cache[key] = null; return null; }
            tex.filterMode = FilterMode.Point;
            var m = JsonUtility.FromJson<Root>(json.text).meta.pixelfx;
            int w = m.frameSize[0], h = m.frameSize[1];
            float ch = h - cropBottom;
            var pivot = centrePivot ? new Vector2(0.5f, 0.5f) : new Vector2(m.pivot[0] / (float)w, Mathf.Clamp01((h - m.pivot[1] - cropBottom) / ch));
            var frames = new Sprite[m.frames];
            for (int i = 0; i < m.frames; i++)
            {
                int cx = i % m.columns, cy = i / m.columns;
                // texture origin is bottom-left; sheet rows run top-down. Crop removes the bottom of each frame.
                var rect = new Rect(cx * w, tex.height - (cy + 1) * h + cropBottom, w, ch);
                frames[i] = Sprite.Create(tex, rect, pivot, 100f, 0, SpriteMeshType.FullRect);
            }
            var sheet = new Sheet { frames = frames, fps = m.fps, loop = m.loop };
            var gtex = Resources.Load<Texture2D>("Pixelfx/" + name + "-light");
            if (gtex)
            {
                gtex.filterMode = FilterMode.Point;
                sheet.glow = new Sprite[m.frames];
                for (int i = 0; i < m.frames; i++)
                {
                    int cx = i % m.columns, cy = i / m.columns;
                    sheet.glow[i] = Sprite.Create(gtex, new Rect(cx * w, gtex.height - (cy + 1) * h + cropBottom, w, ch), pivot, 100f, 0, SpriteMeshType.FullRect);
                }
            }
            cache[key] = sheet;
            return sheet;
        }

        void Update()
        {
            if (sheet == null) return;
            t += Time.deltaTime * sheet.fps * Speed;
            int i = (int)t;
            if (i >= sheet.frames.Length)
            {
                if (destroyOnEnd) { Destroy(gameObject); return; }
                t %= sheet.frames.Length; i = (int)t;
            }
            sr.sprite = sheet.frames[i];
            if (haloSr) { haloSr.sprite = sr.sprite; haloSr.flipX = sr.flipX; }
            if (glowSr) { glowSr.sprite = sheet.glow[i]; glowSr.flipX = sr.flipX; shadeSr.sprite = sheet.frames[i]; shadeSr.flipX = sr.flipX; }
        }

        void LateUpdate()
        {
            // SpriteRenderer.flipX mirrors the sprite by itself. The scale / half-turn mirror of §550 flipped it a second time, so a bird flying
            // west still faced east (§553): the billboard is only turned to the camera, never mirrored here.
            if (!Billboard) return;
            var cam = Camera.main; if (!cam) return;
            transform.rotation = cam.transform.rotation * Quaternion.Euler(0, 0, RollDegrees);
        }
    }
}
