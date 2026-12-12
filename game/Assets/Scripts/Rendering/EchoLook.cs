using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;

namespace EchoDemo
{
    /// <summary>Single rendering and post-processing authority for the Octopath Traveler II HD-2D Cinema Grade:
    /// 3/4 raking golden-amber sun, rich Trilight slate-teal / warm-earth shadows, unified exponential-squared &amp;
    /// EchoHaze aerial perspective with per-frame Mie sun scatter, 8 per-object real pixel lights, and seamless hooks
    /// for <see cref="EchoTimeOfDay"/> Day ↔ OT2 Indigo-Twilight / Warm Lantern Night across both Edit Mode and Play Mode.</summary>
    [ExecuteAlways]
    public class EchoLook : MonoBehaviour
    {
        static EchoLook instance;
        public static EchoLook Instance => instance;

        public EchoRenderConfig config;
        EchoRenderConfig Cfg => EchoRenderConfig.Resolve(config);

        static readonly int SunDirId = Shader.PropertyToID("_SunDir");
        static readonly int HazeColorId = Shader.PropertyToID("_HazeColor");
        static readonly int FarColorId = Shader.PropertyToID("_FarColor");
        static readonly int NearStartId = Shader.PropertyToID("_NearStart");
        static readonly int DensityId = Shader.PropertyToID("_Density");
        static readonly int ScatterId = Shader.PropertyToID("_Scatter");
        static readonly int EdgeLightId = Shader.PropertyToID("_EdgeLight");

        // --- Preserved static constants for compatibility ---
        public static readonly Quaternion DaySunRotation = Quaternion.Euler(36f, 146f, 0f);
        public static readonly Color DaySunColor = new Color(1.0f, 0.93f, 0.80f, 1f);
        public const float DaySunIntensity = 2.55f;
        public const float DaySunShadowStrength = 0.76f;

        public static readonly Color DayAmbSky = new Color(0.44f, 0.50f, 0.64f, 1f);
        public static readonly Color DayAmbEquator = new Color(0.36f, 0.39f, 0.46f, 1f);
        public static readonly Color DayAmbGround = new Color(0.24f, 0.21f, 0.20f, 1f);
        public const float DayAmbIntensity = 0.76f;

        public static readonly Color FogAndNearHaze = new Color(0.85f, 0.79f, 0.67f, 1f);
        public static readonly Color FarHorizonHaze = new Color(0.62f, 0.70f, 0.84f, 1f);
        public const float DayScatter = 0.65f;

        public const float DayPostExposure = 0.28f;
        public const float DayContrast = 8f;
        public static readonly Color DayShadowTone = new Color(0.44f, 0.50f, 0.63f, 1f);
        public static readonly Color DayHighlightTone = new Color(1.0f, 0.93f, 0.80f, 1f);
        public const float DayBloomIntensity = 0.35f;
        public const float DayBloomThreshold = 1.55f;

        public static readonly Quaternion DuskSunRotation = Quaternion.Euler(28f, 52f, 0f);
        public static readonly Color DuskSunColor = new Color(0.50f, 0.64f, 0.94f, 1f);
        public const float DuskSunIntensity = 1.38f;
        public const float DuskSunShadowStrength = 0.68f;

        public static readonly Color DuskAmbSky = new Color(0.28f, 0.38f, 0.62f, 1f);
        public static readonly Color DuskAmbEquator = new Color(0.22f, 0.29f, 0.48f, 1f);
        public static readonly Color DuskAmbGround = new Color(0.14f, 0.14f, 0.22f, 1f);
        public const float DuskAmbIntensity = 0.78f;

        public static readonly Color DuskNearHaze = new Color(0.20f, 0.27f, 0.46f, 1f);
        public static readonly Color DuskFarHaze = new Color(0.15f, 0.22f, 0.40f, 1f);
        public const float DuskScatter = 0.35f;

        public const float DuskPostExposure = 0.34f;
        public const float DuskContrast = 15f;
        public static readonly Color DuskShadowTone = new Color(0.26f, 0.35f, 0.58f, 1f);
        public static readonly Color DuskHighlightTone = new Color(1.0f, 0.84f, 0.58f, 1f);
        public const float DuskBloomIntensity = 1.05f;
        public const float DuskBloomThreshold = 1.00f;

