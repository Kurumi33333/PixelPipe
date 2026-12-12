using UnityEngine;

namespace EchoDemo
{
    /// <summary>Pool of short lived URP point lights plus deterministic four light grass upload.</summary>
    public static class EchoLightFlash
    {
        private const int MaxLights = 12;
        private const int GrassSlots = 4;
        private const float SlotHoldSeconds = 0.1f;
        public static int MaxConcurrent = 8;
        public static bool Enabled = true;
        private static Flash[] pool;
        private static GameObject root;
        private static int next;
        private static readonly int[] selected = { -1, -1, -1, -1 };
        private static readonly float[] selectedAt = new float[GrassSlots];
        private static readonly Vector4[] GrassPos = new Vector4[GrassSlots];
        private static readonly Vector4[] GrassCol = new Vector4[GrassSlots];

        private sealed class Flash
        {
            public GameObject gameObject;
            public Light light;
            public float intensity, duration, elapsed;
            public bool active, charge;
            public int priority;
            public float tailDuration, tailScale, glintDuration;
        }

        public static void Play(Vector3 pos, Color color, float intensity, float range, float seconds, int priority = 0)
        {
            Start(pos, color, intensity, range, seconds, priority);
        }

        public static void Fire(Vector3 pos) => Fire(pos, 1f);
        /// <summary>§602 a fire burst: a hard orange flash over the blast, then a long ember tail. power 1..2.</summary>
        public static void Fire(Vector3 pos, float power)
        {
            Flash f = Start(pos, new Color(1f, 0.42f, 0.1f), 14f * power, 6f + 2f * power, 0.4f, 1);
            if (f != null) { f.tailDuration = 0.9f; f.tailScale = 0.35f; }
        }
        /// <summary>§602 an element burst: flash then a short tail.</summary>
        public static void Burst(Vector3 pos, Color color, float intensity, float range)
        {
            Flash f = Start(pos, color, intensity, range, 0.3f, 1);
            if (f != null) { f.tailDuration = 0.45f; f.tailScale = 0.25f; }
        }

        public static void Lightning(Vector3 pos) => Start(pos, new Color(0.72f, 0.86f, 1f), 20f, 8f, 0.08f, 2);

        public static void Ice(Vector3 pos)
        {
            Flash f = Start(pos, new Color(0.25f, 0.9f, 1f), 6f, 5f, 0.2f, 1);
            if (f != null) f.glintDuration = 0.05f;
        }

        public static void ResonanceCharge(Vector3 pos)
        {
            Flash f = Start(pos, new Color(0.72f, 0.62f, 1f), 8f, 5f, 0.5f, 2);
            if (f != null) f.charge = true;
        }

        public static void ResonanceBurst(Vector3 pos) => Start(pos, new Color(0.72f, 0.9f, 1f), 22f, 7f, 0.25f, 2);

        public static void HookSceneReset()
        {
            UnityEngine.SceneManagement.SceneManager.sceneUnloaded -= OnSceneUnloaded;
            UnityEngine.SceneManagement.SceneManager.sceneUnloaded += OnSceneUnloaded;
        }

        static void OnSceneUnloaded(UnityEngine.SceneManagement.Scene scene) => ResetAll();

        /// <summary>Clear every flash, the Top-4 selection cache and the grass light globals. Called on scene unload so a
        /// previous battle's lights cannot leak into the next scene.</summary>
        public static void ResetAll()
        {
            if (pool != null)
            {
                for (int i = 0; i < pool.Length; i++)
                {
                    var f = pool[i]; if (f == null) continue;
                    f.active = false; f.charge = false;
                    if (f.light) f.light.intensity = 0f;
                    if (f.gameObject) f.gameObject.SetActive(false);
                }
            }
            for (int i = 0; i < GrassSlots; i++) { selected[i] = -1; selectedAt[i] = 0f; GrassPos[i] = Vector4.zero; GrassCol[i] = Vector4.zero; }
            Shader.SetGlobalVectorArray("_EchoLights", GrassPos);
            Shader.SetGlobalVectorArray("_EchoLightColors", GrassCol);
        }

        public static void StopCharge(Vector3 pos)
        {
            EnsurePool();
            for (int i = 0; i < pool.Length; i++)
            {
                Flash f = pool[i];
                if (!f.active || !f.charge || (f.gameObject.transform.position - pos).sqrMagnitude > 0.25f) continue;
                f.charge = false;
                f.duration = Mathf.Max(0.01f, f.elapsed);
                f.elapsed = f.duration;
                f.active = false;
                f.light.intensity = 0f;
                f.gameObject.SetActive(false);
            }
        }

        private static Flash Start(Vector3 pos, Color color, float intensity, float range, float seconds, int priority)
        {
            EnsurePool();
            int activeCount = 0, lowest = -1;
            for (int i = 0; i < MaxLights; i++)
                if (pool[i].active) { activeCount++; if (lowest < 0 || pool[i].priority < pool[lowest].priority || (pool[i].priority == pool[lowest].priority && i < lowest)) lowest = i; }
            if (activeCount >= Mathf.Clamp(MaxConcurrent, 0, MaxLights))
            {
                if (lowest < 0 || priority <= pool[lowest].priority) return null;
                Deactivate(pool[lowest]);
            }
            Flash flash = pool[next]; next = (next + 1) % MaxLights;
            Deactivate(flash);
            flash.elapsed = 0f; flash.duration = Mathf.Max(0.01f, seconds); flash.intensity = Mathf.Max(0f, intensity);
            flash.active = true; flash.charge = false; flash.priority = priority;
            flash.tailDuration = flash.tailScale = flash.glintDuration = 0f;
            flash.gameObject.transform.position = pos;
            flash.light.color = color; flash.light.range = Mathf.Max(0.1f, range); flash.light.intensity = 0f;
            flash.gameObject.SetActive(true);
            return flash;
        }

