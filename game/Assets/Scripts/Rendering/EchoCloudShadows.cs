using System.Collections;
using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace EchoDemo
{
    /// <summary>
    /// Dual-layer morphing GPU cloud shadow cookie projected through the URP directional sun light (§623).
    /// Modulates direct sunlight only across terrain, buildings, grass, foliage, water and sprites while
    /// preserving sky ambient, warm bounce light, street lamps and glowing windows inside passing clouds.
    /// </summary>
    public class EchoCloudShadows : MonoBehaviour
    {
        /// <summary>Optional deterministic test clock (>= 0 freezes clouds at that second for visual inspection).</summary>
        public static float TestTime = -1f;

        /// <summary>Ground footprint width of one seamless cloud tile (metres). Y scales by sin(sunPitch) to prevent oblique stretching.</summary>
        public static float CookieWorldSize = 96f;

        /// <summary>Max cloud shadow strength during bright daylight (0..1).</summary>
        public static float Strength = 0.55f;

        RenderTexture rt;
        Material mat;
        Light sun;
        UniversalAdditionalLightData sunData;
        bool ready;
        float phase;

        public static void Boot()
        {
            if (UnityEngine.SceneManagement.SceneManager.GetActiveScene().name == "FxLab") return;
            if (System.Array.IndexOf(System.Environment.GetCommandLineArgs(), "-noclouds") >= 0) return;
            if (FindFirstObjectByType<EchoCloudShadows>()) return;
            new GameObject("EchoCloudShadows").AddComponent<EchoCloudShadows>();
        }

        IEnumerator Start()
        {
            yield return new WaitForSeconds(1.1f);   // after EchoLook configures Sun intensity/rotation
            sun = RenderSettings.sun;
            if (!sun)
            {
                foreach (var l in FindObjectsByType<Light>(FindObjectsSortMode.None))
                    if (l.type == LightType.Directional && l.shadows != LightShadows.None) { sun = l; break; }
            }
            var sh = Shader.Find("Hidden/Echo/CloudCookie");
            if (!sun || !sh)
            {
                Debug.LogWarning("[CloudShadows] missing Sun or Hidden/Echo/CloudCookie shader");
                yield break;
            }

            rt = new RenderTexture(256, 256, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear)
            {
                name = "EchoCloudCookieRT",
                wrapMode = TextureWrapMode.Repeat,
                filterMode = FilterMode.Bilinear,
                useMipMap = false,
                autoGenerateMips = false
            };
            rt.Create();

            mat = new Material(sh) { name = "EchoCloudCookieMat" };
            sunData = sun.GetComponent<UniversalAdditionalLightData>() ?? sun.gameObject.AddComponent<UniversalAdditionalLightData>();
            UpdateCookieScale();
            sunData.lightCookieOffset = Vector2.zero;
            sun.cookie = EchoWorldState.InBattle ? null : rt;
            phase = 4.0f;
            ready = true;
            BlitCookie();
        }

        void UpdateCookieScale()
        {
            if (!sun || !sunData) return;
            float sinPitch = Mathf.Clamp(Mathf.Abs(sun.transform.forward.y), 0.30f, 1.0f);
            var target = new Vector2(CookieWorldSize, CookieWorldSize * sinPitch);
            if ((sunData.lightCookieSize - target).sqrMagnitude > 0.01f)
                sunData.lightCookieSize = target;
        }

        void Update()
        {
            if (EchoWorldState.InBattle)
            {
                if (sun && sun.cookie != null) sun.cookie = null;
                return;
            }
            if (!ready || !sun || !rt || !mat) return;
            if (sun.cookie != rt) sun.cookie = rt;
            UpdateCookieScale();
            BlitCookie();
        }

        void LateUpdate()
        {
            if (EchoWorldState.InBattle)
            {
                if (sun && sun.cookie != null) sun.cookie = null;
            }
            else if (ready && sun && rt && sun.cookie != rt)
            {
                sun.cookie = rt;
            }
        }

        void BlitCookie()
        {
            float t = TestTime >= 0f ? TestTime : (phase + Time.time);
            // Fade cloud occlusion naturally toward dusk/night when directional sun weakens
            float dayFactor = sun ? Mathf.Clamp01((sun.intensity - 0.35f) / 1.8f) : 1f;
            mat.SetFloat("_TimeSec", t);
            mat.SetFloat("_Strength", Mathf.Clamp01(Strength) * dayFactor);
            mat.SetFloat("_Coverage", 0.50f);
            Graphics.Blit(null, rt, mat);
        }

        void OnDestroy()
        {
            if (sun && sun.cookie == rt) sun.cookie = null;
            if (rt) { rt.Release(); Destroy(rt); }
            if (mat) Destroy(mat);
        }
    }
}
