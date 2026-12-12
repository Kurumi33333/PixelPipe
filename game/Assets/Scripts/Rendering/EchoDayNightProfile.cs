using System;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace EchoDemo
{
    public enum EchoTimePreset
    {
        Dawn = 0,
        Day = 1,
        Dusk = 2,
        Night = 3
    }

    [Serializable]
    public struct EchoDayNightKeyframe
    {
        public string label;
        [Range(0f, 24f)] public float hour;

        [Header("Main Light (Sun / Moon)")]
        public Vector3 sunEuler;
        public Color sunColor;
        public float sunIntensity;
        [Range(0f, 1f)] public float shadowStrength;

        [Header("Trilight Ambient & Reflection (Linear)")]
        [Range(0f, 2f)] public float ambientIntensity;
        public Color ambientSky;
        public Color ambientEquator;
        public Color ambientGround;
        [Range(0f, 2f)] public float reflectionIntensity;

        [Header("APV Indirect Scale")]
        [Range(0f, 2f)] public float apvIntensity;
        [Range(0f, 2f)] public float apvSkyOcc;

        [Header("Post-Processing (ACES)")]
        public float postExposure;
        public float contrast;
        public float saturation;
        public Color colorFilter;
        public float bloomThreshold;
        public float bloomIntensity;
        [Range(0f, 1f)] public float bloomScatter;
        public Color bloomTint;

        [Header("Cloud Cookie, Volumetric Sun & Aerial Perspective")]
        [Range(0f, 1f)] public float cloudCoverage;
        [Range(0f, 1f)] public float cloudStrength;
        [Range(0f, 3f)] public float scatterIntensity;
        public float aerialStart;
        public float aerialDensity;
        [Range(0f, 0.85f)] public float aerialMaxMix;
        public Color aerialCool;
        public Color aerialWarm;

        [Header("Village Local Lights & Skybox")]
        public float localLightMultiplier;
        [Range(0f, 1f)] public float skyTodBlend;

        public static EchoDayNightKeyframe Lerp(in EchoDayNightKeyframe a, in EchoDayNightKeyframe b, float t)
        {
            float s = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(t));
            Quaternion qa = Quaternion.Euler(a.sunEuler);
            Quaternion qb = Quaternion.Euler(b.sunEuler);
            return new EchoDayNightKeyframe
            {
                label = s < 0.5f ? a.label : b.label,
                hour = Mathf.Lerp(a.hour, b.hour, s),
                sunEuler = Quaternion.Slerp(qa, qb, s).eulerAngles,
                sunColor = Color.Lerp(a.sunColor, b.sunColor, s),
                sunIntensity = Mathf.Lerp(a.sunIntensity, b.sunIntensity, s),
                shadowStrength = Mathf.Lerp(a.shadowStrength, b.shadowStrength, s),
                ambientIntensity = Mathf.Lerp(a.ambientIntensity, b.ambientIntensity, s),
                ambientSky = Color.Lerp(a.ambientSky, b.ambientSky, s),
                ambientEquator = Color.Lerp(a.ambientEquator, b.ambientEquator, s),
                ambientGround = Color.Lerp(a.ambientGround, b.ambientGround, s),
                reflectionIntensity = Mathf.Lerp(a.reflectionIntensity, b.reflectionIntensity, s),
                apvIntensity = Mathf.Lerp(a.apvIntensity, b.apvIntensity, s),
                apvSkyOcc = Mathf.Lerp(a.apvSkyOcc, b.apvSkyOcc, s),
                postExposure = Mathf.Lerp(a.postExposure, b.postExposure, s),
                contrast = Mathf.Lerp(a.contrast, b.contrast, s),
                saturation = Mathf.Lerp(a.saturation, b.saturation, s),
                colorFilter = Color.Lerp(a.colorFilter, b.colorFilter, s),
                bloomThreshold = Mathf.Lerp(a.bloomThreshold, b.bloomThreshold, s),
                bloomIntensity = Mathf.Lerp(a.bloomIntensity, b.bloomIntensity, s),
                bloomScatter = Mathf.Lerp(a.bloomScatter, b.bloomScatter, s),
                bloomTint = Color.Lerp(a.bloomTint, b.bloomTint, s),
                cloudCoverage = Mathf.Lerp(a.cloudCoverage, b.cloudCoverage, s),
                cloudStrength = Mathf.Lerp(a.cloudStrength, b.cloudStrength, s),
                scatterIntensity = Mathf.Lerp(a.scatterIntensity, b.scatterIntensity, s),
                aerialStart = Mathf.Lerp(a.aerialStart, b.aerialStart, s),
                aerialDensity = Mathf.Lerp(a.aerialDensity, b.aerialDensity, s),
                aerialMaxMix = Mathf.Lerp(a.aerialMaxMix, b.aerialMaxMix, s),
                aerialCool = Color.Lerp(a.aerialCool, b.aerialCool, s),
                aerialWarm = Color.Lerp(a.aerialWarm, b.aerialWarm, s),
                localLightMultiplier = Mathf.Lerp(a.localLightMultiplier, b.localLightMultiplier, s),
                skyTodBlend = Mathf.Lerp(a.skyTodBlend, b.skyTodBlend, s)
            };
        }
    }

    /// <summary>
    /// Data-driven 24-hour HD-2D Day/Night lighting profile built on the locked Linear + PCSS + Far-Aerial baseline.
    /// </summary>
    [CreateAssetMenu(fileName = "EchoDayNightProfile", menuName = "Echo/Lighting/Day-Night Profile")]
    public sealed class EchoDayNightProfile : ScriptableObject
    {
        public Material skyboxMaterial;
        public EchoDayNightKeyframe[] keyframes;

        public static float GetPresetHour(EchoTimePreset preset)
        {
            return preset switch
            {
                EchoTimePreset.Dawn => 6.0f,
                EchoTimePreset.Day => 12.0f,
                EchoTimePreset.Dusk => 18.0f,
                EchoTimePreset.Night => 22.5f,
                _ => 12.0f
            };
        }

        public EchoDayNightKeyframe Evaluate(float hour24)
        {
            if (keyframes == null || keyframes.Length == 0)
                PopulateOt2Defaults();

            float h = Mathf.Repeat(hour24, 24f);
            int n = keyframes.Length;
            if (n == 1) return keyframes[0];

            // Find surrounding keyframes cyclically across [0, 24)
            int idxA = n - 1;
            int idxB = 0;
            for (int i = 0; i < n; i++)
            {
                if (keyframes[i].hour <= h)
                {
                    idxA = i;
                    idxB = (i + 1) % n;
                }
            }

            float hA = keyframes[idxA].hour;
            float hB = keyframes[idxB].hour;
            float span = hB >= hA ? (hB - hA) : (24f - hA + hB);
            float dist = h >= hA ? (h - hA) : (24f - hA + h);
            float t = span > 0.0001f ? Mathf.Clamp01(dist / span) : 0f;
            return EchoDayNightKeyframe.Lerp(keyframes[idxA], keyframes[idxB], t);
        }

        public void PopulateOt2Defaults()
        {
            keyframes = new[]
            {
                // 06:00 Dawn: fresh golden-rose morning sun, luminous sunlit dew highlights
                new EchoDayNightKeyframe
                {
                    label = "Dawn", hour = 6.0f,
                    sunEuler = new Vector3(26f, 70f, 0f),
                    sunColor = new Color(1.0f, 0.81f, 0.60f, 1f),
                    sunIntensity = 7f, shadowStrength = 0.96f,
                    ambientIntensity = 0.17f,
                    ambientSky = new Color(0.036f, 0.048f, 0.088f, 1f),
                    ambientEquator = new Color(0.036f, 0.03f, 0.028f, 1f),
                    ambientGround = new Color(0.014f, 0.011f, 0.009f, 1f),
                    reflectionIntensity = 0.62f,
                    apvIntensity = 0.48f, apvSkyOcc = 0.90f,
                    postExposure = 0.28f, contrast = 11f, saturation = 5f,
                    colorFilter = new Color(1.0f, 0.98f, 0.95f, 1f),
                    bloomThreshold = 0.84f, bloomIntensity = 0.40f, bloomScatter = 0.84f,
                    bloomTint = new Color(1.0f, 0.90f, 0.76f, 1f),
                    cloudCoverage = 0.44f, cloudStrength = 0.67f,
                    scatterIntensity = 0.25f,
                    aerialStart = 32f, aerialDensity = 0.058f, aerialMaxMix = 0.50f,
                    aerialCool = new Color(0.11f, 0.14f, 0.22f, 1f),
                    aerialWarm = new Color(0.32f, 0.21f, 0.13f, 1f),
                    localLightMultiplier = 0.95f, skyTodBlend = 0.35f
                },
                // 12:00 Day: locked L1+L2 contrast + luminous sunlit specular & clean feathered Bloom
                new EchoDayNightKeyframe
                {
                    label = "Day", hour = 12.0f,
                    sunEuler = new Vector3(37f, 44f, 0f),
                    sunColor = new Color(1.0f, 0.92f, 0.76f, 1f),
                    sunIntensity = 7.1f, shadowStrength = 0.96f,
                    ambientIntensity = 0.24f,
                    ambientSky = new Color(0.062f, 0.09f, 0.145f, 1f),
                    ambientEquator = new Color(0.04f, 0.046f, 0.048f, 1f),
                    ambientGround = new Color(0.024f, 0.019f, 0.015f, 1f),
                    reflectionIntensity = 1f,
                    apvIntensity = 0.78f, apvSkyOcc = 0.90f,
                    postExposure = 0.54f, contrast = 7f, saturation = 1f,
                    colorFilter = Color.white,
                    bloomThreshold = 0.88f, bloomIntensity = 0.42f, bloomScatter = 0.84f,
                    bloomTint = new Color(1.0f, 0.95f, 0.84f, 1f),
                    cloudCoverage = 0.44f, cloudStrength = 0.68f,
                    scatterIntensity = 0.23f,
                    aerialStart = 30.5f, aerialDensity = 0.072f, aerialMaxMix = 0.52f,
                    aerialCool = new Color(0.17f, 0.21f, 0.29f, 1f),
                    aerialWarm = new Color(0.38f, 0.31f, 0.2f, 1f),
                    localLightMultiplier = 0.55f, skyTodBlend = 0.0f
                },
                // 18:00 Dusk: rich golden-amber sunset + luminous warm cottage & rim highlights
                new EchoDayNightKeyframe
                {
                    label = "Dusk", hour = 18.0f,
                    sunEuler = new Vector3(32f, -38f, 0f),
                    sunColor = new Color(1.0f, 0.64f, 0.32f, 1f),
                    sunIntensity = 8.2f, shadowStrength = 0.96f,
                    ambientIntensity = 0.18f,
                    ambientSky = new Color(0.034f, 0.038f, 0.082f, 1f),
                    ambientEquator = new Color(0.048f, 0.028f, 0.022f, 1f),
                    ambientGround = new Color(0.015f, 0.01f, 0.009f, 1f),
                    reflectionIntensity = 0.52f,
                    apvIntensity = 0.44f, apvSkyOcc = 0.90f,
                    postExposure = 0.28f, contrast = 11f, saturation = 8f,
                    colorFilter = new Color(1.0f, 0.96f, 0.91f, 1f),
                    bloomThreshold = 0.76f, bloomIntensity = 0.48f, bloomScatter = 0.86f,
                    bloomTint = new Color(1.0f, 0.84f, 0.60f, 1f),
                    cloudCoverage = 0.44f, cloudStrength = 0.67f,
                    scatterIntensity = 0.2f,
                    aerialStart = 32f, aerialDensity = 0.06f, aerialMaxMix = 0.54f,
                    aerialCool = new Color(0.09f, 0.1f, 0.19f, 1f),
                    aerialWarm = new Color(0.36f, 0.17f, 0.08f, 1f),
                    localLightMultiplier = 2.25f, skyTodBlend = 0.65f
                },
                // 22:30 Night: Crisp Transparent Silver-Blue Moonlight + Clean Far Aerial Depth + Warm Campfire Pools
                new EchoDayNightKeyframe
                {
                    label = "Night", hour = 22.5f,
                    sunEuler = new Vector3(30f, -40f, 0f),
                    sunColor = new Color(0.64f, 0.82f, 1.0f, 1f),
                    sunIntensity = 3.3f, shadowStrength = 0.84f,
                    ambientIntensity = 0.25f,
                    ambientSky = new Color(0.044f, 0.076f, 0.148f, 1f),
                    ambientEquator = new Color(0.032f, 0.048f, 0.088f, 1f),
                    ambientGround = new Color(0.015f, 0.022f, 0.038f, 1f),
                    reflectionIntensity = 0.12f,
                    apvIntensity = 0.36f, apvSkyOcc = 0.86f,
                    postExposure = 0.36f, contrast = 9f, saturation = 1f,
                    colorFilter = new Color(0.95f, 0.97f, 1.0f, 1f),
                    bloomThreshold = 0.68f, bloomIntensity = 0.44f, bloomScatter = 0.84f,
                    bloomTint = new Color(1.0f, 0.85f, 0.58f, 1f),
                    cloudCoverage = 0.22f, cloudStrength = 0.3f,
                    scatterIntensity = 0.035f,
                    aerialStart = 33f, aerialDensity = 0.07f, aerialMaxMix = 0.56f,
                    aerialCool = new Color(0.062f, 0.105f, 0.185f, 1f),
                    aerialWarm = new Color(0.085f, 0.125f, 0.205f, 1f),
                    localLightMultiplier = 4.9f, skyTodBlend = 1.0f
                }
            };
        }
    }
}
