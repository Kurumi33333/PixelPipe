using UnityEngine;

namespace EchoDemo
{
    /// <summary>Small pooled ambient sprites for the valley and BattleStage: warm sunlit floating golden dust motes,
    /// whisper-soft low mist wisps, dusk fireflies, and campfire embers with zero runtime allocations.</summary>
    public sealed class EchoAmbience : MonoBehaviour
    {
        public static EchoAmbience Instance { get; private set; }
        const int FireflyCount = 32, DustCount = 56, MistCount = 6, EmbersPerFire = 12, MaxTotal = 3000;
        const float AreaRadius = 17f;
        static bool wantFireflies = false, wantDust = true, wantMist = true, wantEmbers = true, dusk;

        sealed class Mote
        {
            public Transform tr;
            public SpriteRenderer renderer;
            public Vector3 home;
            public Color baseColor;
            public float seed, phase, speed, size, baseAlpha;
            public int kind;
        }

        Mote[] motes;
        Transform poolRoot;
        Transform follow;
        Camera view;
        EchoFire[] fires = new EchoFire[0];
        int fireCount;
        float fireScan;

        static bool eventsHooked;

        public static void Bootstrap()
        {
            if (!eventsHooked)
            {
                eventsHooked = true;
                EchoWorldState.OnDuskChanged += SetDusk;
                EchoWorldState.OnAmbienceTogglesChanged += SetEnabled;
            }
            if (Instance) return;
            var go = new GameObject("Echo Ambience");
            go.AddComponent<EchoAmbience>();
        }

        public static void SetEnabled(bool fireflies, bool dust, bool mist, bool embers)
        {
            wantFireflies = fireflies; wantDust = dust; wantMist = mist; wantEmbers = embers;
            if (Instance) Instance.ApplyToggles();
        }

        public static void SetDusk(bool isDusk)
        {
            dusk = isDusk;
            if (Instance) Instance.ApplyTint();
        }

        void Awake()
        {
            if (Instance && Instance != this) { Destroy(gameObject); return; }
            Instance = this;
            DontDestroyOnLoad(gameObject);
            view = Camera.main;
            poolRoot = new GameObject("Ambient Sprite Pool").transform;
            poolRoot.SetParent(transform, false);
            motes = new Mote[FireflyCount + DustCount + MistCount + 48];
            int at = 0;
            for (int i = 0; i < FireflyCount; i++) Create(ref at, 0, 0.050f, new Color(0.85f, 1.15f, 0.48f, 0.88f));
            // Sunlit golden-amber dust motes: delicate scale and warm tone so out-of-focus motes catch subtle golden bokeh.
            for (int i = 0; i < DustCount; i++) Create(ref at, 1, Random.Range(0.026f, 0.048f), new Color(1.0f, 0.90f, 0.62f, 0.42f));
            // Gentle low mist: preserved low baseAlpha (~0.055) so it reads as soft atmospheric breath rather than an opaque veil.
            for (int i = 0; i < MistCount; i++) Create(ref at, 2, 3.0f, new Color(0.92f, 0.86f, 0.74f, 0.055f));
            for (int i = 0; i < 48; i++) Create(ref at, 3, 0.045f, new Color(1f, 0.42f, 0.12f, 0.80f));
            ApplyToggles();
        }

        void Create(ref int at, int kind, float size, Color color)
        {
            var go = new GameObject("ambient");
            go.transform.SetParent(poolRoot, false);
            var sr = go.AddComponent<SpriteRenderer>();
            sr.sprite = EchoFx.Disc;
            sr.sharedMaterial = EchoFx.SpriteMat();
            sr.sortingOrder = kind == 0 ? 18 : kind == 1 ? 14 : kind == 2 ? 8 : 20;
            sr.color = color;
            var m = new Mote
            {
                tr = go.transform,
                renderer = sr,
                baseColor = color,
                seed = Random.value * 1000f,
                phase = Random.value * 6.28318f,
                speed = Random.Range(0.25f, 0.8f),
                size = size,
                baseAlpha = color.a,
                kind = kind
            };
            m.home = new Vector3(Random.Range(-AreaRadius, AreaRadius), Random.Range(0.45f, 4.6f), Random.Range(-AreaRadius, AreaRadius));
            if (kind == 2) m.home = Vector3.zero;
            motes[at++] = m;
        }

