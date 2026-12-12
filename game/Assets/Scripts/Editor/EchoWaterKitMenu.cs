using EchoDemo.Water;
using UnityEditor;
using UnityEngine;

namespace EchoDemo.Editor
{
    public static class EchoWaterKitMenu
    {
        const string WaterAssetDir = "Assets/Echo/Water";

        [MenuItem("GameObject/Echo/Water/River Strip", false, 10)]
        public static void CreateRiverStrip(MenuCommand cmd)
        {
            var theme = EnsureDefaultThemes();
            var go = new GameObject("EchoRiverStrip");
            GameObjectUtility.SetParentAndAlign(go, cmd.context as GameObject);
            var wb = go.AddComponent<EchoWaterBody>();
            wb.shapeMode = EchoWaterBody.WaterShapeMode.RiverStrip;
            wb.theme = theme;
            wb.ApplyTheme();
            wb.RebuildMesh();
            Undo.RegisterCreatedObjectUndo(go, "Create Echo River Strip");
            Selection.activeGameObject = go;
        }

        [MenuItem("GameObject/Echo/Water/Lake Rect", false, 11)]
        public static void CreateLakeRect(MenuCommand cmd)
        {
            var theme = EnsureDefaultThemes();
            var go = new GameObject("EchoLakeRect");
            GameObjectUtility.SetParentAndAlign(go, cmd.context as GameObject);
            var wb = go.AddComponent<EchoWaterBody>();
            wb.shapeMode = EchoWaterBody.WaterShapeMode.LakeRect;
            wb.theme = theme;
            wb.ApplyTheme();
            wb.RebuildMesh();
            Undo.RegisterCreatedObjectUndo(go, "Create Echo Lake Rect");
            Selection.activeGameObject = go;
        }

        [MenuItem("GameObject/Echo/Water/Waterfall", false, 12)]
        public static void CreateWaterfall(MenuCommand cmd)
        {
            var theme = EnsureDefaultThemes();
            var go = new GameObject("EchoWaterfall");
            GameObjectUtility.SetParentAndAlign(go, cmd.context as GameObject);
            var wf = go.AddComponent<EchoWaterfall>();
            wf.theme = theme;
            wf.Rebuild();
            Undo.RegisterCreatedObjectUndo(go, "Create Echo Waterfall");
            Selection.activeGameObject = go;
        }

        [MenuItem("Echo/Assets/Water/Generate Default Themes & Prefab")]
        public static void GenerateDefaultAssets()
        {
            var creekTheme = EnsureDefaultThemes();

            string prefabPath = $"{WaterAssetDir}/EchoWater_Creek.prefab";
            if (!AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath))
            {
                var temp = new GameObject("EchoWater_Creek");
                var wb = temp.AddComponent<EchoWaterBody>();
                wb.shapeMode = EchoWaterBody.WaterShapeMode.RiverStrip;
                wb.theme = creekTheme;
                wb.ApplyTheme();
                wb.RebuildMesh();
                PrefabUtility.SaveAsPrefabAsset(temp, prefabPath);
                Object.DestroyImmediate(temp);
            }

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log("[EchoWaterKit] Generated default themes and prefab under Assets/Echo/Water.");
        }

        static EchoWaterTheme EnsureDefaultThemes()
        {
            if (!AssetDatabase.IsValidFolder(WaterAssetDir))
                AssetDatabase.CreateFolder("Assets/Echo", "Water");

            var creekPath = $"{WaterAssetDir}/EchoWater_MountainCreek.asset";
            var creek = AssetDatabase.LoadAssetAtPath<EchoWaterTheme>(creekPath);
            if (!creek)
            {
                creek = ScriptableObject.CreateInstance<EchoWaterTheme>();
                creek.mode = EchoWaterTheme.WaterMode.RiverOrLake;
                creek.shallow = new Color(0.72f, 0.80f, 0.68f, 1f);
                creek.deep = new Color(0.02f, 0.065f, 0.055f, 1f);
                creek.absorb = new Color(1.6f, 0.75f, 0.8f, 1f);
                creek.sky = new Color(0.22f, 0.30f, 0.36f, 1f);
                creek.skyLow = new Color(0.28f, 0.34f, 0.32f, 1f);
                creek.bankShade = new Color(0.07f, 0.11f, 0.06f, 1f);
                creek.foamWidth = 0.16f;
                creek.refract = 1.0f;
                creek.ripple = 0.10f;
                creek.murk = 0.25f;
                creek.flow = 1.0f;
                creek.glintBoost = 1.25f;
                AssetDatabase.CreateAsset(creek, creekPath);
            }

            var riverPath = $"{WaterAssetDir}/EchoWater_DeepRiver.asset";
            if (!AssetDatabase.LoadAssetAtPath<EchoWaterTheme>(riverPath))
            {
                var river = ScriptableObject.CreateInstance<EchoWaterTheme>();
                river.mode = EchoWaterTheme.WaterMode.RiverOrLake;
                river.shallow = new Color(0.86f, 0.92f, 0.80f, 1f);
                river.deep = new Color(0.025f, 0.09f, 0.075f, 1f);
                river.absorb = new Color(1.6f, 0.75f, 0.8f, 1f);
                river.sky = new Color(0.40f, 0.55f, 0.62f, 1f);
                river.skyLow = new Color(0.62f, 0.68f, 0.62f, 1f);
                river.bankShade = new Color(0.07f, 0.11f, 0.06f, 1f);
                river.foamWidth = 0.16f;
                river.refract = 1.0f;
                river.ripple = 0.10f;
                river.murk = 0.25f;
                river.flow = 1.0f;
                river.glintBoost = 1.0f;
                AssetDatabase.CreateAsset(river, riverPath);
            }

            return creek;
        }
    }
}
