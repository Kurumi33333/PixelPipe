using UnityEngine;
using UnityEngine.SceneManagement;

namespace EchoDemo
{
    /// <summary>Scene marker stamped on Valley by EchoValleyBaker once the 1.75x Grand Valley world,
    /// Blender 3D terraces, landmarks, waterfalls, fountain, banners, lighting, and camera are baked.</summary>
    [ExecuteAlways]
    public class EchoValleySceneManifest : MonoBehaviour
    {
        public bool isBakedGrandValley;
        public float bakedScale = 1.75f;
        public EchoRenderConfig renderConfig;

        void OnEnable()
        {
            EchoTerrain.RefreshActiveTerrain();
            var ripple = Resources.Load<Texture2D>("EchoWater/ripple");
            if (ripple) Shader.SetGlobalTexture("_EchoRippleTex", ripple);
        }

        public static EchoValleySceneManifest FindInScene(Scene scene)
        {
            if (!scene.IsValid() || !scene.isLoaded) return null;
            var roots = scene.GetRootGameObjects();
            for (int i = 0; i < roots.Length; i++)
            {
                if (!roots[i]) continue;
                var m = roots[i].GetComponentInChildren<EchoValleySceneManifest>(true);
                if (m) return m;
            }
            return null;
        }

        public static bool IsBakedInScene(Scene scene)
        {
            var m = FindInScene(scene);
            return m && m.isBakedGrandValley;
        }

        public static bool IsAnyLoadedValleyBaked()
        {
            for (int i = 0; i < SceneManager.sceneCount; i++)
            {
                var sc = SceneManager.GetSceneAt(i);
                if (IsBakedInScene(sc)) return true;
            }
            var m = Object.FindFirstObjectByType<EchoValleySceneManifest>();
            return m && m.isBakedGrandValley;
        }
    }
}
