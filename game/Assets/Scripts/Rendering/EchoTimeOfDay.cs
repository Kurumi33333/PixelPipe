using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace EchoDemo
{
    /// <summary>Octopath Traveler II Day ↔ Indigo-Twilight / Warm Lantern Night controller.
    /// Smoothly transitions over 2.2s on <see cref="KeyCode.T"/> in Play Mode and previews Day ↔ Night live in Edit Mode
    /// when dragging <see cref="blend"/> in the Inspector.</summary>
    [ExecuteAlways]
    public class EchoTimeOfDay : MonoBehaviour
    {
        public static EchoTimeOfDay Instance { get; private set; }
        public static float CurrentBlend => Instance ? Instance.Blend : 0f;

        public const float TransitionDuration = 2.2f;
        static readonly int WindowGlowId = Shader.PropertyToID("_EchoWindowGlow");
        static readonly int EmissionColorId = Shader.PropertyToID("_EmissionColor");
        static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");

        public EchoRenderConfig config;
        public Light sun;
        public Volume duskVolume;
        public Material[] glow;
        public Color duskGlow = new Color(2.25f, 1.18f, 0.40f, 1f);
        [Range(0f, 1f)] [SerializeField] float blend;

        struct HouseWindowSlot
        {
            public Renderer renderer;
            public int slotIndex;
            public Material runtimeMat;
            public Color dayBaseColor;
        }

        readonly List<(Light l, float i)> lamps = new List<(Light l, float i)>();
        readonly List<Light> doors = new List<Light>();
        readonly List<HouseWindowSlot> houseHomeWindows = new List<HouseWindowSlot>();

        bool target;
        float lastEditorBlend = -1f;
        public bool Dusk => target;
        public float Blend => blend;

        public static void EnsureRuntimeInstance()
        {
            SceneManager.sceneLoaded -= OnSceneLoadedStatic;
            SceneManager.sceneLoaded += OnSceneLoadedStatic;
            EnsureInActiveScene();
        }

        static void OnSceneLoadedStatic(Scene scene, LoadSceneMode mode)
        {
            if (mode == LoadSceneMode.Additive && scene.name != "Valley") return;
            EnsureInActiveScene();
        }

        public static EchoTimeOfDay EnsureInActiveScene()
        {
            var active = SceneManager.GetActiveScene();
            if (!active.IsValid() || active.name == "FxLab" || active.name == "Boot") return Instance;
            if (Instance) return Instance;

            var existing = FindFirstObjectByType<EchoTimeOfDay>();
            if (existing)
            {
                Instance = existing;
                return existing;
            }

            var go = new GameObject("TimeOfDay");
            return go.AddComponent<EchoTimeOfDay>();
        }

        void Awake()
        {
            if (Application.isPlaying && Instance && Instance != this)
            {
                Destroy(gameObject);
                return;
            }
            Instance = this;
            ResolveSceneRefs();

            lamps.Clear();
            doors.Clear();
            foreach (var l in FindObjectsByType<Light>(FindObjectsSortMode.None))
            {
                if (!l) continue;
                if (l.name == "light") lamps.Add((l, l.intensity));
                else if (l.name == "door_light") doors.Add(l);
            }

            if (Application.isPlaying)
            {
                var args = System.Environment.GetCommandLineArgs();
                int k = System.Array.IndexOf(args, "-tod");
                bool startDusk = k >= 0 && k + 1 < args.Length && args[k + 1] == "dusk";
                Set(startDusk, true);
            }
            else
            {
                lastEditorBlend = blend;
                Apply();
            }
        }

        void OnEnable()
        {
            if (!Instance) Instance = this;
            if (!Application.isPlaying)
            {
                lastEditorBlend = blend;
                Apply();
            }
        }

        void OnValidate()
        {
            if (!Application.isPlaying && isActiveAndEnabled)
            {
                target = blend > 0.5f;
                lastEditorBlend = blend;
                Apply();
            }
        }

        IEnumerator Start()
        {
            if (!Application.isPlaying) yield break;
            yield return new WaitForSecondsRealtime(2.0f);
            BindHouseHomeWindows();
            RefreshWindowGlow();
        }

        void OnDestroy()
        {
            for (int i = 0; i < houseHomeWindows.Count; i++)
            {
                if (houseHomeWindows[i].runtimeMat)
                {
                    if (Application.isPlaying) Destroy(houseHomeWindows[i].runtimeMat);
                    else DestroyImmediate(houseHomeWindows[i].runtimeMat);
                }
            }
            houseHomeWindows.Clear();

            if (Instance == this)
            {
                Shader.SetGlobalVector(WindowGlowId, Vector4.zero);
                Instance = null;
            }
        }

        void ResolveSceneRefs()
        {
            if (!sun) sun = RenderSettings.sun;
            if (!sun) sun = EchoLook.ResolveSun();
            if (sun && RenderSettings.sun != sun) RenderSettings.sun = sun;
            if (duskVolume && duskVolume.weight != 0f) duskVolume.weight = 0f;
        }

        /// <summary>Re-syncs scene references and House_Home window bindings after EchoLook / EchoTownMaterials passes.</summary>
        public void Recapture()
        {
            ResolveSceneRefs();
            if (Application.isPlaying) BindHouseHomeWindows();
        }

        void Update()
        {
            if (!Application.isPlaying)
            {
                if (!Mathf.Approximately(blend, lastEditorBlend))
                {
                    lastEditorBlend = blend;
                    target = blend > 0.5f;
                    Apply();
                }
                return;
            }

            if (!EchoWorldState.InBattle && !EchoWorldState.InDialogue && !EchoWorldState.MenuOpen && Input.GetKeyDown(KeyCode.T))
                Set(!target);

            float goal = target ? 1f : 0f;
            if (!Mathf.Approximately(blend, goal))
            {
                blend = Mathf.MoveTowards(blend, goal, Time.deltaTime / TransitionDuration);
                Apply();
            }
        }

        public void Set(bool dusk, bool instant = false)
        {
            target = dusk;
            if (instant || !Application.isPlaying)
            {
                blend = dusk ? 1f : 0f;
                lastEditorBlend = blend;
                Apply();
            }
        }

        public void Apply()
        {
            if (EchoRoomLightingAuthority.ShouldYieldLegacyLighting()) return;
            ResolveSceneRefs();
            float t = Mathf.SmoothStep(0f, 1f, blend);
            var cfg = EchoRenderConfig.Resolve(config);

            if (EchoLook.Instance)
            {
                EchoLook.Instance.ApplyTimeOfDayBlend(blend, Application.isPlaying);
            }
            else
            {
                float effT = (Application.isPlaying && EchoWorldState.InBattle) ? 0f : t;
                if (sun)
                {
                    sun.transform.rotation = Quaternion.Slerp(Quaternion.Euler(cfg.daySunEuler), Quaternion.Euler(cfg.duskSunEuler), effT);
                    sun.color = Color.Lerp(cfg.daySunColor, cfg.duskSunColor, effT);
                    sun.intensity = Mathf.Lerp(cfg.daySunIntensity, cfg.duskSunIntensity, effT);
                    sun.shadowStrength = Mathf.Lerp(cfg.daySunShadowStrength, cfg.duskSunShadowStrength, effT);
                }
                RenderSettings.ambientMode = AmbientMode.Trilight;
                RenderSettings.ambientIntensity = Mathf.Lerp(cfg.dayAmbIntensity, cfg.duskAmbIntensity, effT);
                RenderSettings.ambientSkyColor = Color.Lerp(cfg.dayAmbSky, cfg.duskAmbSky, effT);
                RenderSettings.ambientEquatorColor = Color.Lerp(cfg.dayAmbEquator, cfg.duskAmbEquator, effT);
                RenderSettings.ambientGroundColor = Color.Lerp(cfg.dayAmbGround, cfg.duskAmbGround, effT);
                RenderSettings.fogColor = Color.Lerp(cfg.dayNearHaze, cfg.duskNearHaze, effT);
                if (Application.isPlaying) DynamicGI.UpdateEnvironment();
            }

            if (Application.isPlaying)
            {
                EchoWorldState.NotifyDuskChanged(blend > 0.45f);
                EchoWorldState.NotifyAmbienceToggles(blend > 0.40f, blend < 0.65f, true, true);
            }

            RefreshWindowGlow();

            if (Application.isPlaying)
            {
                for (int idx = 0; idx < lamps.Count; idx++)
                {
                    var (l, baseInten) = lamps[idx];
                    if (l) l.intensity = baseInten * Mathf.Lerp(1f, 1.8f, t);
                }
                for (int idx = 0; idx < doors.Count; idx++)
                {
                    if (doors[idx]) doors[idx].enabled = t > 0.45f;
                }
                if (glow != null)
                {
                    float gw = Mathf.SmoothStep(0.18f, 0.82f, blend);
                    Color em = Color.Lerp(Color.black, duskGlow, gw);
                    for (int idx = 0; idx < glow.Length; idx++)
                    {
                        var m = glow[idx];
                        if (!m) continue;
                        if (m.HasProperty("_Emission")) m.SetColor("_Emission", em);
                        if (m.HasProperty(EmissionColorId)) m.SetColor(EmissionColorId, em);
                    }
                }
            }
            if (duskVolume && duskVolume.weight != 0f) duskVolume.weight = 0f;
        }

        public void RefreshWindowGlow()
        {
            float effectiveBlend = (Application.isPlaying && EchoWorldState.InBattle) ? 0f : blend;
            float windowGlowWeight = Mathf.SmoothStep(0.18f, 0.82f, effectiveBlend);
            Shader.SetGlobalVector(WindowGlowId, new Vector4(2.25f, 1.18f, 0.40f, windowGlowWeight));

            if (Application.isPlaying)
            {
                if (houseHomeWindows.Count == 0) BindHouseHomeWindows();
                UpdateHouseHomeWindows(windowGlowWeight);
            }
        }

        void BindHouseHomeWindows()
        {
            if (!Application.isPlaying) return;
            var home = GameObject.Find("House_Home");
            if (!home) return;

            var renderers = home.GetComponentsInChildren<Renderer>(true);
            foreach (var r in renderers)
            {
                if (!r) continue;
                var mats = r.sharedMaterials;
                if (mats == null || mats.Length == 0) continue;

                bool changed = false;
                for (int s = 0; s < mats.Length; s++)
                {
                    var m = mats[s];
                    if (!m) continue;

                    bool alreadyBound = false;
                    for (int k = 0; k < houseHomeWindows.Count; k++)
                    {
                        if (houseHomeWindows[k].runtimeMat == m)
                        {
                            alreadyBound = true;
                            break;
                        }
                    }
                    if (alreadyBound) continue;

                    string mn = m.name ?? string.Empty;
                    if (!mn.StartsWith("Exterior_8")) continue;

                    var clone = new Material(m) { name = mn + " (RuntimeWindowGlow)" };
                    if (clone.HasProperty("_Cull")) clone.SetFloat("_Cull", 0f);
                    if (clone.HasProperty("_BaseMap")) clone.SetTexture("_BaseMap", Texture2D.whiteTexture);
                    Color dayCol = new Color(0.24f, 0.33f, 0.44f, 1f);
                    if (clone.HasProperty(BaseColorId)) clone.SetColor(BaseColorId, dayCol);
                    mats[s] = clone;
                    changed = true;

                    houseHomeWindows.Add(new HouseWindowSlot
                    {
                        renderer = r,
                        slotIndex = s,
                        runtimeMat = clone,
                        dayBaseColor = dayCol
                    });
                }

                if (changed) r.sharedMaterials = mats;
            }
        }

        void UpdateHouseHomeWindows(float windowGlowWeight)
        {
            for (int i = houseHomeWindows.Count - 1; i >= 0; i--)
            {
                var slot = houseHomeWindows[i];
                if (!slot.runtimeMat)
                {
                    houseHomeWindows.RemoveAt(i);
                    continue;
                }

                if (slot.renderer)
                {
                    var curMats = slot.renderer.sharedMaterials;
                    if (curMats != null && slot.slotIndex < curMats.Length && curMats[slot.slotIndex] != slot.runtimeMat)
                    {
                        curMats[slot.slotIndex] = slot.runtimeMat;
                        slot.renderer.sharedMaterials = curMats;
                    }
                }

                if (windowGlowWeight > 0.001f)
                {
                    slot.runtimeMat.EnableKeyword("_EMISSION");
                    Color em = new Color(2.25f, 1.18f, 0.40f, 1f) * windowGlowWeight;
                    if (slot.runtimeMat.HasProperty(EmissionColorId))
                        slot.runtimeMat.SetColor(EmissionColorId, em);
                    if (slot.runtimeMat.HasProperty(BaseColorId))
                    {
                        Color warmGlass = new Color(1.0f, 0.68f, 0.28f, slot.dayBaseColor.a);
                        slot.runtimeMat.SetColor(BaseColorId, Color.Lerp(slot.dayBaseColor, warmGlass, Mathf.Clamp01(windowGlowWeight * 0.85f)));
                    }
                }
                else
                {
                    if (slot.runtimeMat.HasProperty(EmissionColorId))
                        slot.runtimeMat.SetColor(EmissionColorId, Color.black);
                    slot.runtimeMat.DisableKeyword("_EMISSION");
                    if (slot.runtimeMat.HasProperty(BaseColorId))
                        slot.runtimeMat.SetColor(BaseColorId, slot.dayBaseColor);
                }
            }
        }
    }
}
