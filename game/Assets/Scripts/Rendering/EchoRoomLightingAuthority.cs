using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace EchoDemo
{
    /// <summary>
    /// Scene-level single authority for GridRoom RenderSettings &amp; global VolumeProfile.
    /// When present (or when an EchoGridRoomManifest is active), legacy Valley lighting scripts yield automatically.
    /// </summary>
    [ExecuteAlways]
    public sealed class EchoRoomLightingAuthority : MonoBehaviour
    {
        public RoomLightingProfile profile;
        public Volume globalVolume;

        static int cachedSceneHandle = -1;
        static int cachedFrame = -1;
        static bool cachedYield;

        void OnEnable()
        {
            InvalidateYieldCache();
            ApplyNow();
        }

        void OnDisable()
        {
            InvalidateYieldCache();
        }

        void OnValidate()
        {
            ApplyNow();
        }

        public void ApplyNow()
        {
            if (profile != null)
                profile.ApplyToScene(globalVolume);
        }

        public static void InvalidateYieldCache()
        {
            cachedSceneHandle = -1;
            cachedFrame = -1;
        }

        public static bool ShouldYieldLegacyLighting()
        {
            Scene active = SceneManager.GetActiveScene();
            if (!active.IsValid()) return false;

            int frame = Application.isPlaying ? Time.frameCount : -1;
            if (cachedSceneHandle == active.handle && (!Application.isPlaying || cachedFrame == frame))
                return cachedYield;

            cachedSceneHandle = active.handle;
            cachedFrame = frame;

            if (FindFirstObjectByType<EchoRoomLightingAuthority>() != null)
            {
                cachedYield = true;
                return true;
            }

            if (FindFirstObjectByType<EchoGridRoomManifest>() != null)
            {
                cachedYield = true;
                return true;
            }

            cachedYield = false;
            return false;
        }
    }
}
