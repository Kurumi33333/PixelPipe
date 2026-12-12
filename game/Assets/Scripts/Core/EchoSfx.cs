using System.Collections.Generic;
using UnityEngine;

namespace EchoDemo
{
    /// <summary>Sound effects by name. Recorded CC0 takes (Resources/Sfx, handbook §518) are used where they exist; the rest are still
    /// synthesised in code (filtered noise, sweeps and bells shaped by envelopes, handbook §208).</summary>
    public static class EchoSfx
    {
        const int Rate = 32000;
        static readonly Dictionary<string, AudioClip> cache = new();
        static AudioListener listener; static readonly List<AudioSource> pool = new();

        static AudioClip Make(string name, float secs, System.Func<float, float, float> f)
        {
            if (cache.TryGetValue(name, out var c)) return c;
            int n = (int)(secs * Rate); var d = new float[n];
            for (int i = 0; i < n; i++) { float t = i / (float)Rate; d[i] = Mathf.Clamp(f(t, t / secs), -1f, 1f); }
            c = AudioClip.Create(name, n, 1, Rate, false); c.SetData(d, 0); cache[name] = c; return c;
        }

        static float lp;   // one-pole low-pass state for the noise effects
        static float Noise(float cutoff) { lp += (Random.value * 2 - 1 - lp) * cutoff; return lp; }
        static float Env(float k, float attack, float pow) => Mathf.Min(1f, k / attack) * Mathf.Pow(1 - k, pow);

        // Recorded sounds (handbook §518): Resources/Sfx/ID_N.wav, several takes per id, one picked at random on every play.
        // An id without recordings falls back to the synthesised clip below.
        static readonly Dictionary<string, AudioClip[]> recorded = new();
        static AudioClip[] Takes(string id)
        {
            if (recorded.TryGetValue(id, out var t)) return t;
            var list = new List<AudioClip>();
            for (int i = 0; i < 8; i++) { var c = Resources.Load<AudioClip>("Sfx/" + id + "_" + i); if (!c) break; list.Add(c); }
            return recorded[id] = list.ToArray();
        }
        public static bool Recorded(string id) => Takes(id).Length > 0;

        public static AudioClip Get(string id)
        {
            var takes = Takes(id); if (takes.Length > 0) return takes[Random.Range(0, takes.Length)];
            return Synth(id);
        }