        readonly List<Material> hazeMaterials = new List<Material>();
        readonly List<Material> spriteHazeMaterials = new List<Material>();
        ColorAdjustments cachedCa;
        SplitToning cachedSt;
        Bloom cachedBl;
        bool wasBattleActive;
        float lastBattleDim;

        public static void Boot()
        {
            if (instance) return;
            var existing = FindFirstObjectByType<EchoLook>();
            if (existing)
            {
                instance = existing;
                return;
            }
            var go = new GameObject("EchoLook");
            if (Application.isPlaying) DontDestroyOnLoad(go);
            instance = go.AddComponent<EchoLook>();
        }

        void Awake()
        {
            if (Application.isPlaying && instance && instance != this)
            {
                Destroy(gameObject);
                return;
            }
            instance = this;
            if (Application.isPlaying)
            {
                SceneManager.sceneLoaded -= OnSceneLoaded;
                SceneManager.sceneLoaded += OnSceneLoaded;
            }
        }

        void OnEnable()
        {
            if (!instance) instance = this;
            if (!Application.isPlaying)
            {
                Apply();
            }
        }

        void OnDestroy()
        {
            if (instance != this) return;
            SceneManager.sceneLoaded -= OnSceneLoaded;
            instance = null;
        }

        void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            if (!Application.isPlaying) return;
            if (mode == LoadSceneMode.Additive && scene.name != "Valley") return;
            StopAllCoroutines();
            StartCoroutine(ApplySequence());
        }

        IEnumerator Start()
        {
            if (!Application.isPlaying)
            {
                Apply();
                yield break;
            }
            yield return StartCoroutine(ApplySequence());
        }

        IEnumerator ApplySequence()
        {
            yield return null;
            yield return null;
            Apply();

            yield return new WaitForSecondsRealtime(1.0f);
            Apply();

            yield return new WaitForSecondsRealtime(1.5f);
            SyncMaterials();
            ApplyTimeOfDayBlend(EchoTimeOfDay.CurrentBlend, false);
        }

        void LateUpdate()
        {
            if (SceneManager.GetActiveScene().name == "FxLab") return;
            if (EchoRoomLightingAuthority.ShouldYieldLegacyLighting()) return;

            var cfg = Cfg;
            var mainCam = Camera.main;
            if (mainCam && mainCam.TryGetComponent<UniversalAdditionalCameraData>(out var mainCamData) && mainCamData.antialiasing != AntialiasingMode.None)
                mainCamData.antialiasing = AntialiasingMode.None;

            bool inBattle = Application.isPlaying && EchoWorldState.InBattle;
            float targetFogDensity = inBattle ? cfg.battleFogDensity : cfg.dayFogDensity;
            if (!Mathf.Approximately(RenderSettings.fogDensity, targetFogDensity))
                RenderSettings.fogDensity = targetFogDensity;

            if (Application.isPlaying && wasBattleActive != inBattle)
            {
                wasBattleActive = inBattle;
                if (!inBattle)
                {
                    EchoWorldState.BattleStageDim = 0f;
                    lastBattleDim = 0f;
                }
                SyncMaterials();
                ApplyTimeOfDayBlend(EchoTimeOfDay.CurrentBlend, true);
                if (EchoTimeOfDay.Instance) EchoTimeOfDay.Instance.RefreshWindowGlow();
            }

            var sun = RenderSettings.sun;
            if (inBattle)
            {
                float dim = Mathf.Clamp01(EchoWorldState.BattleStageDim);
                if (dim > 0.001f || lastBattleDim > 0.001f)
                {
                    lastBattleDim = dim;
                    if (sun) sun.intensity = cfg.daySunIntensity * (1f - 0.52f * dim);
                    RenderSettings.ambientIntensity = cfg.dayAmbIntensity * (1f - 0.45f * dim);
                    if (!cachedCa || !cachedSt || !cachedBl) ApplyPostFxVolumes();
                    if (cachedCa)
                    {
                        cachedCa.postExposure.Override(cfg.dayPostExposure - 0.35f * dim);
                        cachedCa.contrast.Override(cfg.dayContrast + 14f * dim);
                    }
                    if (cachedBl)
                    {
                        cachedBl.intensity.Override(cfg.dayBloomIntensity + 0.55f * dim);
                        cachedBl.threshold.Override(Mathf.Lerp(cfg.dayBloomThreshold, 1.05f, dim));
                    }
                }
            }
            if (!sun) return;
            if (hazeMaterials.Count == 0) EnsureHazeRendererFeatureActive();

            Vector3 sunDir = -sun.transform.forward;
            Vector4 sunVec = new Vector4(sunDir.x, sunDir.y, sunDir.z, 0f);
            float effectiveT = inBattle ? 0f : Mathf.SmoothStep(0f, 1f, EchoTimeOfDay.CurrentBlend);
            float nearStart = inBattle ? cfg.battleHazeNearStart : cfg.dayHazeNearStart;
            float hazeDensity = inBattle ? cfg.battleHazeDensity : cfg.dayHazeDensity;
            float hazeScatter = inBattle ? 0.95f : Mathf.Lerp(cfg.dayScatter, cfg.duskScatter, effectiveT);
            for (int i = hazeMaterials.Count - 1; i >= 0; i--)
            {
                var hm = hazeMaterials[i];
                if (!hm) { hazeMaterials.RemoveAt(i); continue; }
                hm.SetVector(SunDirId, sunVec);
                if (hm.HasProperty(NearStartId)) hm.SetFloat(NearStartId, nearStart);
                hm.SetFloat(DensityId, hazeDensity);
                hm.SetFloat(ScatterId, hazeScatter);
            }
        }

