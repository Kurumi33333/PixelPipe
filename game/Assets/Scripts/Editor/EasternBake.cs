using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace EchoDemo
{
    /// <summary>Tools/Echo/Bake Eastern Quarter: puts the east-bank quarter (EchoEasternQuarter, handbook s560) into the open scene as ordinary objects
    /// under "EasternQuarter-pieces", so it shows in the editor and can be moved by hand. The runtime builder then skips itself.</summary>
    public static class EasternBake
    {
        [MenuItem("Echo/Legacy/Tools/Bake Eastern Quarter")]
        public static void Bake()
        {
            var old = GameObject.Find("EasternQuarter-pieces"); if (old) Object.DestroyImmediate(old);
            foreach (var n in new[] { "floor_stone_pattern_small", "floor_stone_sand_random" })
            {
                var ti = AssetImporter.GetAtPath("Assets/Resources/Eastern/" + n + ".png") as TextureImporter;
                if (ti != null && (ti.filterMode != FilterMode.Point || ti.mipmapEnabled)) { ti.filterMode = FilterMode.Point; ti.mipmapEnabled = false; ti.SaveAndReimport(); }
            }
            var root = EchoEasternQuarter.BakeInEditor();
            var valley = GameObject.Find("Valley"); if (valley) root.SetParent(valley.transform, true);
            EditorSceneManager.MarkSceneDirty(root.gameObject.scene);
            Debug.Log("[EASTERN] baked " + root.childCount + " pieces");
        }
    }
}