        static AudioClip Synth(string id)
        {
            switch (id)
            {
                case "whoosh": return Make(id, 0.35f, (t, k) => Noise(0.05f + 0.35f * Mathf.Sin(k * Mathf.PI)) * 2.6f * Env(k, 0.2f, 1.5f));
                case "cast": return Make(id, 0.4f, (t, k) => Mathf.Sin(t * 2 * Mathf.PI * Mathf.Lerp(380, 900, k * k)) * 0.35f * Env(k, 0.05f, 1.2f) + Noise(0.1f) * 0.6f * Env(k, 0.1f, 2f));
                case "charge": return Make(id, 1.2f, (t, k) => Mathf.Sin(t * 2 * Mathf.PI * Mathf.Lerp(180, 520, k)) * 0.14f * Mathf.Min(1f, k * 6f) + Noise(0.06f) * 0.35f * k);
                case "splash": return Make(id, 0.5f, (t, k) => (Noise(0.5f) * 1.6f + Noise(0.12f) * 1.5f) * Env(k, 0.02f, 2.2f) * (0.7f + 0.3f * Mathf.Sin(t * 90)));
                case "hit": return Make(id, 0.22f, (t, k) => (Mathf.Sin(t * 2 * Mathf.PI * Mathf.Lerp(190, 70, k)) * 0.8f + Noise(0.5f) * 0.7f) * Env(k, 0.01f, 3f));
                case "slash": return Make(id, 0.25f, (t, k) => Noise(0.08f + 0.5f * k) * 2.4f * Env(k, 0.35f, 1.8f));
                case "zap": return Make(id, 0.35f, (t, k) => (Mathf.Sign(Mathf.Sin(t * 2 * Mathf.PI * Mathf.Lerp(1400, 300, k) * (1 + 0.2f * Mathf.Sin(t * 120)))) * 0.28f + Noise(0.6f) * 0.5f) * Env(k, 0.01f, 2f));
                case "chime": return Make(id, 0.9f, (t, k) => (Mathf.Sin(t * 2 * Mathf.PI * 880) + 0.6f * Mathf.Sin(t * 2 * Mathf.PI * 1320) + 0.3f * Mathf.Sin(t * 2 * Mathf.PI * 1760)) * 0.2f * Env(k, 0.005f, 2.5f));
                case "hurt": return Make(id, 0.3f, (t, k) => (Mathf.Sin(t * 2 * Mathf.PI * Mathf.Lerp(260, 110, k)) * 0.7f + Noise(0.3f) * 0.6f) * Env(k, 0.01f, 2f));
                case "alert": return Make(id, 0.22f, (t, k) => { bool a = t < 0.07f; float f = a ? 1568f : 1109f * (1f + Mathf.Sin(t * 70f) * 0.012f); float lt = a ? t : t - 0.07f; float e = Mathf.Min(1f, lt / 0.003f) * Mathf.Exp(-lt * (a ? 18f : 14f)) * (1f - k * 0.3f); return (Mathf.Sin(t * 2 * Mathf.PI * f) + 0.45f * Mathf.Sin(t * 2 * Mathf.PI * f * 2f) + 0.25f * Mathf.Sin(t * 2 * Mathf.PI * f * 3f)) * 0.22f * e; });   // two sharp stabs a tritone apart: tense and quick (§537)
                case "warn": return Make(id, 0.45f, (t, k) => Mathf.Sin(t * 2 * Mathf.PI * Mathf.Lerp(150, 320, k) + Mathf.Sin(t * 30) * 2) * 0.3f * Env(k, 0.2f, 1.2f));
                case "vanish": return Make(id, 0.7f, (t, k) => (Mathf.Sin(t * 2 * Mathf.PI * Mathf.Lerp(500, 120, k)) * 0.3f + Noise(0.15f) * 0.8f) * Env(k, 0.02f, 1.4f));
                case "hop": return Make(id, 0.15f, (t, k) => Mathf.Sin(t * 2 * Mathf.PI * Mathf.Lerp(500, 900, k)) * 0.35f * Env(k, 0.02f, 2f));
                case "splashsoil": return Make(id, 0.4f, (t, k) => (Noise(0.2f) * 1.6f) * Env(k, 0.05f, 2f));
                case "hiss": return Make(id, 0.8f, (t, k) => Noise(0.6f) * 1.6f * Env(k, 0.05f, 1.2f));
                case "ui_hover": return Make(id, 0.040f, (t, k) => (Mathf.Sin(t * 2 * Mathf.PI * Mathf.Lerp(1320f, 1580f, k)) * 0.42f + Noise(0.38f) * 0.14f) * Env(k, 0.08f, 2.4f));
                case "ui_active": return Make(id, 0.110f, (t, k) =>
                {
                    float f = t < 0.036f ? 659.25f : 987.77f;
                    float lt = t < 0.036f ? t : t - 0.036f;
                    float env = Mathf.Min(1f, lt / 0.004f) * Mathf.Exp(-lt * 26f) * (1f - k * 0.25f);
                    return (Mathf.Sin(t * 2 * Mathf.PI * f) * 0.48f + Mathf.Sin(t * 2 * Mathf.PI * f * 2f) * 0.16f + Noise(0.25f) * (t < 0.012f ? 0.25f : 0f)) * env;
                });
                case "ui_back": return Make(id, 0.090f, (t, k) =>
                {
                    float f = t < 0.032f ? 440f : 329.63f;
                    float lt = t < 0.032f ? t : t - 0.032f;
                    float env = Mathf.Min(1f, lt / 0.005f) * Mathf.Exp(-lt * 28f) * (1f - k * 0.3f);
                    return (Mathf.Sin(t * 2 * Mathf.PI * f) * 0.44f + Noise(0.14f) * 0.12f) * env;
                });
                case "ui_open": return Make(id, 0.125f, (t, k) =>
                {
                    float f = t < 0.045f ? 587.33f : 880f;
                    float env = Env(k, 0.12f, 2.0f);
                    return (Mathf.Sin(t * 2 * Mathf.PI * f) * 0.32f + Noise(0.28f) * 0.45f) * env;
                });
                case "ui_close": return Make(id, 0.105f, (t, k) =>
                {
                    float f = t < 0.04f ? 880f : 587.33f;
                    float env = Env(k, 0.08f, 2.2f);
                    return (Mathf.Sin(t * 2 * Mathf.PI * f) * 0.30f + Noise(0.20f) * 0.38f) * env;
                });
                case "break": return Make(id, 0.38f, (t, k) =>
                {
                    float sub = Mathf.Sin(t * 2 * Mathf.PI * Mathf.Lerp(155f, 46f, k)) * 0.85f * Env(k, 0.01f, 2.6f);
                    float glass = (Mathf.Sin(t * 2 * Mathf.PI * 1760f) + 0.7f * Mathf.Sin(t * 2 * Mathf.PI * 2489f) + 0.5f * Mathf.Sin(t * 2 * Mathf.PI * 3322f)) * 0.28f * Env(k, 0.005f, 3.2f);
                    float crack = Noise(0.75f) * 0.9f * Env(k, 0.005f, 4.0f);
                    return sub + glass + crack;
                });
            }
            return null;
        }