        public static Light ResolveSun()
        {
            var sun = RenderSettings.sun;
            if (!sun && EchoTimeOfDay.Instance) sun = EchoTimeOfDay.Instance.sun;
            if (!sun)
            {
                var tod = FindFirstObjectByType<EchoTimeOfDay>();
                if (tod && tod.sun) sun = tod.sun;
            }
            if (!sun)
            {
                foreach (var l in FindObjectsByType<Light>(FindObjectsSortMode.None))
                    if (l && l.type == LightType.Directional && l.isActiveAndEnabled) { sun = l; break; }
            }
            if (sun && RenderSettings.sun != sun) RenderSettings.sun = sun;
            return sun;
        }

        public static void SetTimeOfDayBlend(float rawBlend, bool updateGI = true)
        {
            if (instance) instance.ApplyTimeOfDayBlend(rawBlend, updateGI);
        }

        public void Apply()
        {
            if (SceneManager.GetActiveScene().name == "FxLab") return;
            if (EchoRoomLightingAuthority.ShouldYieldLegacyLighting()) return;

            var cfg = Cfg;
            Shader.SetGlobalTexture("_EchoRippleTex", Resources.Load<Texture2D>("EchoWater/ripple"));

            EchoStyleUnify.DisableFullScreenBlurs();
            EchoStyleUnify.EnableSsao();
            EnsureHazeRendererFeatureActive();

            if (GraphicsSettings.currentRenderPipeline is UniversalRenderPipelineAsset urp)
            {
                urp.supportsCameraOpaqueTexture = true;
                urp.maxAdditionalLightsCount = 8;
            }
            if (QualitySettings.renderPipeline is UniversalRenderPipelineAsset qUrp && qUrp != GraphicsSettings.currentRenderPipeline)
            {
                qUrp.supportsCameraOpaqueTexture = true;
                qUrp.maxAdditionalLightsCount = 8;
            }

            var tod = EchoTimeOfDay.Instance ? EchoTimeOfDay.Instance : FindFirstObjectByType<EchoTimeOfDay>();
            var sun = ResolveSun();
            if (tod && !tod.sun && sun) tod.sun = sun;

            if (sun)
            {
                sun.transform.rotation = Quaternion.Euler(cfg.daySunEuler);
                sun.color = cfg.daySunColor;
                sun.intensity = cfg.daySunIntensity;
                sun.shadowStrength = cfg.daySunShadowStrength;
            }

            RenderSettings.ambientMode = AmbientMode.Trilight;
            RenderSettings.ambientIntensity = cfg.dayAmbIntensity;
            RenderSettings.ambientSkyColor = cfg.dayAmbSky;
            RenderSettings.ambientEquatorColor = cfg.dayAmbEquator;
            RenderSettings.ambientGroundColor = cfg.dayAmbGround;

            bool inBattle = Application.isPlaying && EchoWorldState.InBattle;
            RenderSettings.fog = true;
            RenderSettings.fogMode = FogMode.ExponentialSquared;
            RenderSettings.fogColor = cfg.dayNearHaze;
            RenderSettings.fogDensity = inBattle ? cfg.battleFogDensity : cfg.dayFogDensity;

            EchoSky.Apply();
            ApplyPostFxVolumes();
            SyncMaterials();

            if (Application.isPlaying)
            {
                foreach (var tr in Resources.FindObjectsOfTypeAll<Transform>())
                {
                    if (tr && tr.name == "Motes" && tr.gameObject.scene.IsValid() && !tr.gameObject.activeSelf)
                        tr.gameObject.SetActive(true);
                }
                EchoLightPool.EnsurePoolInActiveScene();
            }

            foreach (var cd in FindObjectsByType<UniversalAdditionalCameraData>(FindObjectsSortMode.None))
            {
                if (cd && cd.antialiasing != AntialiasingMode.None) cd.antialiasing = AntialiasingMode.None;
            }

            if (tod)
            {
                tod.Recapture();
                ApplyTimeOfDayBlend(tod.Blend, false);
                tod.RefreshWindowGlow();
            }
            if (Application.isPlaying) DynamicGI.UpdateEnvironment();
        }

