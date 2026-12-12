using UnityEditor;
using UnityEngine;

namespace EchoDemo.Editor
{
    /// <summary>WYSIWYG Scene View configuration: keeps legacy _EchoTiltOff set while enabling URP Post-Processing,
    /// EchoHaze, SSAO, Fog, and Skybox in every SceneView so Edit Mode matches Play Mode 1:1.</summary>
    [InitializeOnLoad]
    public static class EchoEditViewClean
    {
        static readonly int Off = Shader.PropertyToID("_EchoTiltOff");
        static bool done;

        static EchoEditViewClean()
        {
            EditorApplication.playModeStateChanged += s =>
            {
                if (s == PlayModeStateChange.ExitingEditMode)
                {
                    Shader.SetGlobalFloat(Off, 0f);
                    CleanupEditPreviewsBeforePlay();
                }
                if (s == PlayModeStateChange.EnteredEditMode)
                {
                    Apply();
                    EditorUtility.UnloadUnusedAssetsImmediate(true);
                    System.GC.Collect();
                }
            };
            EditorApplication.delayCall += Apply;
            EditorApplication.update += Poll;
        }

        static void CleanupEditPreviewsBeforePlay()
        {
            foreach (var grass in Object.FindObjectsByType<EchoGrass>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                if (grass) grass.ClearGenerated();
            foreach (var trees in Object.FindObjectsByType<EchoHd2dTrees>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                if (trees) trees.CleanupRuntimeObjects();
            EditorUtility.UnloadUnusedAssetsImmediate(true);
        }

        static void Poll()
        {
            if (!done && SceneView.lastActiveSceneView)
            {
                done = true;
                Apply();
            }
        }

        public static void Apply()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) return;
            Shader.SetGlobalFloat(Off, 1f);
            foreach (SceneView sv in SceneView.sceneViews)
            {
                if (!sv) continue;
                sv.sceneViewState.showImageEffects = true;
                sv.sceneViewState.showFog = true;
                sv.sceneViewState.showSkybox = true;
                sv.Repaint();
            }
        }
    }
}
