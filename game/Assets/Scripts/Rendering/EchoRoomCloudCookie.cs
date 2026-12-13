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
        public Texture2D lightingField;
        public Texture2D groundMist;
        static readonly int Mist = Shader.PropertyToID("_EchoGroundMist");
        public Vector2 fieldWorldSize;
        [Range(0f, 1f)] public float fieldStrength = 1f;
        static readonly int Field = Shader.PropertyToID("_EchoLightingField");
        static readonly int FieldMap = Shader.PropertyToID("_EchoFieldMap");
        static readonly int FieldGain = Shader.PropertyToID("_EchoFieldGain");
        static EchoRoomCloudCookie owner;
        [Range(0f, 1f)] public float canopyWeight = 0.48f;
        [Range(0f, 1f)] public float cloudStrength = 0.88f;
        [Range(0f, 1f)] public float cloudCoverage = 0.52f;
        public float cloudTiling = 2.2f;
        public float driftSpeed = 1.0f;
        public float editModeTime = 8.0f;
        public Vector2 cookieWorldSize = new Vector2(62f, 50f);
        public static float OverrideTime = -1f;

        public static float WindTime => owner ? owner.windTime : (Application.isPlaying ? Time.time : 0f);
        float windTime;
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
                rt = new RenderTexture(256, 256, 0, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear)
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

            // Convert cookie UV to the ground intersection of each sun ray. The field
            // stays anchored to the grid while the directional light rotates.
            if (!sunData) sunData = GetComponent<UniversalAdditionalLightData>() ?? gameObject.AddComponent<UniversalAdditionalLightData>();
            var ray = transform.forward;
            bool valid = lightingField && fieldWorldSize.x > 0 && fieldWorldSize.y > 0 && ray.y < -.05f;
            float daylight = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(3.35f, 6.7f, sun.intensity));
            float gain = valid ? daylight * fieldStrength : 0;
            var map = valid ? new Vector4(1f/fieldWorldSize.x, 1f/fieldWorldSize.y, .5f, 0f) : Vector4.zero;
            var origin = transform.position + transform.right * sunData.lightCookieOffset.x + transform.up * sunData.lightCookieOffset.y;
            Vector3 Ground(Vector3 v) => v - ray * (v.y / Mathf.Min(-.05f, ray.y));
            var right = Ground(transform.right * cookieWorldSize.x);
            var up = Ground(transform.up * cookieWorldSize.y);
            var center = Ground(origin);
            mat.SetVector("_FieldX", new Vector4(right.x, up.x, center.x, 0));
            mat.SetVector("_FieldZ", new Vector4(right.z, up.z, center.z, 0));
            mat.SetTexture(Field, lightingField);
            mat.SetVector(FieldMap, map);
            mat.SetFloat(FieldGain, gain);
            owner = this;
            windTime = t;
            EchoWind.Publish(t);
            Shader.SetGlobalTexture(Field, lightingField);
            Shader.SetGlobalTexture(Mist, valid && groundMist ? groundMist : Texture2D.blackTexture);
            Shader.SetGlobalVector(FieldMap, map);
            Shader.SetGlobalFloat(FieldGain, gain);
            Graphics.Blit(null, rt, mat);
            sun.cookie = rt;
            sunData.lightCookieSize = cookieWorldSize;
        }

        void Cleanup()
        {
            if (owner == this)
            {
                owner = null;
                EchoWind.Clear();
                Shader.SetGlobalFloat(FieldGain, 0f);
                Shader.SetGlobalTexture(Field, null);
                Shader.SetGlobalTexture(Mist, Texture2D.blackTexture);
            }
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
