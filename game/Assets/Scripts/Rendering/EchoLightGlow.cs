using UnityEngine;
using UnityEngine.Rendering;

namespace EchoDemo
{
    /// <summary>
    /// Universal AE Deep Glow / Optical Glow volumetric air-scatter halo for any Point or Spot Light.
    /// Automatically syncs color, intensity, and radius from the attached Light (including Day/Night transitions),
    /// uses a single shared material + MaterialPropertyBlock for batching, and supports optional fire/lantern flicker.
    /// </summary>
    [ExecuteAlways]
    [RequireComponent(typeof(Light))]
    public sealed class EchoLightGlow : MonoBehaviour
    {
        public const string SharedMaterialResourcePath = "Lighting/EchoLightGlowShared";
        private const string HaloChildName = "[EchoLightGlow_Halo]";

        private static readonly int CoreColorId = Shader.PropertyToID("_CoreColor");
        private static readonly int OuterColorId = Shader.PropertyToID("_OuterColor");
        private static readonly int CoreFalloffId = Shader.PropertyToID("_CoreFalloff");
        private static readonly int OuterFalloffId = Shader.PropertyToID("_OuterFalloff");
        private static readonly int SoftDepthId = Shader.PropertyToID("_SoftDepth");
        private static readonly int IntensityId = Shader.PropertyToID("_Intensity");

        [Header("Glow Look (AE Deep Glow Dual-Lobe)")]
        [Tooltip("Multiplier mapping Light.intensity to volumetric halo intensity.")]
        public float intensityScale = 0.068f;
        [Tooltip("Maximum clamped halo intensity so high-intensity lights stay silky without blowing out.")]
        public float maxHaloIntensity = 0.78f;
        [Tooltip("Minimum Light.intensity below which glow fades completely to zero.")]
        public float minLightThreshold = 0.6f;
        [Tooltip("Halo billboard diameter as a fraction of Light.range.")]
        public float rangeToDiameter = 0.48f;
        public float minDiameter = 1.6f;
        public float maxDiameter = 4.6f;
        public Vector3 localOffset = Vector3.zero;
        public float coreFalloff = 14.0f;
        public float outerFalloff = 3.2f;
        public float softDepth = 0.90f;

        [Header("Optional Organic Flicker (Campfire / Torch / Lantern)")]
        public bool enableFlicker = false;
        [Range(0f, 0.30f)] public float flickerAmplitude = 0.10f;
        public float flickerSpeed = 6.2f;

        private Light m_Light;
        private MeshRenderer m_HaloRenderer;
        private Transform m_HaloTransform;
        private MaterialPropertyBlock m_Mpb;
        private float m_Seed;
        private static Material s_SharedMat;
        private static Mesh s_QuadMesh;

        private void OnEnable()
        {
            m_Light = GetComponent<Light>();
            m_Seed = (transform.position.x * 3.17f + transform.position.z * 7.41f) % 100f;
            EnsureHaloObject();
            ApplyGlow(1.0f);
        }

        private void OnDisable()
        {
            if (m_HaloRenderer) m_HaloRenderer.enabled = false;
        }

        private void LateUpdate()
        {
            if (!m_Light) m_Light = GetComponent<Light>();
            if (!m_Light || m_Light.type == LightType.Directional) return;
            EnsureHaloObject();

            float flickerMult = 1.0f;
            if (enableFlicker && Application.isPlaying)
            {
                float t = Time.time * flickerSpeed + m_Seed;
                float wave = Mathf.Sin(t) * 0.55f + Mathf.Sin(t * 2.31f + 1.4f) * 0.30f + Mathf.Sin(t * 4.17f + 2.9f) * 0.15f;
                flickerMult = 1.0f + wave * flickerAmplitude;
            }
            ApplyGlow(flickerMult);
        }

        public void ApplyGlowNow()
        {
            if (!m_Light) m_Light = GetComponent<Light>();
            EnsureHaloObject();
            ApplyGlow(1.0f);
        }

