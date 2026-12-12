using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace EchoDemo
{
    /// <summary>
    /// Synthesizes a combined directional sun cookie for GridRoom scenes:
    /// static perimeter canopy framing (<see cref="canopyMask"/>) multiplied by drifting cool-azure cumulus cloud shadows.
    /// Runs in both Edit Mode (fixed at <see cref="editModeTime"/>) and Play Mode (smooth drift).
    /// </summary>
    [ExecuteAlways]
    public sealed class EchoRoomCloudCookie : MonoBehaviour
    {
        public Texture2D canopyMask;
        [Range(0f, 1f)] public float canopyWeight = 0.48f;
        [Range(0f, 1f)] public float cloudStrength = 0.88f;
        [Range(0f, 1f)] public float cloudCoverage = 0.52f;
        public float cloudTiling = 2.2f;
        public float driftSpeed = 1.0f;
        public float editModeTime = 8.0f;
        public Vector2 cookieWorldSize = new Vector2(62f, 50f);
        public static float OverrideTime = -1f;

        RenderTexture rt;
        Material mat;
        Light sun;
        UniversalAdditionalLightData sunData;

        void OnEnable()
        {
            ForceRender();
        }

        void Update()
        {
            if (!sun) sun = GetComponent<Light>();
            if (!sun) return;

            if (Application.isPlaying || OverrideTime >= 0f || !rt || !rt.IsCreated() || sun.cookie != rt)
            {
                ForceRender();
            }
        }

        public void ForceRender(float? timeOverride = null)
        {
            if (!sun) sun = GetComponent<Light>();
            if (!sun) return;

            var sh = Shader.Find("Hidden/Echo/CloudCookie");
            if (!sh) return;

            if (!rt || !rt.IsCreated())
            {
                if (rt)
                {
                    rt.Release();
                    DestroyImmediate(rt);
                }
                rt = new RenderTexture(256, 256, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear)
                {
                    name = "EchoRoomCloudCookieRT",
                    wrapMode = TextureWrapMode.Repeat,
                    filterMode = FilterMode.Bilinear,
                    useMipMap = false,
                    autoGenerateMips = false,
                    hideFlags = HideFlags.DontSave
                };
                rt.Create();
            }

            if (!mat || mat.shader != sh)
            {
                if (mat) DestroyImmediate(mat);
                mat = new Material(sh)
                {
                    name = "EchoRoomCloudCookieMat",
                    hideFlags = HideFlags.DontSave
                };
            }

            float t = timeOverride.HasValue
                ? timeOverride.Value
                : (OverrideTime >= 0f ? OverrideTime : (Application.isPlaying ? editModeTime + Time.time * driftSpeed : editModeTime));

            mat.SetTexture("_CanopyMask", canopyMask ? canopyMask : Texture2D.whiteTexture);
            mat.SetFloat("_CanopyWeight", canopyMask ? Mathf.Clamp01(canopyWeight) : 0f);
            mat.SetColor("_CanopyTint", new Color(0.34f, 0.48f, 0.62f, 1f));
            mat.SetFloat("_TimeSec", t);
            mat.SetFloat("_Strength", Mathf.Clamp01(cloudStrength));
            mat.SetFloat("_Coverage", Mathf.Clamp01(cloudCoverage));
            mat.SetFloat("_CloudTiling", Mathf.Max(0.5f, cloudTiling));

            Graphics.Blit(null, rt, mat);

            if (!sunData) sunData = GetComponent<UniversalAdditionalLightData>() ?? gameObject.AddComponent<UniversalAdditionalLightData>();
            sun.cookie = rt;
            sunData.lightCookieSize = cookieWorldSize;
        }

        void Cleanup()
        {
            if (sun && sun.cookie == rt)
                sun.cookie = canopyMask;
            if (rt)
            {
                rt.Release();
                DestroyImmediate(rt);
                rt = null;
            }
            if (mat)
            {
                DestroyImmediate(mat);
                mat = null;
            }
        }

        void OnDisable() => Cleanup();
        void OnDestroy() => Cleanup();
    }
}
