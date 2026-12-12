using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace EchoDemo
{
    /// <summary>
    /// Runtime &amp; Edit-Mode HD-2D Day/Night lighting controller.
    /// Routes all RenderSettings writes through <see cref="RoomLightingProfile"/> to preserve single-authority governance,
    /// while smoothly driving Sun/Moon light, APV scale, ACES post-FX, Cloud Cookie, volumetric scattering and aerial perspective,
    /// Skybox, and village lantern/window lights.
    /// </summary>
    [ExecuteAlways]
    public sealed class EchoDayNightController : MonoBehaviour
    {
        public static EchoDayNightController Instance { get; private set; }

        [Header("Configuration")]
        public EchoDayNightProfile profile;
        public EchoRoomLightingAuthority lightingAuthority;
        public Light mainLight;
        public UniversalRendererData activeRenderer;
        public EchoRoomCloudCookie cloudCookie;
        public EchoForestSkyDriver skyDriver;

        [Header("Time Of Day (0..24h)")]
        [Range(0f, 24f)] public float timeOfDay = 12.0f;
        public bool autoAdvance = false;
        [Tooltip("Real-time seconds for a full 24-hour cycle when autoAdvance is enabled.")]
        public float dayLengthSeconds = 360f;
        public bool enableHotkeyT = true;
        public float presetTransitionSeconds = 2.0f;

        [Serializable]
        public struct LocalLightEntry
        {
            public Light light;
            public float baseIntensity;
        }

        [Header("Village Local Lights (Auto-scaled at Dusk & Night)")]
        public List<LocalLightEntry> localLights = new List<LocalLightEntry>();

        // Zero is neutral for scenes without a room controller. Sky-only rooms already
        // receive reflectionIntensity through RenderSettings, so never attenuate them twice.
        static readonly int ProbeAttenuation = Shader.PropertyToID("_EchoProbeAttenuation");
        private ReflectionProbe m_StaticProbe;

        private RoomLightingProfile m_RuntimeRoomProfile;
        private float m_LastAppliedHour = -1f;
        private bool m_Transitioning;
        private float m_TransitionFromHour;
        private float m_TransitionToHour;
        private float m_TransitionElapsed;
        private EchoTimePreset m_CurrentPreset = EchoTimePreset.Day;

        private void OnEnable()
        {
            if (Application.isPlaying || Instance == null) Instance = this;
            ResolveStaticProbe();
            ResolveReferences();
            ApplyNow();
        }

        private void OnDisable()
        {
            if (Instance == this)
            {
                Shader.SetGlobalFloat(ProbeAttenuation, 0f);
                Instance = null;
            }
            if (m_RuntimeRoomProfile != null)
            {
                if (Application.isPlaying) Destroy(m_RuntimeRoomProfile);
                else DestroyImmediate(m_RuntimeRoomProfile);
                m_RuntimeRoomProfile = null;
            }
        }

        private void ResolveStaticProbe()
        {
            m_StaticProbe = FindObjectsByType<ReflectionProbe>(FindObjectsSortMode.None)
                .FirstOrDefault(p => p.gameObject.scene == gameObject.scene &&
                    p.isActiveAndEnabled && p.mode != ReflectionProbeMode.Realtime && p.texture);
        }

        private void OnValidate()
        {
            timeOfDay = Mathf.Repeat(timeOfDay, 24f);
            if (!Application.isPlaying && isActiveAndEnabled)
            {
                ResolveStaticProbe();
                ResolveReferences();
                ApplyNow();
            }
        }

        private void Update()
        {
            if (!Application.isPlaying)
            {
                if (!Mathf.Approximately(timeOfDay, m_LastAppliedHour))
                    ApplyNow();
                return;
            }

            if (enableHotkeyT && Input.GetKeyDown(KeyCode.T))
                CycleNextPreset();

            if (m_Transitioning)
            {
                m_TransitionElapsed += Time.deltaTime;
                float u = Mathf.Clamp01(m_TransitionElapsed / Mathf.Max(0.05f, presetTransitionSeconds));
                float delta = Mathf.Repeat(m_TransitionToHour - m_TransitionFromHour, 24f);
                timeOfDay = Mathf.Repeat(m_TransitionFromHour + delta * Mathf.SmoothStep(0f, 1f, u), 24f);
                if (u >= 1f)
                {
                    timeOfDay = m_TransitionToHour;
                    m_Transitioning = false;
                }
                ApplyNow();
            }
            else if (autoAdvance && dayLengthSeconds > 1f)
            {
                timeOfDay = Mathf.Repeat(timeOfDay + (24f / dayLengthSeconds) * Time.deltaTime, 24f);
                ApplyNow();
            }
            else if (!Mathf.Approximately(timeOfDay, m_LastAppliedHour))
            {
                ApplyNow();
            }
        }

        public void SetTimeOfDay(float hour24, bool instant = true)
        {
            float target = Mathf.Repeat(hour24, 24f);
            if (instant || !Application.isPlaying)
            {
                m_Transitioning = false;
                timeOfDay = target;
                ApplyNow();
            }
            else
            {
                m_TransitionFromHour = timeOfDay;
                m_TransitionToHour = target;
                m_TransitionElapsed = 0f;
                m_Transitioning = true;
            }
        }

        public void SetPreset(EchoTimePreset preset, bool instant = false)
        {
            m_CurrentPreset = preset;
            SetTimeOfDay(EchoDayNightProfile.GetPresetHour(preset), instant);
        }

        public void CycleNextPreset()
        {
            m_CurrentPreset = (EchoTimePreset)(((int)m_CurrentPreset + 1) % 4);
            SetTimeOfDay(EchoDayNightProfile.GetPresetHour(m_CurrentPreset), instant: false);
        }

        public void ResolveReferences()
        {
            if (!lightingAuthority) lightingAuthority = FindFirstObjectByType<EchoRoomLightingAuthority>();
            if (!cloudCookie) cloudCookie = FindFirstObjectByType<EchoRoomCloudCookie>();
            if (!skyDriver) skyDriver = FindFirstObjectByType<EchoForestSkyDriver>();
            if (!mainLight)
            {
                foreach (var l in FindObjectsByType<Light>(FindObjectsSortMode.None))
                {
                    if (l && l.type == LightType.Directional) { mainLight = l; break; }
                }
            }
            if (localLights.Count == 0)
            {
                foreach (var l in FindObjectsByType<Light>(FindObjectsSortMode.None))
                {
                    if (l && l.type == LightType.Point && l.gameObject.activeInHierarchy)
                        localLights.Add(new LocalLightEntry { light = l, baseIntensity = Mathf.Max(1.0f, l.intensity) });
                }
            }
        }

        public void ApplyNow()
        {
            if (!profile)
            {
                if (Instance == this) Shader.SetGlobalFloat(ProbeAttenuation, 0f);
                return;
            }
            ResolveReferences();

            EchoDayNightKeyframe k = profile.Evaluate(timeOfDay);
            m_LastAppliedHour = timeOfDay;

            // 1. Main Directional Light (Sun / Moon)
            if (mainLight)
            {
                mainLight.transform.rotation = Quaternion.Euler(k.sunEuler);
                mainLight.color = k.sunColor;
                mainLight.intensity = k.sunIntensity;
                mainLight.shadowStrength = k.shadowStrength;
            }

            // 2. Ambient, Skybox & Reflection via RoomLightingProfile single authority
            if (!m_RuntimeRoomProfile)
            {
                m_RuntimeRoomProfile = ScriptableObject.CreateInstance<RoomLightingProfile>();
                m_RuntimeRoomProfile.hideFlags = HideFlags.DontSave;
            }
            Volume targetVol = lightingAuthority ? lightingAuthority.globalVolume : null;
            VolumeProfile volProf = targetVol ? targetVol.sharedProfile : (lightingAuthority && lightingAuthority.profile ? lightingAuthority.profile.globalVolumeProfile : null);

            m_RuntimeRoomProfile.ambientMode = AmbientMode.Trilight;
            m_RuntimeRoomProfile.ambientIntensity = k.ambientIntensity;
            m_RuntimeRoomProfile.ambientSkyColor = k.ambientSky;
            m_RuntimeRoomProfile.ambientEquatorColor = k.ambientEquator;
            m_RuntimeRoomProfile.ambientGroundColor = k.ambientGround;
            m_RuntimeRoomProfile.fog = false;
            m_RuntimeRoomProfile.fogColor = Color.black;
            m_RuntimeRoomProfile.fogDensity = 0f;
            m_RuntimeRoomProfile.skybox = profile.skyboxMaterial;
            m_RuntimeRoomProfile.reflectionIntensity = k.reflectionIntensity;
            if (Instance == this)
                Shader.SetGlobalFloat(ProbeAttenuation, m_StaticProbe && m_StaticProbe.isActiveAndEnabled
                    ? 1f - k.reflectionIntensity : 0f);
            m_RuntimeRoomProfile.globalVolumeProfile = volProf;
            m_RuntimeRoomProfile.ApplyToScene(targetVol);

            // 3. Volume Post-Processing & APV Indirect Scale
            if (volProf)
            {
                if (volProf.TryGet(out ColorAdjustments ca))
                {
                    ca.postExposure.Override(k.postExposure);
                    ca.contrast.Override(k.contrast);
                    ca.saturation.Override(k.saturation);
                    ca.colorFilter.Override(k.colorFilter);
                }
                if (volProf.TryGet(out Bloom bl))
                {
                    bl.threshold.Override(k.bloomThreshold);
                    bl.intensity.Override(k.bloomIntensity);
                    bl.scatter.Override(k.bloomScatter);
                    bl.tint.Override(k.bloomTint);
                }
                if (volProf.TryGet(out ProbeVolumesOptions pvo))
                {
                    pvo.intensityMultiplier.Override(k.apvIntensity);
                    pvo.skyOcclusionIntensityMultiplier.Override(k.apvSkyOcc);
                }
            }

            // 4. Volumetric scattering and aerial perspective
            if (activeRenderer)
            {
                var volFeat = activeRenderer.rendererFeatures.OfType<EchoVolumetricSunFeature>().FirstOrDefault();
                if (volFeat != null)
                {
                    volFeat.settings.intensity = k.scatterIntensity;
                    volFeat.SetActive(k.aerialDensity > 0.0001f || volFeat.settings.intensity > 0.001f);
                    volFeat.settings.aerialStart = k.aerialStart;
                    volFeat.settings.aerialDensity = k.aerialDensity;
                    volFeat.settings.aerialMaxMix = k.aerialMaxMix;
                    volFeat.settings.aerialCoolColor = k.aerialCool;
                    volFeat.settings.aerialWarmColor = k.aerialWarm;
                }
            }

            // 5. Cloud Cookie
            if (cloudCookie)
            {
                cloudCookie.cloudCoverage = k.cloudCoverage;
                cloudCookie.cloudStrength = k.cloudStrength;
                cloudCookie.ForceRender();
            }

            // 6. Skybox Time-Of-Day Blend
            if (skyDriver)
            {
                skyDriver.syncFromEchoTimeOfDay = false;
                skyDriver.manualTodBlend = k.skyTodBlend;
                skyDriver.ApplyNow(force: false);
            }

            // 7. Village Warm Lantern / Window Lights + Automatic Unified AE Deep Glow
            for (int i = 0; i < localLights.Count; i++)
            {
                var entry = localLights[i];
                if (!entry.light) continue;
                entry.light.intensity = entry.baseIntensity * k.localLightMultiplier;
                var glow = entry.light.GetComponent<EchoLightGlow>();
                if (!glow) glow = entry.light.gameObject.AddComponent<EchoLightGlow>();
                glow.ApplyGlowNow();
            }
            EchoLightGlow.EnsureOnAllLocalLightsInScene();
        }
    }
}