        void Update()
        {
            if (motes == null) return;
            if (!view) view = Camera.main;
            if (!view) return;
            if (Time.time >= fireScan) { fireScan = Time.time + 1f; RefreshFires(); }

            // Anchor ambient motes around BattleStageCenter / active combat focus during battle, or player / camera focus in exploration.
            Vector3 center;
            bool inBattle = EchoBattle.Active;
            if (inBattle)
            {
                Vector3 stageCenter = EchoTerrain.BattleStageCenter;
                if (EchoDof.Focus && (EchoDof.Focus.position - stageCenter).sqrMagnitude < 2500f)
                    center = Vector3.Lerp(stageCenter, EchoDof.Focus.position, 0.35f);
                else
                    center = stageCenter;
            }
            else
            {
                follow = FindPlayer();
                center = follow ? follow.position : (view.transform.position + view.transform.forward * 15f);
            }

            Quaternion camRot = view.transform.rotation;
            Vector3 camPos = view.transform.position;
            float t = Time.time;
            int embersStart = FireflyCount + DustCount + MistCount;

            for (int i = 0; i < motes.Length; i++)
            {
                Mote m = motes[i];
                if (m == null) continue;

                if (m.kind == 3)
                {
                    int fireIndex = (i - embersStart) / EmbersPerFire;
                    if (inBattle || !wantEmbers || fireIndex >= fireCount || !fires[fireIndex]) { m.renderer.enabled = false; continue; }
                    Transform f = fires[fireIndex].transform;
                    float q = (i - embersStart) % EmbersPerFire;
                    float a = m.phase + t * (0.4f + q * 0.013f);
                    Place(m, center, camRot, f.position + new Vector3(Mathf.Sin(a) * (0.12f + q * 0.012f), 0.25f + Mathf.Repeat(t * m.speed + q * 0.17f, 1.3f), Mathf.Cos(a) * 0.12f), 0.55f + 0.45f * Mathf.Sin(t * 8f + q));
                    continue;
                }

                if (m.kind == 0)
                {
                    if (!wantFireflies) { m.renderer.enabled = false; continue; }
                    float x = (Mathf.PerlinNoise(m.seed + t * 0.045f, m.seed) - 0.5f) * 34f;
                    float z = (Mathf.PerlinNoise(m.seed, m.seed + t * 0.045f) - 0.5f) * 34f;
                    float y = 0.8f + Mathf.Repeat(m.home.y + Mathf.Sin(t * 0.22f + m.phase) * 0.5f, 3f);
                    Vector3 p = center + new Vector3(x, y, z);
                    Vector3 toward = p - camPos;
                    if (toward.sqrMagnitude < 4f) p = camPos + toward.normalized * 2f;
                    Place(m, center, camRot, p, 0.35f + 0.65f * (0.5f + 0.5f * Mathf.Sin(t * 2.1f + m.phase)));
                }
                else if (m.kind == 1)
                {
                    if (!wantDust || (!inBattle && EchoCamera.RoomActive)) { m.renderer.enabled = false; continue; }
                    Vector3 drift = new Vector3(
                        Mathf.Sin(t * 0.14f + m.seed) * 1.15f,
                        Mathf.Sin(t * 0.19f + m.phase) * 0.45f,
                        Mathf.Cos(t * 0.12f + m.seed) * 1.15f);
                    Vector3 homeOffset = inBattle
                        ? new Vector3(m.home.x * 0.72f, m.home.y * 0.85f, m.home.z * 0.65f)
                        : m.home;
                    Vector3 p = center + homeOffset + drift;
                    float distance = Vector3.Distance(p, camPos);
                    float nearFade = Mathf.SmoothStep(2.5f, 6.0f, distance);
                    float farFade = 1f - Mathf.SmoothStep(22f, 34f, distance);
                    float twinkle = 0.45f + 0.55f * (0.5f + 0.5f * Mathf.Sin(t * (0.85f + m.speed * 0.9f) + m.phase));
                    float vis = nearFade * farFade * twinkle;
                    if (vis <= 0.01f) { m.renderer.enabled = false; continue; }
                    Place(m, center, camRot, p, vis);
                    m.tr.localScale = Vector3.one * (m.size * Mathf.Clamp(distance / 14f, 0.65f, 1.35f));
                }
                else
                {
                    if (!wantMist || (!inBattle && EchoCamera.RoomActive)) { m.renderer.enabled = false; continue; }
                    if (inBattle)
                    {
                        // Subtle drifting mist ribbon behind the combat floor in the mid-ground valley basin.
                        int idx = i - (FireflyCount + DustCount);
                        float spreadX = (idx - (MistCount - 1) * 0.5f) * 5.2f + Mathf.Sin(t * 0.09f + m.seed) * 1.8f;
                        float spreadZ = 11.5f + (idx % 3) * 4.5f + Mathf.Cos(t * 0.07f + m.phase) * 1.2f;
                        Vector3 p = center + new Vector3(spreadX, 0.65f + (idx % 2) * 0.45f, spreadZ);
                        Place(m, center, camRot, p, 0.85f);
                        m.tr.localScale = new Vector3(m.size * 1.6f, m.size * 0.65f, 1f);
                    }
                    else
                    {
                        float x = center.x + Mathf.Sin(m.seed + t * 0.03f) * 7.5f;
                        float z = center.z + Mathf.Cos(m.seed + t * 0.025f) * 7.5f;
                        float ground = EchoTerrain.Height(x, z);
                        bool lowOrWet = ground < EchoTerrain.WaterY + 2.2f || ground < 0.8f;
                        if (!lowOrWet) { m.renderer.enabled = false; continue; }
                        Place(m, center, camRot, new Vector3(x, Mathf.Max(ground, EchoTerrain.WaterY) + 0.30f, z), 0.90f);
                        m.tr.localScale = new Vector3(m.size * 1.35f, m.size * 0.60f, 1f);
                    }
                }
            }
        }

