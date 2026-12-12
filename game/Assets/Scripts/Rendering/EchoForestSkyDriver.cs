using UnityEngine;

namespace EchoDemo
{
    /// <summary>
    /// Drives the procedural Forest Skybox (_TodBlend) from EchoTimeOfDay (or manual override)
    /// in both Edit Mode and Play Mode, keeping ambient IBL synced.
    /// </summary>
    [ExecuteAlways]
    public sealed class EchoForestSkyDriver : MonoBehaviour
    {
        static readonly int TodBlendId = Shader.PropertyToID("_TodBlend");

        public Material skyMaterial;
        [Range(0f, 1f)] public float manualTodBlend;
        public bool syncFromEchoTimeOfDay = true;

        float lastApplied = -1f;

        void OnEnable()
        {
            ApplyNow(force: true);
        }

        void Update()
        {
            ApplyNow(force: false);
        }

        public void ApplyNow(bool force)
        {
            Material mat = skyMaterial ? skyMaterial : RenderSettings.skybox;
            if (!mat || !mat.HasProperty(TodBlendId)) return;

            if (skyMaterial && RenderSettings.skybox != skyMaterial)
                RenderSettings.skybox = skyMaterial;

            float target = syncFromEchoTimeOfDay && EchoTimeOfDay.Instance
                ? EchoTimeOfDay.CurrentBlend
                : manualTodBlend;

            if (!force && Mathf.Abs(target - lastApplied) < 0.002f) return;
            lastApplied = target;
            mat.SetFloat(TodBlendId, target);
            DynamicGI.UpdateEnvironment();
        }
    }
}
