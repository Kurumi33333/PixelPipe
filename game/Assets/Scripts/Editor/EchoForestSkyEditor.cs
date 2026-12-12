using UnityEditor;
using UnityEngine;

namespace EchoDemo.Editor
{
    /// <summary>Creates/applies the procedural Time-of-Day Forest Skybox material and driver in the active scene.</summary>
    public static class EchoForestSkyEditor
    {
        public const string ForestSkyMatPath = "Assets/Resources/Sky/EchoForestSky.mat";

        [MenuItem("Echo/Lighting/Apply Forest Time-of-Day Skybox")]
        public static Material ApplyToActiveScene()
        {
            var mat = GetOrCreateForestSkyMaterial();
            if (!mat) return null;

            RenderSettings.skybox = mat;
            var driver = Object.FindFirstObjectByType<EchoForestSkyDriver>();
            if (!driver)
            {
                var go = new GameObject("ForestSkyDriver");
                Undo.RegisterCreatedObjectUndo(go, "Create ForestSkyDriver");
                driver = go.AddComponent<EchoForestSkyDriver>();
            }
            driver.skyMaterial = mat;
            driver.ApplyNow(force: true);
            DynamicGI.UpdateEnvironment();
            return mat;
        }

        public static Material GetOrCreateForestSkyMaterial()
        {
            var shader = Shader.Find("Echo/ForestSky");
            if (!shader)
            {
                Debug.LogError("[EchoForestSky] Shader 'Echo/ForestSky' not found.");
                return null;
            }

            if (!AssetDatabase.IsValidFolder("Assets/Resources/Sky"))
                AssetDatabase.CreateFolder("Assets/Resources", "Sky");

            var mat = AssetDatabase.LoadAssetAtPath<Material>(ForestSkyMatPath);
            if (!mat)
            {
                mat = new Material(shader) { name = "EchoForestSky" };
                AssetDatabase.CreateAsset(mat, ForestSkyMatPath);
                AssetDatabase.SaveAssets();
            }
            else if (mat.shader != shader)
            {
                mat.shader = shader;
                EditorUtility.SetDirty(mat);
                AssetDatabase.SaveAssets();
            }
            return mat;
        }
    }
}