        Transform FindPlayer()
        {
            var player = FindFirstObjectByType<EchoPlayer>();
            return player ? player.transform : null;
        }

        void RefreshFires()
        {
            int count = 0;
            var all = EchoFire.All;
            for (int i = 0; i < all.Count && count < fires.Length; i++) if (all[i]) count++;
            int capacity = Mathf.Min(48 / EmbersPerFire, MaxTotal / EmbersPerFire);
            if (fires.Length != capacity) fires = new EchoFire[capacity];
            fireCount = 0;
            for (int i = 0; i < all.Count && fireCount < capacity; i++) if (all[i]) fires[fireCount++] = all[i];
        }

        void Place(Mote m, Vector3 center, Quaternion camRot, Vector3 p, float alphaFactor)
        {
            m.renderer.enabled = true;
            p.z += 0.001f * (p.x - center.x); // local depth tie-breaker safe at any world X (including BattleStage -750)
            m.tr.SetPositionAndRotation(p, camRot);
            Color c = (m.kind == 2 && dusk)
                ? Color.Lerp(m.baseColor, new Color(0.26f, 0.36f, 0.62f, m.baseAlpha), 0.72f)
                : m.baseColor;
            c.a = m.baseAlpha * alphaFactor * (dusk ? 1.0f : 0.92f);
            m.renderer.color = c;
            if (m.kind != 1 && m.kind != 2) m.tr.localScale = Vector3.one * m.size;
        }

        void ApplyToggles()
        {
            if (motes == null) return;
            if (!wantFireflies) for (int i = 0; i < FireflyCount; i++) motes[i].renderer.enabled = false;
            if (!wantDust) for (int i = FireflyCount; i < FireflyCount + DustCount; i++) motes[i].renderer.enabled = false;
            if (!wantMist) for (int i = FireflyCount + DustCount; i < FireflyCount + DustCount + MistCount; i++) motes[i].renderer.enabled = false;
        }

        void ApplyTint() { }
        void OnDestroy() { if (Instance == this) Instance = null; }
    }
}
