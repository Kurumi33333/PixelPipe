using UnityEngine;

namespace EchoDemo
{
    /// <summary>§602 a real point light that rides with a spell for its whole life (charge in the hand, the shot in flight), so the
    /// ground, walls and characters around it are lit in the element's colour (the HD-2D way: every spell carries a light).
    /// It follows its target; when the target is gone it fades out and removes itself. Set Intensity/Range each frame to animate.</summary>
    public sealed class EchoFxLight : MonoBehaviour
    {
        public Transform Target; public Vector3 Offset; public float Intensity, Range, Flicker, Fade = 0.25f;
        Light li; float fading = -1f, seed;

        public static EchoFxLight Follow(Transform target, Color color, float intensity, float range, float flicker = 0.06f, float fade = 0.25f)
        {
            if (!EchoLightFlash.Enabled || !target) return null;
            var go = new GameObject("FxLight"); go.transform.position = target.position;
            var l = go.AddComponent<EchoFxLight>(); l.li = go.AddComponent<Light>();
            l.li.type = LightType.Point; l.li.shadows = LightShadows.None; l.li.color = color; l.li.renderMode = LightRenderMode.ForcePixel;
            l.Target = target; l.Intensity = intensity; l.Range = range; l.Flicker = flicker; l.Fade = fade; l.seed = Random.value * 50f;
            l.Apply(1f); return l;
        }

        /// <summary>Stop following now and fade out from here.</summary>
        public void Release() { Target = null; }

        void Apply(float k)
        {
            float f = 1f + Flicker * (Mathf.PerlinNoise(seed, Time.time * 9f) - 0.5f) * 2f;
            li.intensity = Intensity * k * f; li.range = Range;
        }

        void LateUpdate()
        {
            if (Target) { transform.position = Target.position + Offset; Apply(1f); return; }
            if (fading < 0f) fading = 0f;
            fading += Time.deltaTime; float k = 1f - fading / Mathf.Max(0.01f, Fade);
            if (k <= 0f) { Destroy(gameObject); return; }
            Apply(k * k);
        }
    }
}