        /// <summary>Zero-allocation per-frame / transition blend between Day (0) and OT2 Indigo-Twilight / Warm Lantern Night (1).</summary>
        public void ApplyTimeOfDayBlend(float rawBlend, bool updateGI = true)
        {
            if (SceneManager.GetActiveScene().name == "FxLab") return;
            if (EchoRoomLightingAuthority.ShouldYieldLegacyLighting()) return;

            var cfg = Cfg;
            bool inBattle = Application.isPlaying && EchoWorldState.InBattle;
            float b = inBattle ? 0f : Mathf.Clamp01(rawBlend);
            float t = Mathf.SmoothStep(0f, 1f, b);
            float dim = inBattle ? Mathf.Clamp01(EchoWorldState.BattleStageDim) : 0f;

            var sun = ResolveSun();
            if (sun)
            {
                sun.transform.rotation = Quaternion.Slerp(Quaternion.Euler(cfg.daySunEuler), Quaternion.Euler(cfg.duskSunEuler), t);
                sun.color = Color.Lerp(cfg.daySunColor, cfg.duskSunColor, t);
                sun.intensity = Mathf.Lerp(cfg.daySunIntensity, cfg.duskSunIntensity, t) * (1f - 0.52f * dim);
                sun.shadowStrength = Mathf.Lerp(cfg.daySunShadowStrength, cfg.duskSunShadowStrength, t);
            }

            RenderSettings.ambientMode = AmbientMode.Trilight;
            RenderSettings.ambientIntensity = Mathf.Lerp(cfg.dayAmbIntensity, cfg.duskAmbIntensity, t) * (1f - 0.45f * dim);
            RenderSettings.ambientSkyColor = Color.Lerp(cfg.dayAmbSky, cfg.duskAmbSky, t);
            RenderSettings.ambientEquatorColor = Color.Lerp(cfg.dayAmbEquator, cfg.duskAmbEquator, t);
            RenderSettings.ambientGroundColor = Color.Lerp(cfg.dayAmbGround, cfg.duskAmbGround, t);

            Color nearHaze = Color.Lerp(cfg.dayNearHaze, cfg.duskNearHaze, t);
            Color farHaze = Color.Lerp(cfg.dayFarHaze, cfg.duskFarHaze, t);
            float scatter = inBattle ? 0.95f : Mathf.Lerp(cfg.dayScatter, cfg.duskScatter, t);

            RenderSettings.fog = true;
            RenderSettings.fogMode = FogMode.ExponentialSquared;
            RenderSettings.fogColor = nearHaze;
            RenderSettings.fogDensity = inBattle ? cfg.battleFogDensity : cfg.dayFogDensity;

            Vector3 sunDir = sun ? -sun.transform.forward : new Vector3(-0.623f, 0.545f, -0.561f);
            Vector4 sunVec = new Vector4(sunDir.x, sunDir.y, sunDir.z, 0f);
            for (int i = hazeMaterials.Count - 1; i >= 0; i--)
            {
                var hm = hazeMaterials[i];
                if (!hm) { hazeMaterials.RemoveAt(i); continue; }
                hm.SetVector(SunDirId, sunVec);
                hm.SetColor(HazeColorId, nearHaze);
                hm.SetColor(FarColorId, farHaze);
                hm.SetFloat(ScatterId, scatter);
                hm.SetFloat(EdgeLightId, 0f);
            }

            if (Application.isPlaying)
            {
                var sharedSprite = EchoFx.SpriteMat();
                if (sharedSprite && sharedSprite.HasProperty(HazeColorId))
                    sharedSprite.SetColor(HazeColorId, nearHaze);
            }

            for (int i = spriteHazeMaterials.Count - 1; i >= 0; i--)
            {
                var sm = spriteHazeMaterials[i];
                if (!sm) { spriteHazeMaterials.RemoveAt(i); continue; }
                sm.SetColor(HazeColorId, nearHaze);
            }

            if (!cachedCa || !cachedSt || !cachedBl) ApplyPostFxVolumes();
            if (cachedCa)
            {
                cachedCa.postExposure.Override(Mathf.Lerp(cfg.dayPostExposure, cfg.duskPostExposure, t) - 0.35f * dim);
                cachedCa.contrast.Override(Mathf.Lerp(cfg.dayContrast, cfg.duskContrast, t) + 14f * dim);
            }
            if (cachedSt)
            {
                cachedSt.shadows.Override(Color.Lerp(cfg.dayShadowTone, cfg.duskShadowTone, t));
                cachedSt.highlights.Override(Color.Lerp(cfg.dayHighlightTone, cfg.duskHighlightTone, t));
            }
            if (cachedBl)
            {
                cachedBl.intensity.Override(Mathf.Lerp(cfg.dayBloomIntensity, cfg.duskBloomIntensity, t) + 0.55f * dim);
                cachedBl.threshold.Override(Mathf.Lerp(Mathf.Lerp(cfg.dayBloomThreshold, cfg.duskBloomThreshold, t), 1.05f, dim));
            }

            if (updateGI && Application.isPlaying) DynamicGI.UpdateEnvironment();
        }

