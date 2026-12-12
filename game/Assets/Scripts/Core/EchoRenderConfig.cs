using UnityEngine;

namespace EchoDemo
{
    /// <summary>Authoritative ScriptableObject storing Day &amp; Dusk lighting, ambient, fog, EchoHaze, PostFX grading,
    /// Golden Diorama Camera, and Bokeh Depth-of-Field parameters shared identically between Edit Mode and Play Mode.</summary>
    [CreateAssetMenu(menuName = "Echo/Render Config", fileName = "EchoRenderConfig")]
    public class EchoRenderConfig : ScriptableObject
    {
        [Header("Day Lighting & Atmosphere (blend = 0)")]
        public Vector3 daySunEuler = new Vector3(36f, 146f, 0f);
        public Color daySunColor = new Color(1.0f, 0.93f, 0.80f, 1f);
        public float daySunIntensity = 2.55f;
        public float daySunShadowStrength = 0.76f;

        public Color dayAmbSky = new Color(0.44f, 0.50f, 0.64f, 1f);
        public Color dayAmbEquator = new Color(0.36f, 0.39f, 0.46f, 1f);
        public Color dayAmbGround = new Color(0.24f, 0.21f, 0.20f, 1f);
        public float dayAmbIntensity = 0.76f;

        public Color dayNearHaze = new Color(0.85f, 0.79f, 0.67f, 1f);
        public Color dayFarHaze = new Color(0.62f, 0.70f, 0.84f, 1f);
        public float dayScatter = 0.65f;
        public float dayFogDensity = 0.0028f;
        public float battleFogDensity = 0.0068f;
        public float dayHazeDensity = 0.0078f;
        public float battleHazeDensity = 0.014f;
        public float dayHazeNearStart = 20f;
        public float battleHazeNearStart = 13f;

        [Header("Day PostFX Cinema Grade")]
        public float dayPostExposure = 0.28f;
        public float dayContrast = 8f;
        public float saturation = -4f;
        public Color dayShadowTone = new Color(0.44f, 0.50f, 0.63f, 1f);
        public Color dayHighlightTone = new Color(1.0f, 0.93f, 0.80f, 1f);
        public float splitBalance = -2f;
        public float dayBloomIntensity = 0.35f;
        public float dayBloomThreshold = 1.55f;
        public float bloomScatter = 0.58f;
        public float bloomClamp = 8.0f;
        public float vignetteIntensity = 0.30f;
        public float vignetteSmoothness = 0.50f;

        [Header("Dusk / Warm Lantern Night (blend = 1)")]
        public Vector3 duskSunEuler = new Vector3(28f, 52f, 0f);
        public Color duskSunColor = new Color(0.50f, 0.64f, 0.94f, 1f);
        public float duskSunIntensity = 1.38f;
        public float duskSunShadowStrength = 0.68f;

        public Color duskAmbSky = new Color(0.28f, 0.38f, 0.62f, 1f);
        public Color duskAmbEquator = new Color(0.22f, 0.29f, 0.48f, 1f);
        public Color duskAmbGround = new Color(0.14f, 0.14f, 0.22f, 1f);
        public float duskAmbIntensity = 0.78f;

        public Color duskNearHaze = new Color(0.20f, 0.27f, 0.46f, 1f);
        public Color duskFarHaze = new Color(0.15f, 0.22f, 0.40f, 1f);
        public float duskScatter = 0.35f;

        public float duskPostExposure = 0.34f;
        public float duskContrast = 15f;
        public Color duskShadowTone = new Color(0.26f, 0.35f, 0.58f, 1f);
        public Color duskHighlightTone = new Color(1.0f, 0.84f, 0.58f, 1f);
        public float duskBloomIntensity = 1.05f;
        public float duskBloomThreshold = 1.00f;

        [Header("Golden Diorama Camera")]
        public float cameraPitch = 22f;
        public float cameraDistance = 29.5f;
        public float cameraShiftZ = 2.8f;
        public float cameraFov = 22f;
        public float cameraFarClip = 850f;

        [Header("Bokeh Depth of Field")]
        public float dofFocalLength = 215f;
        public float dofAperture = 2.6f;
        public float battleDofFocalLength = 135f;
        public float battleDofAperture = 8.0f;
        public int dofBladeCount = 7;
        public float dofBladeCurvature = 0.92f;

        static EchoRenderConfig fallbackInstance;

        public Vector3 ComputeCameraOffset()
        {
            float r = cameraPitch * Mathf.Deg2Rad;
            return new Vector3(0f, cameraDistance * Mathf.Sin(r), -cameraDistance * Mathf.Cos(r) + cameraShiftZ);
        }

        public static EchoRenderConfig Resolve(EchoRenderConfig explicitRef = null)
        {
            if (explicitRef) return explicitRef;
            var manifest = Object.FindFirstObjectByType<EchoValleySceneManifest>();
            if (manifest && manifest.renderConfig) return manifest.renderConfig;
            var res = Resources.Load<EchoRenderConfig>("EchoRenderConfig");
            if (res) return res;
#if UNITY_EDITOR
            var editorAsset = UnityEditor.AssetDatabase.LoadAssetAtPath<EchoRenderConfig>("Assets/Echo/Settings/EchoRenderConfig.asset");
            if (editorAsset) return editorAsset;
#endif
            if (!fallbackInstance)
            {
                fallbackInstance = CreateInstance<EchoRenderConfig>();
                fallbackInstance.name = "EchoRenderConfig (Default)";
                fallbackInstance.hideFlags = HideFlags.HideAndDontSave;
            }
            return fallbackInstance;
        }
    }
}