        private void ApplyGlow(float flickerMult)
        {
            if (!m_Light || !m_HaloRenderer || !m_HaloTransform) return;

            bool visible = isActiveAndEnabled && m_Light.enabled && m_Light.gameObject.activeInHierarchy && m_Light.intensity > minLightThreshold * 0.5f;
            m_HaloRenderer.enabled = visible;
            if (!visible) return;

            float diameter = Mathf.Clamp(m_Light.range * rangeToDiameter, minDiameter, maxDiameter) * (0.96f + 0.04f * flickerMult);
            m_HaloTransform.localPosition = localOffset;
            m_HaloTransform.localScale = new Vector3(diameter, diameter, 1f);

            float ramp = Mathf.SmoothStep(minLightThreshold * 0.5f, minLightThreshold * 2.2f, m_Light.intensity);
            float haloInt = Mathf.Min(maxHaloIntensity, m_Light.intensity * intensityScale * ramp) * flickerMult;

            // Derive rich dual-lobe AE Deep Glow colors preserving perceptual warm-gold hue (avoid .linear red-crush)
            Color c = m_Light.color;
            Color coreCol = new Color(c.r * 1.45f, c.g * 1.25f, c.b * 0.85f, 1f);
            Color outerCol = new Color(c.r * 0.40f, c.g * 0.28f, c.b * 0.12f, 1f);

            if (m_Mpb == null) m_Mpb = new MaterialPropertyBlock();
            m_HaloRenderer.GetPropertyBlock(m_Mpb);
            m_Mpb.SetColor(CoreColorId, coreCol);
            m_Mpb.SetColor(OuterColorId, outerCol);
            m_Mpb.SetFloat(CoreFalloffId, coreFalloff);
            m_Mpb.SetFloat(OuterFalloffId, outerFalloff);
            m_Mpb.SetFloat(SoftDepthId, softDepth);
            m_Mpb.SetFloat(IntensityId, haloInt);
            m_HaloRenderer.SetPropertyBlock(m_Mpb);
        }

        private void EnsureHaloObject()
        {
            if (!m_HaloTransform)
                m_HaloTransform = transform.Find(HaloChildName);

            if (!m_HaloTransform)
            {
                var go = new GameObject(HaloChildName);
                go.hideFlags = HideFlags.DontSave;
                go.transform.SetParent(transform, false);
                var mf = go.AddComponent<MeshFilter>();
                mf.sharedMesh = GetQuadMesh();
                m_HaloRenderer = go.AddComponent<MeshRenderer>();
                m_HaloRenderer.shadowCastingMode = ShadowCastingMode.Off;
                m_HaloRenderer.receiveShadows = false;
                m_HaloTransform = go.transform;
            }
            else if (!m_HaloRenderer)
            {
                m_HaloRenderer = m_HaloTransform.GetComponent<MeshRenderer>();
            }

            if (m_HaloRenderer && !m_HaloRenderer.sharedMaterial)
                m_HaloRenderer.sharedMaterial = GetSharedMaterial();
        }

        public static Material GetSharedMaterial()
        {
            if (s_SharedMat) return s_SharedMat;
            s_SharedMat = Resources.Load<Material>(SharedMaterialResourcePath);
            if (!s_SharedMat)
            {
                Shader sh = Shader.Find("Echo/FireGlowHalo");
                if (sh)
                {
                    s_SharedMat = new Material(sh) { name = "EchoLightGlowShared_Runtime", renderQueue = 3008 };
                    s_SharedMat.hideFlags = HideFlags.DontSave;
                }
            }
            return s_SharedMat;
        }

        private static Mesh GetQuadMesh()
        {
            if (s_QuadMesh) return s_QuadMesh;
            var tmp = GameObject.CreatePrimitive(PrimitiveType.Quad);
            s_QuadMesh = tmp.GetComponent<MeshFilter>().sharedMesh;
            if (Application.isPlaying) Destroy(tmp);
            else DestroyImmediate(tmp);
            return s_QuadMesh;
        }

        /// <summary>
        /// Guarantees every active Point/Spot Light in the loaded scene has EchoLightGlow attached.
        /// </summary>
        public static int EnsureOnAllLocalLightsInScene()
        {
            int added = 0;
            foreach (var l in FindObjectsByType<Light>(FindObjectsSortMode.None))
            {
                if (!l || l.type == LightType.Directional || !l.gameObject.activeInHierarchy) continue;
                var glow = l.GetComponent<EchoLightGlow>();
                if (!glow)
                {
                    glow = l.gameObject.AddComponent<EchoLightGlow>();
                    if (l.name.IndexOf("campfire", System.StringComparison.OrdinalIgnoreCase) >= 0 ||
                        l.name.IndexOf("fire", System.StringComparison.OrdinalIgnoreCase) >= 0 ||
                        l.name.IndexOf("torch", System.StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        glow.enableFlicker = true;
                        glow.flickerAmplitude = 0.12f;
                    }
                    added++;
                }
                glow.ApplyGlowNow();
            }
            return added;
        }
    }
}