        void ApplyPostFxVolumes()
        {
            Volume targetVol = null;
            var volumes = FindObjectsByType<Volume>(FindObjectsSortMode.None);
            foreach (var v in volumes)
            {
                if (!v) continue;
                if (v.name == "PostFX_Dusk") { if (v.weight != 0f) v.weight = 0f; continue; }
                if (v.name == "PostFX" && (v.sharedProfile != null || (Application.isPlaying && v.profile != null)))
                    targetVol = v;
            }
            if (!targetVol)
            {
                foreach (var v in volumes)
                {
                    if (v && v.isGlobal && v.priority == 0f && v.name != "EchoDof" && v.name != "PostFX_Dusk" &&
                        (v.sharedProfile != null || (Application.isPlaying && v.profile != null)))
                    {
                        targetVol = v;
                        break;
                    }
                }
            }
            if (!targetVol) return;

            var prof = Application.isPlaying ? targetVol.profile : targetVol.sharedProfile;
            if (!prof) return;

            var cfg = Cfg;
            bool inBattle = Application.isPlaying && EchoWorldState.InBattle;
            float effT = inBattle ? 0f : Mathf.SmoothStep(0f, 1f, EchoTimeOfDay.CurrentBlend);

            if (!prof.TryGet(out ColorAdjustments ca)) ca = prof.Add<ColorAdjustments>(true);
            ca.active = true;
            ca.colorFilter.Override(Color.white);
            ca.postExposure.Override(Mathf.Lerp(cfg.dayPostExposure, cfg.duskPostExposure, effT));
            ca.contrast.Override(Mathf.Lerp(cfg.dayContrast, cfg.duskContrast, effT));
            ca.saturation.Override(cfg.saturation);
            cachedCa = ca;

            if (!prof.TryGet(out SplitToning st)) st = prof.Add<SplitToning>(true);
            st.active = true;
            st.shadows.Override(Color.Lerp(cfg.dayShadowTone, cfg.duskShadowTone, effT));
            st.highlights.Override(Color.Lerp(cfg.dayHighlightTone, cfg.duskHighlightTone, effT));
            st.balance.Override(cfg.splitBalance);
            cachedSt = st;

            if (!prof.TryGet(out LiftGammaGain lg)) lg = prof.Add<LiftGammaGain>(true);
            lg.active = true;
            lg.lift.Override(new Vector4(1f, 1f, 1f, 0.008f));
            lg.gamma.Override(new Vector4(1f, 1f, 1f, 0.01f));

            if (!prof.TryGet(out Bloom bl)) bl = prof.Add<Bloom>(true);
            bl.active = true;
            bl.threshold.Override(Mathf.Lerp(cfg.dayBloomThreshold, cfg.duskBloomThreshold, effT));
            bl.intensity.Override(Mathf.Lerp(cfg.dayBloomIntensity, cfg.duskBloomIntensity, effT));
            bl.scatter.Override(cfg.bloomScatter);
            bl.clamp.Override(cfg.bloomClamp);
            cachedBl = bl;

            if (!prof.TryGet(out Vignette vg)) vg = prof.Add<Vignette>(true);
            vg.active = true;
            vg.color.Override(Color.black);
            vg.intensity.Override(cfg.vignetteIntensity);
            vg.smoothness.Override(cfg.vignetteSmoothness);
            vg.rounded.Override(true);
        }

