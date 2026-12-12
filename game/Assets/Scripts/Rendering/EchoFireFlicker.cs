using UnityEngine;

namespace EchoDemo
{
    /// <summary>
    /// Lightweight organic fire-flicker driver for campfire point lights and volumetric glow halos.
    /// Cooperates with <see cref="EchoDayNightController"/> by modulating intensity around its time-of-day baseline.
    /// </summary>
    public sealed class EchoFireFlicker : MonoBehaviour
    {
        public Light targetLight;
        public Renderer glowHaloRenderer;
        [Range(0f, 0.35f)] public float flickerAmplitude = 0.12f;
        public float flickerSpeed = 6.5f;
        public float dayHaloIntensity = 0.42f;
        public float nightHaloIntensity = 1.05f;

        private static readonly int IntensityId = Shader.PropertyToID("_Intensity");
        private MaterialPropertyBlock m_Mpb;
        private float m_Seed;

        private void Awake()
        {
            m_Seed = (transform.position.x * 3.17f + transform.position.z * 7.41f) % 100f;
            if (!targetLight) targetLight = GetComponentInChildren<Light>();
        }

        private void LateUpdate()
        {
            float t = Time.time * flickerSpeed + m_Seed;
            float wave = Mathf.Sin(t) * 0.55f + Mathf.Sin(t * 2.31f + 1.4f) * 0.30f + Mathf.Sin(t * 4.17f + 2.9f) * 0.15f;
            float mult = 1.0f + wave * flickerAmplitude;

            if (targetLight && Application.isPlaying)
                targetLight.intensity *= mult;

            if (glowHaloRenderer)
            {
                if (m_Mpb == null) m_Mpb = new MaterialPropertyBlock();
                float nightFactor = 0.5f;
                if (EchoDayNightController.Instance && EchoDayNightController.Instance.profile)
                {
                    var k = EchoDayNightController.Instance.profile.Evaluate(EchoDayNightController.Instance.timeOfDay);
                    nightFactor = Mathf.Clamp01(k.skyTodBlend);
                }
                float haloInt = Mathf.Lerp(dayHaloIntensity, nightHaloIntensity, nightFactor) * (1.0f + wave * 0.08f);
                glowHaloRenderer.GetPropertyBlock(m_Mpb);
                m_Mpb.SetFloat(IntensityId, haloInt);
                glowHaloRenderer.SetPropertyBlock(m_Mpb);
            }
        }
    }
}
