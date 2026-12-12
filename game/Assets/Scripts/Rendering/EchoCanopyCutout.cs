using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;

namespace EchoDemo
{
    /// <summary>
    /// Drives the screen-space canopy cutout from the main camera. The cutout does not depend on canopy colliders; the
    /// camera-to-chest rays are diagnostic only, because tree crowns often have no collider.
    /// </summary>
    [DefaultExecutionOrder(1000)]
    [DisallowMultipleComponent]
    public sealed class EchoCanopyCutout : MonoBehaviour
    {
        /// <summary>Hole radius as a fraction of screen height; keeps the cutout circular at any aspect ratio.</summary>
        [Range(0.02f, 0.3f)] public float radius = 0.16f;
        /// <summary>Soft edge width, also a fraction of screen height.</summary>
        [Range(0.001f, 0.2f)] public float soft = 0.08f;
        /// <summary>Only occluders at least this many view-space metres nearer than the player's chest are cut.</summary>
        [Min(0f)] public float depthBias = 0.8f;
        /// <summary>Minimum hidden-hole visibility requested; the 4x4 Bayer pattern rounds this up to at least 2/16.</summary>
        [Range(0f, 1f)] public float hidden = 0.4f;   // §593: leaves inside the circle keep 40% (opacity down 60%), not a hole
        /// <summary>Exponential fade rate for opening and closing the cutout.</summary>
        [Min(0.1f)] public float fadeSpeed = 9f;
        /// <summary>Fallback chest height from the player root if no usable sprite bounds are found.</summary>
        [Min(0f)] public float fallbackChestHeight = 1.05f;
        /// <summary>Sideways offset of the second ray used by the coarse obstruction check.</summary>
        [Min(0f)] public float sideProbeOffset = 0.38f;
        public LayerMask obstructionMask = ~0;

        static readonly int CutPosId = Shader.PropertyToID("_EchoCutPos");
        static readonly int CutCameraPosId = Shader.PropertyToID("_EchoCutCameraPos");
        static readonly int CutRadiusId = Shader.PropertyToID("_EchoCutRadius");
        static readonly int CutSoftId = Shader.PropertyToID("_EchoCutSoft");
        static readonly int CutDepthBiasId = Shader.PropertyToID("_EchoCutDepthBias");
        static readonly int CutStrengthId = Shader.PropertyToID("_EchoCutStrength");
        static readonly int CutHiddenId = Shader.PropertyToID("_EchoCutHidden");
        static readonly int CutDebugId = Shader.PropertyToID("_EchoCutDebug");
        static readonly int SilhouetteEnabledId = Shader.PropertyToID("_EchoSilhouetteEnabled");

        static EchoCanopyCutout instance;
        static bool settingsInitialized;
        static bool cutoutEnabled;
        static bool silhouetteEnabled = true;
        static bool cutDebug;

        Camera ownerCamera;
        Transform player;
        float strength;
        int lastRayHitCount;
        bool lastRayBlocked;
        readonly RaycastHit[] obstructionHits = new RaycastHit[32];

        public static float CurrentStrength => instance ? instance.strength : Shader.GetGlobalFloat(CutStrengthId);
        public static int LastRayHitCount => instance ? instance.lastRayHitCount : 0;
        public static bool LastRayBlocked => instance && instance.lastRayBlocked;
        public static bool DebugEnabled => cutDebug;

        public static void InstallOnMainCamera()
        {
            if (!settingsInitialized)
            {
                var args = Environment.GetCommandLineArgs();
                cutoutEnabled = Array.IndexOf(args, "-nocutout") < 0;
                silhouetteEnabled = Array.IndexOf(args, "-nosilhouette") < 0;
                cutDebug = Array.IndexOf(args, "-cutdebug") >= 0;
                settingsInitialized = true;
            }

            SceneManager.sceneLoaded -= OnSceneLoaded;
            SceneManager.sceneLoaded += OnSceneLoaded;
            InstallOnCurrentMainCamera();
        }

        static void OnSceneLoaded(Scene scene, LoadSceneMode mode) => InstallOnCurrentMainCamera();