        static readonly string[] All = { "whoosh", "cast", "charge", "splash", "hit", "slash", "zap", "chime", "hurt", "warn", "vanish", "hop", "splashsoil", "hiss", "ui_hover", "ui_active", "ui_back", "ui_open", "ui_close", "break", "fire", "ice", "chargefire", "chargewind", "castfire", "castwind", "wind", "crit", "chip", "pickup", "heal", "chain", "toggle", "error", "success", "levelup", "revive", "vslime", "vshade", "vbeetle", "vbeast", "vfrog", "vbird", "vbat", "vsnake", "vdie", "alert" };

        static float lastUiHoverAt = -10f;
        public static void PlayUiHover(float vol = 0.24f, float pitch = 1f)
        {
            float now = Time.unscaledTime;
            if (now - lastUiHoverAt < 0.045f) return;
            lastUiHoverAt = now;
            Play("ui_hover", vol, pitch);
        }
        public static void PlayUiActive(float vol = 0.48f, float pitch = 1f) => Play("ui_active", vol, pitch);
        public static void PlayUiBack(float vol = 0.42f, float pitch = 1f) => Play("ui_back", vol, pitch);
        public static void PlayUiOpen(float vol = 0.46f) => Play("ui_open", vol, 1f);
        public static void PlayUiClose(float vol = 0.42f) => Play("ui_close", vol, 1f);

        /// <summary>Synthesise every clip while the scene loads: doing it lazily on first play cost a frame hitch on the first hit / cast / impact.</summary>
        public static void Warm() { foreach (var id in All) Get(id); }

        /// <summary>Plays an effect now (2D, a small pool of sources); `pitch` varies it a little so repeats do not sound alike.</summary>
        public static void Play(string id, float vol = 0.7f, float pitch = 1f)
        {
            var c = Get(id); if (!c) return;
            if (!listener) { listener = Object.FindFirstObjectByType<AudioListener>(); if (!listener && Camera.main) listener = Camera.main.gameObject.AddComponent<AudioListener>(); }
            AudioSource s = null; foreach (var p in pool) if (p && !p.isPlaying) { s = p; break; }
            if (!s) { var o = new GameObject("sfx"); Object.DontDestroyOnLoad(o); s = o.AddComponent<AudioSource>(); s.spatialBlend = 0; pool.Add(s); }
            // callers tuned their pitch for the synthesised clips (0.7 .. 1.8); a recording bent that far sounds wrong, so it is held near its own pitch
            if (Recorded(id)) pitch = Mathf.Clamp(pitch, 0.8f, 1.3f);
            s.pitch = pitch * Random.Range(0.95f, 1.05f); s.volume = vol; s.clip = c; s.Play();
        }

        /// <summary>A seamless recorded bed that plays until its object is destroyed (the charge being held, §520). The caller drives
        /// volume and pitch every frame. Null when the id has no recording.</summary>
        public static AudioSource Bed(string id)
        {
            var takes = Takes(id); if (takes.Length == 0) return null;
            var o = new GameObject("sfx-bed-" + id); var s = o.AddComponent<AudioSource>(); s.spatialBlend = 0; s.clip = takes[0]; s.volume = 0f; s.loop = true; s.Play(); return s;
        }

        /// <summary>A looping source for the charge sound; stop it by destroying the returned source's object.</summary>
        public static AudioSource Loop(string id, float vol)
        {
            var c = Get(id); if (!c) return null; var o = new GameObject("sfx-loop"); var s = o.AddComponent<AudioSource>(); s.spatialBlend = 0; s.clip = c; s.volume = vol; s.loop = false; s.Play(); return s;
        }
    }
}