        public void SyncMaterials()
        {
            hazeMaterials.Clear();
            spriteHazeMaterials.Clear();
            EnsureHazeRendererFeatureActive();

            var cfg = Cfg;
            bool inBattle = Application.isPlaying && EchoWorldState.InBattle;
            float effT = inBattle ? 0f : Mathf.SmoothStep(0f, 1f, EchoTimeOfDay.CurrentBlend);
            Color nearHaze = Color.Lerp(cfg.dayNearHaze, cfg.duskNearHaze, effT);
            Color farHaze = Color.Lerp(cfg.dayFarHaze, cfg.duskFarHaze, effT);

            if (Application.isPlaying)
            {
                var sharedSprite = EchoFx.SpriteMat();
                if (sharedSprite) ApplySpriteHaze(sharedSprite, nearHaze);
            }

            var sun = ResolveSun();
            Vector3 sunDir = sun ? -sun.transform.forward : new Vector3(-0.623f, 0.545f, -0.561f);
            Vector4 sunVec = new Vector4(sunDir.x, sunDir.y, sunDir.z, 0f);
            for (int i = 0; i < hazeMaterials.Count; i++)
            {
                if (hazeMaterials[i]) ConfigureHazeMaterial(hazeMaterials[i], sunVec, nearHaze, farHaze, effT, cfg);
            }

            foreach (var t in Resources.FindObjectsOfTypeAll<Texture2D>())
            {
                if (t && (t.name.Contains("共享手绘贴图") || t.name.Contains("cottage_atlas")))
                {
                    t.mipMapBias = -0.9f;
                    t.anisoLevel = 8;
                }
            }

            foreach (var m in Resources.FindObjectsOfTypeAll<Material>())
            {
                if (!m || !m.shader) continue;
                string sname = m.shader.name;

                if (sname == "Echo/Haze")
                {
                    ConfigureHazeMaterial(m, sunVec, nearHaze, farHaze, effT, cfg);
                    if (!hazeMaterials.Contains(m)) hazeMaterials.Add(m);
                }
                else if (sname == "Echo/TiltShift")
                {
                    m.SetFloat("_Radius", 0f);
                    m.SetFloat("_Depth", 0f);
                }
                else if (sname == "Echo/River")
                {
                    m.SetColor("_Shallow", new Color(0.86f, 0.92f, 0.80f, 1f));
                    m.SetColor("_Deep", new Color(0.025f, 0.09f, 0.075f, 1f));
                    m.SetColor("_Absorb", new Color(1.6f, 0.75f, 0.8f, 1f));
                    m.SetColor("_Sky", new Color(0.40f, 0.55f, 0.62f, 1f));
                    m.SetColor("_SkyLow", new Color(0.62f, 0.68f, 0.62f, 1f));
                    m.SetColor("_BankShade", new Color(0.07f, 0.11f, 0.06f, 1f));
                    m.SetFloat("_FoamWidth", 0.16f);
                    m.SetFloat("_Refract", 1f);
                    m.SetFloat("_Ripple", 0.10f);
                    m.SetFloat("_Murk", 0.25f);
                    m.SetFloat("_Flow", 1f);
                }
                else if (m.HasProperty("_HazeStart") || m.HasProperty("_HazeEnd") || sname.Contains("Sprite"))
                {
                    ApplySpriteHaze(m, nearHaze);
                    if (m.HasProperty(HazeColorId) && !spriteHazeMaterials.Contains(m))
                        spriteHazeMaterials.Add(m);
                }
            }
        }

