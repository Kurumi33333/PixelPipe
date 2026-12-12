using UnityEngine;
using UnityEngine.SceneManagement;

namespace EchoDemo
{
    /// <summary>Scene marker stamped on GridRoom Box-Garden scenes so static diorama lighting, post-processing,
    /// and lawn globals remain strictly authoritative across both Edit Mode and Play Mode without legacy Valley overrides.</summary>
    [ExecuteAlways]
    public class EchoGridRoomManifest : MonoBehaviour
    {
        public string roomId = "Room01_HomeHomestead";
        public bool ownsSceneLighting = true;
        public Vector4 lawnTint = new Vector4(0.20f, 0.30f, 0.12f, 1f);

        void OnEnable()
        {
            Shader.SetGlobalVector("_EchoLawn", lawnTint);
        }

        public static EchoGridRoomManifest FindInScene(Scene scene)
        {
            if (!scene.IsValid() || !scene.isLoaded) return null;
            var roots = scene.GetRootGameObjects();
            for (int i = 0; i < roots.Length; i++)
            {
                if (!roots[i]) continue;
                var m = roots[i].GetComponentInChildren<EchoGridRoomManifest>(true);
                if (m) return m;
            }
            return null;
        }

        public static bool IsGridRoomScene(Scene scene)
        {
            var m = FindInScene(scene);
            return m && m.ownsSceneLighting;
        }

        public static bool IsActiveGridRoomOwningLighting()
        {
            var active = SceneManager.GetActiveScene();
            if (IsGridRoomScene(active)) return true;
            for (int i = 0; i < SceneManager.sceneCount; i++)
            {
                if (IsGridRoomScene(SceneManager.GetSceneAt(i))) return true;
            }
            var m = Object.FindFirstObjectByType<EchoGridRoomManifest>();
            return m && m.ownsSceneLighting;
        }
    }
}
