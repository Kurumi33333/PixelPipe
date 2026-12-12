using UnityEngine;

namespace EchoDemo
{
    /// <summary>FX lab (scene Assets/Valley/FxLab.unity): a pure black space with the game's PostFX Bloom, for tuning pixel effects away from the game.
    /// Keys: Left/Right = previous/next effect, Space = replay, L = loop on/off, G = glow layer on/off. MCP: set <see cref="Index"/> / call <see cref="Show"/>.</summary>
    public class EchoFxLab : MonoBehaviour
    {
        public static EchoFxLab I;
        public float height = 3f;
        public string[] names;
        public int Index; public bool loop = true;
        EchoPixelFx cur; float next;

        void Awake()
        {
            I = this;
            var all = Resources.LoadAll<TextAsset>("Pixelfx");
            var l = new System.Collections.Generic.List<string>();
            foreach (var a in all) if (!a.name.EndsWith("-light")) l.Add(a.name);
            l.Sort(); names = l.ToArray();
        }

        readonly System.Collections.Generic.List<UnityEngine.Rendering.Universal.ScriptableRendererFeature> off = new System.Collections.Generic.List<UnityEngine.Rendering.Universal.ScriptableRendererFeature>();
        /// <summary>The game's renderer features (haze/sky, tilt-shift, SSAO) paint the empty depth buffer: switch them off while the lab runs, restore after.</summary>
        void SwitchOffFeatures()
        {
            var rp = UnityEngine.Rendering.GraphicsSettings.currentRenderPipeline as UnityEngine.Rendering.Universal.UniversalRenderPipelineAsset; if (!rp) return;
            var f = typeof(UnityEngine.Rendering.Universal.UniversalRenderPipelineAsset).GetField("m_RendererDataList", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
            foreach (var d in (UnityEngine.Rendering.Universal.ScriptableRendererData[])f.GetValue(rp))
                foreach (var ft in d.rendererFeatures) if (ft && ft.isActive) { ft.SetActive(false); off.Add(ft); }
        }
        void OnDestroy() { foreach (var ft in off) if (ft) ft.SetActive(true); off.Clear(); }

        void Start() { SwitchOffFeatures(); Show(0); }

        public EchoPixelFx Show(int i)
        {
            if (names.Length == 0) return null;
            grid = false; foreach (var g in gridObjs) if (g) Destroy(g); gridObjs.Clear();
            Index = (i % names.Length + names.Length) % names.Length;
            if (cur) Destroy(cur.gameObject);
            cur = EchoPixelFx.Play(names[Index], Vector3.zero, height, loop, false, 0f, true);
            return cur;
        }
        public bool day, lights; public float LightLevel = 9f;
        GameObject dayRoot;
        /// <summary>§602 daylight backdrop: the game's sun, a sandy ground seen from the game's camera angle and a stand-in figure, so effects are
        /// judged on bright ground (the black void flatters every additive glow). Off = back to the black void.</summary>
        public void Day(bool on)
        {
            day = on; lights = on; var cam = Camera.main;
            if (dayRoot) Destroy(dayRoot);
            if (cam) { cam.transform.position = on ? Quaternion.Euler(32f, 0, 0) * new Vector3(0, 0, -30f) : new Vector3(0, 0, -30f); cam.transform.LookAt(Vector3.zero); }
            if (!on) return;
            dayRoot = new GameObject("LabDay");
            var sun = new GameObject("LabSun").AddComponent<Light>(); sun.transform.SetParent(dayRoot.transform); sun.type = LightType.Directional;
            sun.color = new Color(1f, 0.86f, 0.68f); sun.intensity = 2.4f; sun.shadows = LightShadows.Soft; sun.shadowStrength = 0.6f; sun.transform.rotation = Quaternion.Euler(50f, -30f, 0f);
            RenderSettings.sun = sun;
            var lit = Shader.Find("Universal Render Pipeline/Lit");
            var g = GameObject.CreatePrimitive(PrimitiveType.Plane); g.name = "LabGround"; g.transform.SetParent(dayRoot.transform); g.transform.position = new Vector3(0, -0.9f, 0); g.transform.localScale = Vector3.one * 4f;
            var gm = new Material(lit); gm.color = new Color(0.62f, 0.55f, 0.45f); gm.SetFloat("_Smoothness", 0.1f); g.GetComponent<Renderer>().sharedMaterial = gm;
            for (int i = -2; i <= 2; i++)
            {
                var d = GameObject.CreatePrimitive(PrimitiveType.Capsule); d.name = "LabFigure"; d.transform.SetParent(dayRoot.transform);
                d.transform.position = new Vector3(i * 1.65f + 0.5f, -0.4f, 0.9f); d.transform.localScale = new Vector3(0.35f, 0.5f, 0.35f);
                var dm = new Material(lit); dm.color = new Color(0.8f, 0.78f, 0.75f); d.GetComponent<Renderer>().sharedMaterial = dm;
            }
        }
        public bool grid;
        readonly System.Collections.Generic.List<GameObject> gridObjs = new System.Collections.Generic.List<GameObject>();
        /// <summary>Several effects side by side, each frozen at the given frame fraction (0..1) of its own length, for one-shot comparison screenshots.</summary>
        public void Grid(string csv, float frac, float h = 2.4f)
        {
            grid = true; if (cur) Destroy(cur.gameObject); foreach (var g in gridObjs) if (g) Destroy(g); gridObjs.Clear();
            var ns = csv.Split(','); float sp = h * 1.1f;
            for (int i = 0; i < ns.Length; i++)
            {
                var fx = EchoPixelFx.Play(ns[i].Trim(), new Vector3((i - (ns.Length - 1) * .5f) * sp, 0, 0), h, true, false, 0f, true);
                if (!fx) continue; fx.Seek(Mathf.RoundToInt((fx.FrameCount - 1) * frac)); fx.Speed = 0; gridObjs.Add(fx.gameObject);
                if (lights) { var tn = EchoPixelFx.Tint(ns[i].Trim()); if (tn.a > 0f) { var l = EchoFxLight.Follow(fx.transform, new Color(tn.r, tn.g, tn.b), LightLevel, 4f); } }
            }
        }
        public EchoPixelFx Show(string n) { int i = System.Array.IndexOf(names, n); return Show(i < 0 ? 0 : i); }

        /// <summary>Game bootstrappers spawn a whole town in any scene: sweep everything that is not the lab's own.</summary>
        void Sweep()
        {
            foreach (var t in FindObjectsByType<Transform>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                if (!t || t.parent) continue;
                string n = t.name;
                if (n == "Main Camera" || n == "PostFX" || n == "FxLab" || n.StartsWith("PixelFx") || n.StartsWith("Lab") || n == "FxLight" || n == "Grade" || n == "EchoLook" || n.StartsWith("EchoLightFlash")) continue;
                Destroy(t.gameObject);
            }
            RenderSettings.fog = false; RenderSettings.skybox = null;
            // the game's grade (EchoGrade, EchoLook) runs here too, so colours match the game; daylight uses the game's ambient, the void none
            if (day) { RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Trilight; RenderSettings.ambientIntensity = 0.8f; RenderSettings.ambientSkyColor = new Color(0.50f, 0.55f, 0.70f); RenderSettings.ambientEquatorColor = new Color(0.45f, 0.45f, 0.52f); RenderSettings.ambientGroundColor = new Color(0.32f, 0.27f, 0.22f); }
            else { RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Flat; RenderSettings.ambientLight = Color.black; }
            var cam = Camera.main;
            if (cam) { cam.clearFlags = CameraClearFlags.SolidColor; cam.backgroundColor = day ? new Color(0.55f, 0.62f, 0.72f) : Color.black; for (int i = cam.transform.childCount - 1; i >= 0; i--) Destroy(cam.transform.GetChild(i).gameObject);
                foreach (var c in cam.GetComponents<MonoBehaviour>()) if (c && !(c is UnityEngine.Rendering.Universal.UniversalAdditionalCameraData)) Destroy(c); }
        }
        float sweepAt;

        void Update()
        {
            if (Time.time > sweepAt) { sweepAt = Time.time + 0.5f; Sweep(); }
            if (Input.GetKeyDown(KeyCode.RightArrow)) Show(Index + 1);
            if (Input.GetKeyDown(KeyCode.LeftArrow)) Show(Index - 1);
            if (Input.GetKeyDown(KeyCode.Space)) Show(Index);
            if (Input.GetKeyDown(KeyCode.L)) { loop = !loop; Show(Index); }
            if (!grid && !cur && Time.time > next) { next = Time.time + 0.4f; Show(Index); }
        }

        void OnGUI() { if (names != null && names.Length > 0) GUI.Label(new Rect(10, 10, 600, 24), (Index + 1) + "/" + names.Length + "  " + names[Index]); }
    }
}