        private static void Deactivate(Flash f)
        {
            f.active = false;
            if (f.gameObject) { f.light.intensity = 0f; f.gameObject.SetActive(false); }
        }

        private static void EnsurePool()
        {
            if (pool != null) return;
            pool = new Flash[MaxLights];
            root = new GameObject("EchoLightFlash Pool");
            Object.DontDestroyOnLoad(root);
            for (int i = 0; i < MaxLights; i++)
            {
                var go = new GameObject("Flash " + i); go.transform.SetParent(root.transform, false);
                var light = go.AddComponent<Light>(); light.type = LightType.Point; light.renderMode = LightRenderMode.Auto; light.shadows = LightShadows.None;
                go.SetActive(false); pool[i] = new Flash { gameObject = go, light = light };
            }
            root.AddComponent<FlashDriver>().Initialize(pool);
        }

        private sealed class FlashDriver : MonoBehaviour
        {
            private Flash[] flashes;
            public void Initialize(Flash[] items) { flashes = items; }

            private void Update()
            {
                if (flashes == null) return;
                float dt = Time.deltaTime;
                for (int i = 0; i < flashes.Length; i++)
                {
                    Flash f = flashes[i]; if (!f.active) continue;
                    f.elapsed += dt;
                    if (f.charge)
                    {
                        float build = Mathf.Clamp01(f.elapsed / 0.5f);
                        f.light.intensity = f.intensity * build;
                    }
                    else
                    {
                        float life = f.elapsed;
                        float level;
                        if (f.tailDuration > 0f && life >= f.duration)
                        {
                            float tailT = life - f.duration;
                            level = tailT >= f.tailDuration ? 0f : f.tailScale * (1f - tailT / f.tailDuration) * (1f - tailT / f.tailDuration);
                            if (tailT >= f.tailDuration) { Deactivate(f); continue; }
                        }
                        else if (f.glintDuration > 0f && life >= f.duration)
                        {
                            float glintT = life - f.duration;
                            level = glintT >= f.glintDuration ? 0f : 1f - glintT / f.glintDuration;
                            if (glintT >= f.glintDuration) { Deactivate(f); continue; }
                        }
                        else
                        {
                            float attack = Mathf.Clamp01(life / Mathf.Min(0.025f, f.duration * 0.25f));
                            // §602 with a tail the flash settles onto the tail level instead of dropping to 0 and jumping back up
                            level = f.tailDuration > 0f ? attack * (f.tailScale + (1f - f.tailScale) * Mathf.Exp(-4f * life / f.duration)) : attack * Mathf.Exp(-6f * life / f.duration);
                            if (life >= f.duration) { Deactivate(f); continue; }
                        }
                        f.light.intensity = f.intensity * level;
                    }
                }
                UploadGrassLights();
            }

            private void UploadGrassLights()
            {
                // This is also the first upload path: initialize the pool before ever indexing it.
                EnsurePool();
                Vector3 listener = Camera.main ? Camera.main.transform.position : Vector3.zero;
                float[] scores = new float[flashes.Length];
                for (int i = 0; i < GrassSlots; i++)
                {
                    int old = selected[i];
                    if (old >= 0 && (!flashes[old].active || flashes[old].light.intensity <= 0f)) selected[i] = -1;
                }
                for (int i = 0; i < flashes.Length; i++)
                {
                    Flash f = flashes[i];
                    if (!f.active || f.light.intensity <= 0f) { scores[i] = -1f; continue; }
                    float d2 = (f.gameObject.transform.position - listener).sqrMagnitude;
                    scores[i] = f.light.intensity / (1f + d2);
                }
                // Retain each incumbent for 0.1 s. Afterward the best unselected challenger
                // replaces it only when its score is strictly higher. Fill empty slots by rank.
                for (int slot = 0; slot < GrassSlots; slot++)
                {
                    int incumbent = selected[slot];
                    if (incumbent >= 0 && Time.unscaledTime - selectedAt[slot] < SlotHoldSeconds) continue;
                    int best = -1;
                    for (int i = 0; i < flashes.Length; i++)
                    {
                        if (scores[i] < 0f || IsSelectedElsewhere(i, slot)) continue;
                        if (best < 0 || scores[i] > scores[best] || (scores[i] == scores[best] && i < best)) best = i;
                    }
                    if (incumbent < 0 || (best >= 0 && best != incumbent && scores[best] > scores[incumbent]))
                    {
                        if (best >= 0) { selected[slot] = best; selectedAt[slot] = Time.unscaledTime; }
                    }
                }
                for (int i = 0; i < GrassSlots; i++) { GrassPos[i] = Vector4.zero; GrassCol[i] = Vector4.zero; }
                for (int slot = 0; slot < GrassSlots; slot++)
                {
                    int i = selected[slot]; if (i < 0) continue;
                    Flash f = flashes[i]; Vector3 p = f.gameObject.transform.position; Color c = f.light.color * f.light.intensity;
                    GrassPos[slot] = new Vector4(p.x, p.y, p.z, f.light.range);
                    GrassCol[slot] = new Vector4(c.r, c.g, c.b, 1f);
                }
                Shader.SetGlobalVectorArray("_EchoLights", GrassPos);
                Shader.SetGlobalVectorArray("_EchoLightColors", GrassCol);
            }

            private bool IsSelectedElsewhere(int index, int exceptSlot)
            {
                for (int i = 0; i < GrassSlots; i++) if (i != exceptSlot && selected[i] == index) return true;
                return false;
            }
        }
    }
}