        static void InstallOnCurrentMainCamera()
        {
            var mainCamera = Camera.main;
            if (!mainCamera)
            {
                Debug.Log("[OCC] waiting for the main camera after scene load");
                return;
            }
            var driver = mainCamera.GetComponent<EchoCanopyCutout>();
            if (!driver) driver = mainCamera.gameObject.AddComponent<EchoCanopyCutout>();
            driver.PublishGlobals(Vector3.zero, 0f);
            driver.InstallSilhouettePass();
        }

        void Awake()
        {
            instance = this;
            ownerCamera = GetComponent<Camera>();
            PublishGlobals(Vector3.zero, 0f);
            InstallSilhouettePass();
        }

        void OnDestroy()
        {
            if (instance != this) return;
            instance = null;
            Shader.SetGlobalFloat(CutStrengthId, 0f);
        }

        void InstallSilhouettePass()
        {
            var cameraData = GetComponent<UniversalAdditionalCameraData>();
            if (!cameraData)
            {
                Debug.LogWarning("[OCC] Main camera has no UniversalAdditionalCameraData; the silhouette pass cannot be installed.");
                return;
            }

            var renderer = cameraData.scriptableRenderer;
            if (renderer == null)
            {
                Debug.LogWarning("[OCC] Main camera has no active URP renderer; the silhouette pass cannot be installed.");
                return;
            }
            var featuresProperty = typeof(ScriptableRenderer).GetProperty("rendererFeatures", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            var features = featuresProperty?.GetValue(renderer) as List<ScriptableRendererFeature>;
            if (features == null)
            {
                Debug.LogWarning("[OCC] Could not install the runtime silhouette pass: URP renderer feature list was unavailable.");
                return;
            }
            foreach (var feature in features)
                if (feature is EchoCanopySilhouetteFeature) return;

            var silhouetteFeature = ScriptableObject.CreateInstance<EchoCanopySilhouetteFeature>();
            silhouetteFeature.name = "Echo Canopy Player Silhouette (Runtime)";
            silhouetteFeature.hideFlags = HideFlags.HideAndDontSave;
            silhouetteFeature.SetActive(true);
            silhouetteFeature.Create();
            features.Add(silhouetteFeature);
            Debug.Log($"[OCC] installed silhouette pass on {ownerCamera.name}: tag=EchoOccludedSilhouette queue=AlphaTest");
        }

        /// <summary>Runtime/test switch. Disabling also clears any already-open hole immediately.</summary>
        public static void SetCutoutEnabled(bool enabled)
        {
            cutoutEnabled = enabled;
            if (instance && !enabled)
            {
                instance.strength = 0f;
                Shader.SetGlobalFloat(CutStrengthId, 0f);
            }
        }

        /// <summary>Runtime/test switch for the depth-tested player silhouette.</summary>
        public static void SetSilhouetteEnabled(bool enabled)
        {
            silhouetteEnabled = enabled;
            Shader.SetGlobalFloat(SilhouetteEnabledId, enabled ? 1f : 0f);
        }

        /// <summary>Runtime/test switch for the magenta screen-space cutout footprint.</summary>
        public static void SetCutDebugEnabled(bool enabled)
        {
            cutDebug = enabled;
            Shader.SetGlobalFloat(CutDebugId, enabled ? 1f : 0f);
        }

        void LateUpdate()
        {
            if (!ownerCamera) ownerCamera = GetComponent<Camera>();
            if (!player) player = EchoWorldState.ResolveHero();

            lastRayHitCount = 0;
            lastRayBlocked = false;
            Vector3 chest = player ? ChestPosition(player) : transform.position;
            var occlusion = EchoOcclusion.Instance;
            bool insideIgnoredInterior = occlusion && occlusion.Ignore.Count > 0;
            if (ownerCamera && player && !insideIgnoredInterior)
                lastRayBlocked = IsObstructed(chest); // Diagnostic only: canopy meshes often have no collider.

            // Keep the shader armed outdoors; its per-fragment depth test only opens a hole when geometry is in front
            // of the player's chest. Requiring a collider ray here made the foliage cutout stay closed at tree crowns.
            float want = cutoutEnabled && ownerCamera && player && !insideIgnoredInterior ? 1f : 0f;
            float rate = 1f - Mathf.Exp(-Mathf.Max(0.1f, fadeSpeed) * Time.deltaTime);
            strength = Mathf.Lerp(strength, want, rate);
            if (strength < 0.001f) strength = 0f;
            PublishGlobals(chest, strength);
            Shader.SetGlobalFloat(SilhouetteEnabledId, silhouetteEnabled && !insideIgnoredInterior ? 1f : 0f);
        }

        Vector3 ChestPosition(Transform target)
        {
            SpriteRenderer best = null;
            float bestHeight = 0f;
            foreach (var sprite in target.GetComponentsInChildren<SpriteRenderer>())
            {
                if (!sprite || !sprite.enabled) continue;
                float height = sprite.bounds.size.y;
                if (height > bestHeight) { best = sprite; bestHeight = height; }
            }

            if (best && bestHeight > 0.25f)
            {
                var bounds = best.bounds;
                return new Vector3(bounds.center.x, bounds.min.y + bestHeight * 0.64f, bounds.center.z);
            }
            return target.position + Vector3.up * fallbackChestHeight;
        }

        bool IsObstructed(Vector3 chest)
        {
            Vector3 sidePoint = chest + ownerCamera.transform.right * sideProbeOffset;
            bool chestBlocked = RayBlocked(chest);
            bool sideBlocked = sideProbeOffset > 0f && RayBlocked(sidePoint);
            return chestBlocked || sideBlocked;
        }

        bool RayBlocked(Vector3 end)
        {
            Vector3 origin = ownerCamera.transform.position;
            Vector3 delta = end - origin;
            float distance = delta.magnitude;
            if (distance <= 0.1f) return false;
            int count = Physics.RaycastNonAlloc(origin, delta / distance, obstructionHits, distance - 0.05f, obstructionMask, QueryTriggerInteraction.Ignore);
            lastRayHitCount += count;
            return count > 0;
        }

        void PublishGlobals(Vector3 chest, float currentStrength)
        {
            Shader.SetGlobalVector(CutPosId, chest);
            Vector3 cutCameraPosition = ownerCamera ? ownerCamera.transform.position : transform.position;
            Shader.SetGlobalVector(CutCameraPosId, cutCameraPosition);
            Shader.SetGlobalFloat(CutRadiusId, Mathf.Max(0f, radius));
            Shader.SetGlobalFloat(CutSoftId, Mathf.Max(0.0001f, soft));
            Shader.SetGlobalFloat(CutDepthBiasId, Mathf.Max(0f, depthBias));
            Shader.SetGlobalFloat(CutHiddenId, Mathf.Clamp01(hidden));
            Shader.SetGlobalFloat(CutStrengthId, cutoutEnabled ? Mathf.Clamp01(currentStrength) : 0f);
            Shader.SetGlobalFloat(CutDebugId, cutDebug ? 1f : 0f);
            Shader.SetGlobalFloat(SilhouetteEnabledId, silhouetteEnabled ? 1f : 0f);
        }
    }

    /// <summary>Schedules the shader's custom silhouette pass after opaque geometry, when its depth is available.</summary>
    public sealed class EchoCanopySilhouetteFeature : ScriptableRendererFeature
    {
        static readonly string[] ShaderPasses = { "EchoOccludedSilhouette" };
        RenderObjectsPass pass;
        bool loggedEnqueue;

        public override void Create()
        {
            pass = new RenderObjectsPass(
                "Echo Occluded Player Silhouette",
                RenderPassEvent.AfterRenderingOpaques,
                ShaderPasses,
                RenderQueueType.Opaque,
                ~0,
                new RenderObjects.CustomCameraSettings());
            // Match the shader's ZTest Greater; a Less override suppresses the occluded sprite fragments.
            pass.SetDepthState(false, CompareFunction.Greater);
        }

        public override void AddRenderPasses(ScriptableRenderer renderer, ref RenderingData renderingData)
        {
            if (renderingData.cameraData.camera != Camera.main) return;
            renderer.EnqueuePass(pass);
            if (loggedEnqueue) return;
            loggedEnqueue = true;
            Debug.Log("[OCC] silhouette pass enqueued for the main camera after opaque depth");
        }
    }
}