        static void ConfigureHazeMaterial(Material m, Vector4 sunVec, Color nearHaze, Color farHaze, float effT, EchoRenderConfig cfg)
        {
            bool inBattle = Application.isPlaying && EchoWorldState.InBattle;
            m.SetVector(SunDirId, sunVec);
            m.SetColor(HazeColorId, nearHaze);
            m.SetColor(FarColorId, farHaze);
            if (m.HasProperty(NearStartId)) m.SetFloat(NearStartId, inBattle ? cfg.battleHazeNearStart : cfg.dayHazeNearStart);
            m.SetFloat(DensityId, inBattle ? cfg.battleHazeDensity : cfg.dayHazeDensity);
            m.SetFloat(ScatterId, inBattle ? 0.95f : Mathf.Lerp(cfg.dayScatter, cfg.duskScatter, effT));
            m.SetFloat("_FarMix", 0.72f);
            m.SetFloat("_BaseAO", 0f);
            m.SetFloat("_Grime", 0f);
            m.SetFloat("_Facade", 0f);
            m.SetFloat("_Masonry", 0f);
            m.SetFloat("_Dapple", 0f);
            m.SetFloat("_Ridge", 0f);
            m.SetFloat(EdgeLightId, 0f);
            m.SetFloat("_GrassVar", 0.22f);
        }

        static void ApplySpriteHaze(Material m, Color nearHaze)
        {
            if (m.HasProperty(HazeColorId)) m.SetColor(HazeColorId, nearHaze);
            if (m.HasProperty("_HazeStart")) m.SetFloat("_HazeStart", 38f);
            if (m.HasProperty("_HazeEnd")) m.SetFloat("_HazeEnd", 135f);
        }

        void EnsureHazeRendererFeatureActive()
        {
            ActivateHazeOnPipeline(GraphicsSettings.currentRenderPipeline);
            if (QualitySettings.renderPipeline && QualitySettings.renderPipeline != GraphicsSettings.currentRenderPipeline)
                ActivateHazeOnPipeline(QualitySettings.renderPipeline);
        }

        void ActivateHazeOnPipeline(RenderPipelineAsset rp)
        {
            if (!rp) return;
            var fi = rp.GetType().GetField("m_RendererDataList", BindingFlags.NonPublic | BindingFlags.Instance);
            var list = fi != null ? fi.GetValue(rp) as ScriptableRendererData[] : null;
            if (list == null) return;
            foreach (var rd in list)
            {
                if (!rd) continue;
                foreach (var f in rd.rendererFeatures)
                {
                    var fs = f as FullScreenPassRendererFeature;
                    if (fs == null || !fs.passMaterial || !fs.passMaterial.shader) continue;
                    if (fs.passMaterial.shader.name == "Echo/Haze")
                    {
                        f.SetActive(true);
                        if (!hazeMaterials.Contains(fs.passMaterial)) hazeMaterials.Add(fs.passMaterial);
                    }
                }
            }
        }
    }
}
