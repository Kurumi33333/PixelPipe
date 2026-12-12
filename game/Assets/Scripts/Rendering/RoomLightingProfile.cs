using UnityEngine;
using UnityEngine.Rendering;

namespace EchoDemo
{
    /// <summary>
    /// Single authoritative lighting &amp; atmosphere configuration for GridRoom scenes.
    /// Prevents legacy Valley scripts (EchoLook / EchoTimeOfDay) from overwriting room RenderSettings.
    /// </summary>
    [CreateAssetMenu(fileName = "RoomLightingProfile", menuName = "Echo/Lighting/Room Lighting Profile")]
    public sealed class RoomLightingProfile : ScriptableObject
    {
        [Header("Ambient Lighting")]
        public AmbientMode ambientMode = AmbientMode.Trilight;
        [Range(0f, 2f)] public float ambientIntensity = 0.22f;
        public Color ambientSkyColor = new Color(0.11f, 0.14f, 0.16f, 1f);
        public Color ambientEquatorColor = new Color(0.10f, 0.12f, 0.10f, 1f);
        public Color ambientGroundColor = new Color(0.06f, 0.06f, 0.05f, 1f);

        [Header("Fog")]
        public bool fog = true;
        public FogMode fogMode = FogMode.ExponentialSquared;
        public Color fogColor = new Color(0.05f, 0.06f, 0.05f, 1f);
        public float fogDensity = 0.0042f;

        [Header("Skybox & Reflection")]
        public Material skybox;
        [Range(0f, 2f)] public float reflectionIntensity = 1.0f;

        [Header("Post-Processing")]
        public VolumeProfile globalVolumeProfile;

        public void ApplyToScene(Volume targetVolume = null)
        {
            RenderSettings.ambientMode = ambientMode;
            RenderSettings.ambientIntensity = ambientIntensity;
            RenderSettings.ambientSkyColor = ambientSkyColor;
            RenderSettings.ambientEquatorColor = ambientEquatorColor;
            RenderSettings.ambientGroundColor = ambientGroundColor;

            RenderSettings.fog = fog;
            RenderSettings.fogMode = fogMode;
            RenderSettings.fogColor = fogColor;
            RenderSettings.fogDensity = fogDensity;

            if (skybox != null)
                RenderSettings.skybox = skybox;

            RenderSettings.reflectionIntensity = reflectionIntensity;

            if (targetVolume != null && globalVolumeProfile != null)
                targetVolume.sharedProfile = globalVolumeProfile;

            DynamicGI.UpdateEnvironment();
        }
    }
}
