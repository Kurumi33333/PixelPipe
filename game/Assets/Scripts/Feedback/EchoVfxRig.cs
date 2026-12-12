using UnityEngine;
using UnityEngine.VFX;

namespace EchoDemo
{
    /// <summary>Runtime/Inspector override payload pushed into <see cref="EchoVfxRig"/> and VFX Graph Blackboard properties.</summary>
    public struct EchoVfxOverrides
    {
        public bool overrideColors;
        public Color primaryColor;
        public Color secondaryColor;
        public float hdrIntensity;
        public float scale;
        public float speed;

        public bool overrideLight;
        public float lightIntensity;
        public float lightRange;
        public float lightDuration;

        public static EchoVfxOverrides Default => new EchoVfxOverrides
        {
            overrideColors = false,
            primaryColor = Color.white,
            secondaryColor = Color.white,
            hdrIntensity = 1f,
            scale = 1f,
            speed = 1f,
            overrideLight = false,
            lightIntensity = 12f,
            lightRange = 6f,
            lightDuration = 0.35f,
        };
    }

    /// <summary>
    /// Visual, Inspector-customizable 3D HD-2D combat VFX rig: coordinates VFX Graph GPU particles,
    /// Shuriken particle systems, animated shader meshes (_Progress / HDR tint), and Octopath-style dynamic point light.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class EchoVfxRig : MonoBehaviour
    {
        static readonly int PrimaryColorId = Shader.PropertyToID("PrimaryColor");
        static readonly int SecondaryColorId = Shader.PropertyToID("SecondaryColor");
        static readonly int IntensityId = Shader.PropertyToID("Intensity");
        static readonly int ScaleId = Shader.PropertyToID("Scale");
        static readonly int SpeedId = Shader.PropertyToID("Speed");

        static readonly int MatBaseColorId = Shader.PropertyToID("_BaseColor");
        static readonly int MatColorId = Shader.PropertyToID("_Color");
        static readonly int MatSecondaryColorId = Shader.PropertyToID("_SecondaryColor");
        static readonly int MatEmissionColorId = Shader.PropertyToID("_EmissionColor");
        static readonly int MatIntensityId = Shader.PropertyToID("_Intensity");
        static readonly int MatProgressId = Shader.PropertyToID("_Progress");
        static readonly int MatSpeedId = Shader.PropertyToID("_Speed");
        static readonly int MatCoreColorId = Shader.PropertyToID("_CoreColor");
        static readonly int MatMidColorId = Shader.PropertyToID("_MidColor");
        static readonly int MatRimColorId = Shader.PropertyToID("_RimColor");

        [Header("寿命与节奏")]
        [Min(0.1f)] public float duration = 1.15f;
        [Min(0.05f)] public float meshSweepDuration = 0.42f;
        [Min(0.1f)] public float playbackSpeed = 1f;
        [Min(0.05f)] public float effectScale = 1f;
        public bool loopInPreview;
        public bool persistentLoop;

        [Header("扩散冲击环 & 3D 旋转子体（弹道/风涡可选）")]
        public Transform expandingRing;
        [Min(0.05f)] public float ringStartScale = 0.45f;
        [Min(0.1f)] public float ringEndScale = 2.6f;
        public Transform spinTarget;
        public Vector3 spinEulerPerSec = new Vector3(0f, 360f, 0f);

        [Header("颜色与 HDR 泛光（可在 Inspector 直接替换元素色）")]
        [ColorUsage(true, true)] public Color primaryColor = new Color(1.8f, 1.15f, 0.35f, 1f);
        [ColorUsage(true, true)] public Color secondaryColor = new Color(1.2f, 0.45f, 0.12f, 1f);
        [Range(0.2f, 8f)] public float hdrIntensity = 1.5f;

        [Header("HD-2D 动态点光源（照亮地面法线与角色投影）")]
        public bool enablePointLight = true;
        [Min(0f)] public float lightIntensity = 16f;
        [Min(0.5f)] public float lightRange = 7.5f;
        [Min(0.05f)] public float lightDuration = 0.45f;
        public AnimationCurve lightCurve = new AnimationCurve(
            new Keyframe(0f, 0.25f),
            new Keyframe(0.12f, 1f),
            new Keyframe(0.5f, 0.38f),
            new Keyframe(1f, 0f));

        VisualEffect[] vfxGraphs;
        ParticleSystem[] particleSystems;
        float[] baseEmissionRates;
        MeshRenderer[] meshRenderers;
        TrailRenderer[] trailRenderers;
        Light attachedLight;
        MaterialPropertyBlock propBlock;
        Vector3 authoredLocalScale = Vector3.one;
        bool scaleCaptured;
        bool componentsCached;

        float activeScale = 1f;
        float activeSpeed = 1f;
        float chargeSpeedMul = 1f;
        float activeSqueezeBoost;
        bool activeOverrideColors;
        Color activePrimary = Color.white;
        Color activeSecondary = Color.white;
        float activeHdr = 1f;
        bool activeLightEnabled = true;
        float activeLightIntensity = 16f;
        float activeLightRange = 7.5f;
        float activeLightDuration = 0.45f;

        float elapsed;
        bool isPlaying;

        public bool IsPlaying => isPlaying;
        public float Elapsed => elapsed;

        void Awake()
        {
            CacheComponents();
            SyncFromSerializedFields();
            ApplyVisualState(0.35f);
        }

        void OnValidate()
        {
            CacheComponents(force: true);
            SyncFromSerializedFields();
            if (!Application.isPlaying) ApplyVisualState(0.45f);
        }

        void CacheComponents(bool force = false)
        {
            if (componentsCached && !force) return;
            componentsCached = true;
            if (!scaleCaptured)
            {
                authoredLocalScale = transform.localScale;
                if (authoredLocalScale.sqrMagnitude < 0.0001f) authoredLocalScale = Vector3.one;
                scaleCaptured = true;
            }
            vfxGraphs = GetComponentsInChildren<VisualEffect>(true);
            particleSystems = GetComponentsInChildren<ParticleSystem>(true);
            if (particleSystems != null)
            {
                baseEmissionRates = new float[particleSystems.Length];
                for (int i = 0; i < particleSystems.Length; i++)
                {
                    var ps = particleSystems[i];
                    baseEmissionRates[i] = ps ? ps.emission.rateOverTimeMultiplier : 1f;
                }
            }
            meshRenderers = GetComponentsInChildren<MeshRenderer>(true);
            trailRenderers = GetComponentsInChildren<TrailRenderer>(true);
            attachedLight = GetComponentInChildren<Light>(true);
            if (propBlock == null) propBlock = new MaterialPropertyBlock();
        }

        void SyncFromSerializedFields()
        {
            activeScale = Mathf.Max(0.05f, effectScale);
            activeSpeed = Mathf.Max(0.1f, playbackSpeed);
            chargeSpeedMul = 1f;
            activeSqueezeBoost = 0f;
            activeOverrideColors = false;
            activePrimary = primaryColor;
            activeSecondary = secondaryColor;
            activeHdr = Mathf.Max(0.1f, hdrIntensity);
            activeLightEnabled = enablePointLight;
            activeLightIntensity = lightIntensity;
            activeLightRange = lightRange;
            activeLightDuration = Mathf.Max(0.05f, lightDuration);
        }

        public void ApplyOverrides(EchoVfxOverrides? overrides)
        {
            SetOverridesInternal(overrides);
            ApplyVisualState(isPlaying ? Mathf.Clamp01(elapsed / Mathf.Max(0.05f, meshSweepDuration / activeSpeed)) : 0.45f);
        }

        void SetOverridesInternal(EchoVfxOverrides? overrides)
        {
            CacheComponents();
            SyncFromSerializedFields();
            if (overrides.HasValue)
            {
                var o = overrides.Value;
                activeOverrideColors = o.overrideColors;
                if (o.overrideColors)
                {
                    activePrimary = o.primaryColor;
                    activeSecondary = o.secondaryColor;
                }
                if (o.hdrIntensity > 0f) activeHdr = o.hdrIntensity;
                if (o.scale > 0f) activeScale = o.scale;
                if (o.speed > 0f) activeSpeed = o.speed;
                if (o.overrideLight)
                {
                    activeLightEnabled = o.lightIntensity > 0.01f;
                    activeLightIntensity = o.lightIntensity;
                    if (o.lightRange > 0f) activeLightRange = o.lightRange;
                    if (o.lightDuration > 0f) activeLightDuration = o.lightDuration;
                }
            }
        }

        public void Play(EchoVfxOverrides? overrides = null)
        {
            SetOverridesInternal(overrides);
            elapsed = 0f;
            isPlaying = true;
            ApplyVisualState(0f);

            if (vfxGraphs != null)
            {
                for (int i = 0; i < vfxGraphs.Length; i++)
                {
                    var vfx = vfxGraphs[i];
                    if (!vfx) continue;
                    vfx.playRate = activeSpeed;
                    vfx.Play();
                }
            }

            if (particleSystems != null)
            {
                for (int i = 0; i < particleSystems.Length; i++)
                {
                    var ps = particleSystems[i];
                    if (!ps) continue;
                    var main = ps.main;
                    main.simulationSpeed = activeSpeed;
                    if (main.loop && baseEmissionRates != null && i < baseEmissionRates.Length)
                    {
                        var em = ps.emission;
                        em.rateOverTimeMultiplier = baseEmissionRates[i];
                    }
                    ps.Clear(true);
                    ps.Play(true);
                }
            }

            if (trailRenderers != null)
            {
                for (int i = 0; i < trailRenderers.Length; i++)
                    if (trailRenderers[i]) trailRenderers[i].Clear();
            }

            UpdateLight(0f);
        }

        public void StopAll()
        {
            isPlaying = false;
            if (vfxGraphs != null)
            {
                for (int i = 0; i < vfxGraphs.Length; i++)
                    if (vfxGraphs[i]) vfxGraphs[i].Stop();
            }
            if (particleSystems != null)
            {
                for (int i = 0; i < particleSystems.Length; i++)
                    if (particleSystems[i]) particleSystems[i].Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            }
            if (trailRenderers != null)
            {
                for (int i = 0; i < trailRenderers.Length; i++)
                    if (trailRenderers[i]) trailRenderers[i].Clear();
            }
            if (attachedLight) attachedLight.enabled = false;
        }

        /// <summary>Updates ethereal charge convergence intensity, spin speed, scale, and compressed core brightness while holding/squeezing.</summary>
        public void SetChargeProgress(float amount01, float squeeze01)
        {
            CacheComponents();
            float a = Mathf.Clamp01(amount01);
            float sq = Mathf.Clamp01(squeeze01);
            float scaleMul = Mathf.Lerp(0.72f, 1.28f, a) * (1f - 0.18f * sq);
            transform.localScale = authoredLocalScale * (activeScale * scaleMul);

            chargeSpeedMul = Mathf.Lerp(0.95f, 1.55f, a) + 1.35f * sq;
            float rateMul = Mathf.Lerp(0.65f, 1.85f, a) * (1f + 0.65f * sq);
            float effSpeed = activeSpeed * chargeSpeedMul;

            if (particleSystems != null)
            {
                for (int i = 0; i < particleSystems.Length; i++)
                {
                    var ps = particleSystems[i];
                    if (!ps) continue;
                    var main = ps.main;
                    main.simulationSpeed = effSpeed;
                    if (main.loop && baseEmissionRates != null && i < baseEmissionRates.Length)
                    {
                        var em = ps.emission;
                        em.rateOverTimeMultiplier = baseEmissionRates[i] * rateMul;
                    }
                }
            }

            if (Mathf.Abs(sq - activeSqueezeBoost) > 0.02f)
            {
                activeSqueezeBoost = sq;
                PushChargeCoreBoost(effSpeed);
            }
        }

        void PushChargeCoreBoost(float effSpeed)
        {
            Color hotSqueeze = new Color(2.35f, 2.30f, 2.20f, 1f);
            if (meshRenderers != null)
            {
                for (int i = 0; i < meshRenderers.Length; i++)
                {
                    var mr = meshRenderers[i];
                    if (!mr || !mr.sharedMaterial || !mr.sharedMaterial.shader) continue;
                    string sName = mr.sharedMaterial.shader.name;
                    if (sName != "Echo/Vfx/ErosionAdd" && sName != "Echo/Vfx/Erosion") continue;
                    mr.GetPropertyBlock(propBlock);
                    propBlock.SetFloat(MatSpeedId, effSpeed);
                    if (activeOverrideColors) PushErosionRamp(propBlock, activeSqueezeBoost);
                    else if (mr.sharedMaterial.HasProperty(MatCoreColorId))
                    {
                        Color baseCore = mr.sharedMaterial.GetColor(MatCoreColorId);
                        propBlock.SetColor(MatCoreColorId, Color.Lerp(baseCore, hotSqueeze, activeSqueezeBoost * 0.45f));
                    }
                    mr.SetPropertyBlock(propBlock);
                }
            }

            if (particleSystems != null)
            {
                for (int i = 0; i < particleSystems.Length; i++)
                {
                    var ps = particleSystems[i];
                    if (!ps) continue;
                    var pr = ps.GetComponent<ParticleSystemRenderer>();
                    if (!pr || !pr.sharedMaterial || !pr.sharedMaterial.shader) continue;
                    string pShader = pr.sharedMaterial.shader.name;
                    if (pShader != "Echo/Vfx/ErosionAdd" && pShader != "Echo/Vfx/Erosion") continue;
                    pr.GetPropertyBlock(propBlock);
                    if (activeOverrideColors) PushErosionRamp(propBlock, activeSqueezeBoost);
                    else if (pr.sharedMaterial.HasProperty(MatCoreColorId))
                    {
                        Color baseCore = pr.sharedMaterial.GetColor(MatCoreColorId);
                        propBlock.SetColor(MatCoreColorId, Color.Lerp(baseCore, hotSqueeze, activeSqueezeBoost * 0.45f));
                    }
                    pr.SetPropertyBlock(propBlock);
                }
            }
        }

        void Update()
        {
            if (!isPlaying) return;

            float effSpeed = activeSpeed * chargeSpeedMul;
            elapsed += Time.deltaTime * effSpeed;
            if (spinTarget) spinTarget.Rotate(spinEulerPerSec * (Time.deltaTime * effSpeed), Space.Self);
            float meshNorm = persistentLoop ? 0.5f : Mathf.Clamp01(elapsed / Mathf.Max(0.04f, meshSweepDuration));
            ApplyMeshProgressAndVisibility(meshNorm);
            UpdateLight(persistentLoop ? 0.15f : elapsed);

            if (!persistentLoop && elapsed >= duration)
            {
                if (loopInPreview && !Application.isPlaying)
                {
                    Play();
                    return;
                }
                isPlaying = false;
                if (trailRenderers != null)
            {
                for (int i = 0; i < trailRenderers.Length; i++)
                    if (trailRenderers[i]) trailRenderers[i].Clear();
            }
            if (attachedLight) attachedLight.enabled = false;
                if (vfxGraphs != null)
                {
                    for (int i = 0; i < vfxGraphs.Length; i++)
                        if (vfxGraphs[i]) vfxGraphs[i].Stop();
                }
                if (particleSystems != null)
                {
                    for (int i = 0; i < particleSystems.Length; i++)
                        if (particleSystems[i]) particleSystems[i].Stop(true, ParticleSystemStopBehavior.StopEmitting);
                }
            }
        }

        void ApplyVisualState(float meshProgress)
        {
            transform.localScale = authoredLocalScale * activeScale;

            if (vfxGraphs != null)
            {
                for (int i = 0; i < vfxGraphs.Length; i++)
                {
                    var vfx = vfxGraphs[i];
                    if (!vfx) continue;
                    if (vfx.HasVector4(PrimaryColorId)) vfx.SetVector4(PrimaryColorId, activePrimary);
                    if (vfx.HasVector4(SecondaryColorId)) vfx.SetVector4(SecondaryColorId, activeSecondary);
                    if (vfx.HasFloat(IntensityId)) vfx.SetFloat(IntensityId, activeHdr);
                    if (vfx.HasFloat(ScaleId)) vfx.SetFloat(ScaleId, activeScale);
                    if (vfx.HasFloat(SpeedId)) vfx.SetFloat(SpeedId, activeSpeed);
                }
            }

            if (meshRenderers != null)
            {
                for (int i = 0; i < meshRenderers.Length; i++)
                {
                    var mr = meshRenderers[i];
                    if (!mr) continue;
                    string shaderName = mr.sharedMaterial && mr.sharedMaterial.shader ? mr.sharedMaterial.shader.name : string.Empty;
                    if (shaderName == "Echo/Vfx/ShockDistort")
                    {
                        mr.SetPropertyBlock(null);
                        mr.GetPropertyBlock(propBlock);
                        propBlock.SetFloat(MatSpeedId, activeSpeed);
                        propBlock.SetFloat(MatProgressId, meshProgress);
                        mr.SetPropertyBlock(propBlock);
                    }
                    else if (shaderName == "Echo/Vfx/Erosion" || shaderName == "Echo/Vfx/ErosionAdd" || shaderName == "Echo/Vfx/SlashArc")
                    {
                        mr.SetPropertyBlock(null);
                        mr.GetPropertyBlock(propBlock);
                        propBlock.SetFloat(MatSpeedId, activeSpeed);
                        propBlock.SetFloat(MatProgressId, meshProgress);
                        if (activeOverrideColors) PushErosionRamp(propBlock);
                        mr.SetPropertyBlock(propBlock);
                    }
                    else
                    {
                        mr.GetPropertyBlock(propBlock);
                        propBlock.SetColor(MatBaseColorId, activePrimary);
                        propBlock.SetColor(MatColorId, activePrimary);
                        propBlock.SetColor(MatSecondaryColorId, activeSecondary);
                        propBlock.SetColor(MatEmissionColorId, activePrimary);
                        propBlock.SetFloat(MatIntensityId, activeHdr);
                        propBlock.SetFloat(MatSpeedId, activeSpeed);
                        propBlock.SetFloat(MatProgressId, meshProgress);
                        mr.SetPropertyBlock(propBlock);
                    }
                }
            }

            if (particleSystems != null)
            {
                for (int i = 0; i < particleSystems.Length; i++)
                {
                    var ps = particleSystems[i];
                    if (!ps) continue;
                    var pr = ps.GetComponent<ParticleSystemRenderer>();
                    if (!pr || !pr.sharedMaterial || !pr.sharedMaterial.shader) continue;
                    string pShader = pr.sharedMaterial.shader.name;
                    if (pShader == "Echo/Vfx/Erosion" || pShader == "Echo/Vfx/ErosionAdd" || pShader == "Echo/Vfx/SlashArc")
                    {
                        pr.SetPropertyBlock(null);
                        if (activeOverrideColors)
                        {
                            pr.GetPropertyBlock(propBlock);
                            PushErosionRamp(propBlock);
                            pr.SetPropertyBlock(propBlock);
                        }
                    }
                }
            }

            if (trailRenderers != null)
            {
                var cStart = new Color(Mathf.Clamp01(activePrimary.r), Mathf.Clamp01(activePrimary.g), Mathf.Clamp01(activePrimary.b), 0.92f);
                var cEnd = new Color(Mathf.Clamp01(activeSecondary.r), Mathf.Clamp01(activeSecondary.g), Mathf.Clamp01(activeSecondary.b), 0f);
                for (int i = 0; i < trailRenderers.Length; i++)
                {
                    var tr = trailRenderers[i];
                    if (!tr) continue;
                    string tShader = tr.sharedMaterial && tr.sharedMaterial.shader ? tr.sharedMaterial.shader.name : string.Empty;
                    if (tShader == "Echo/Vfx/Erosion" || tShader == "Echo/Vfx/ErosionAdd")
                    {
                        tr.SetPropertyBlock(null);
                        if (activeOverrideColors)
                        {
                            tr.startColor = cStart;
                            tr.endColor = cEnd;
                            tr.GetPropertyBlock(propBlock);
                            PushErosionRamp(propBlock);
                            tr.SetPropertyBlock(propBlock);
                        }
                        continue;
                    }
                    tr.startColor = cStart;
                    tr.endColor = cEnd;
                    tr.GetPropertyBlock(propBlock);
                    propBlock.SetColor(MatBaseColorId, activePrimary);
                    propBlock.SetColor(MatSecondaryColorId, activeSecondary);
                    propBlock.SetFloat(MatIntensityId, activeHdr);
                    tr.SetPropertyBlock(propBlock);
                }
            }
        }

        void PushErosionRamp(MaterialPropertyBlock block, float squeezeBoost = 0f)
        {
            Color mid = new Color(
                Mathf.Clamp(activePrimary.r, 0f, 1.35f),
                Mathf.Clamp(activePrimary.g, 0f, 1.35f),
                Mathf.Clamp(activePrimary.b, 0f, 1.35f), 1f);
            Color core = Color.Lerp(mid, new Color(1.55f, 1.55f, 1.55f, 1f), 0.58f);
            if (squeezeBoost > 0.01f)
                core = Color.Lerp(core, new Color(2.35f, 2.30f, 2.20f, 1f), squeezeBoost * 0.45f);
            Color rim = new Color(activeSecondary.r * 0.34f, activeSecondary.g * 0.34f, activeSecondary.b * 0.34f, 1f);
            block.SetColor(MatCoreColorId, core);
            block.SetColor(MatMidColorId, mid);
            block.SetColor(MatRimColorId, rim);
        }

        void ApplyMeshProgressAndVisibility(float meshNorm)
        {
            if (expandingRing)
            {
                float ease = 1f - Mathf.Pow(1f - meshNorm, 3f);
                expandingRing.localScale = Vector3.one * Mathf.Lerp(ringStartScale, ringEndScale, ease);
            }
            if (meshRenderers == null) return;
            bool visible = meshNorm < 0.999f;
            for (int i = 0; i < meshRenderers.Length; i++)
            {
                var mr = meshRenderers[i];
                if (!mr) continue;
                mr.enabled = visible;
                if (!visible) continue;
                mr.GetPropertyBlock(propBlock);
                propBlock.SetFloat(MatProgressId, meshNorm);
                mr.SetPropertyBlock(propBlock);
            }
        }

        void UpdateLight(float timeSeconds)
        {
            if (!attachedLight) return;
            bool allowed = activeLightEnabled && EchoLightFlash.Enabled && timeSeconds < activeLightDuration;
            attachedLight.enabled = allowed;
            if (!allowed) return;
            float k = Mathf.Clamp01(timeSeconds / activeLightDuration);
            float curveVal = lightCurve != null && lightCurve.length > 0 ? lightCurve.Evaluate(k) : (1f - k);
            attachedLight.color = new Color(
                Mathf.Clamp01(activePrimary.r),
                Mathf.Clamp01(activePrimary.g),
                Mathf.Clamp01(activePrimary.b),
                1f);
            attachedLight.range = activeLightRange * activeScale;
            attachedLight.intensity = Mathf.Max(0f, activeLightIntensity * curveVal);
        }
    }
}
