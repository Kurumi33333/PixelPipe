using System;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace EchoDemo.Editor
{
    /// <summary>CLI/menu entry for correcting contact in the authoritative baked scene without rebuilding its look.</summary>
    public static class EchoGroundingBatch
    {
        const string ValleyScenePath = "Assets/Valley/Valley.unity";

        [MenuItem("Echo/Assets/Ground All Scene Models")]
        public static void Run()
        {
            var scene = SceneManager.GetActiveScene();
            if (scene.path != ValleyScenePath || SceneManager.sceneCount > 1)
            {
                if (!Application.isBatchMode && !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
                scene = EditorSceneManager.OpenScene(ValleyScenePath, OpenSceneMode.Single);
            }

            EchoTerrain.RefreshActiveTerrain();
            Physics.SyncTransforms();
            int fixedCount = EchoGroundProps.ApplyNow();
            string firstPass = EchoGroundProps.LastReport;
            Physics.SyncTransforms();
            int remaining = EchoGroundProps.ApplyNow();
            if (remaining != 0)
                throw new InvalidOperationException($"Grounding did not converge: second pass still moved {remaining} models.");

            if (fixedCount > 0)
            {
                EditorSceneManager.MarkSceneDirty(scene);
                if (!EditorSceneManager.SaveScene(scene)) throw new InvalidOperationException("Failed to save " + ValleyScenePath);
            }

            string report = firstPass + Environment.NewLine + "[GROUNDING] verification: second pass moved 0 models.";
            string output = EchoShots.OutputPath("grounding", "grounding.txt");
            File.WriteAllText(output, report + Environment.NewLine);
            Debug.Log(report + "\n[GROUNDING] report=" + output);

            string architecture = EchoArchitectureGuard.ValidateAll();
            if (Application.isBatchMode && architecture.StartsWith("FAIL", StringComparison.Ordinal))
                EditorApplication.Exit(2);
        }
    }
}
