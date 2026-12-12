using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace EchoDemo.Editor
{
    // No AssetDatabase calls during a deletion callback. Inspect on-disk references only.
    internal sealed class EchoSceneDeletionGuard : AssetModificationProcessor
    {
        static AssetDeleteResult OnWillDeleteAsset(string path, RemoveAssetOptions options)
        {
            if (!path.StartsWith("Assets/", StringComparison.Ordinal)) return AssetDeleteResult.DidNotDelete;
            if (Directory.Exists(path))
            {
                foreach (var file in Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories))
                    if (Blocked(file.Replace('\\', '/'), path + "/")) return AssetDeleteResult.FailedDelete;
            }
            else if (Blocked(path, null)) return AssetDeleteResult.FailedDelete;
            return AssetDeleteResult.DidNotDelete;
        }

        static bool Blocked(string path, string deletingFolder)
        {
            if (Path.GetExtension(path) is not (".prefab" or ".unity" or ".cs")) return false;
            if (!File.Exists(path + ".meta")) return false;
            var guid = File.ReadLines(path + ".meta").FirstOrDefault(l => l.StartsWith("guid: ", StringComparison.Ordinal));
            if (guid == null) return false;
            var sources = Directory.EnumerateFiles("Assets", "*", SearchOption.AllDirectories)
                .Where(f => Path.GetExtension(f) is ".unity" or ".prefab")
                .Append("ProjectSettings/EditorBuildSettings.asset");
            foreach (var file in sources)
            {
                var source = file.Replace('\\', '/');
                if (source == path || (deletingFolder != null && source.StartsWith(deletingFolder, StringComparison.Ordinal))) continue;
                if (!File.ReadLines(file).Any(line => line.Contains(guid))) continue;
                Debug.LogError($"Cannot delete {path}. Remove its reference from {source} first.");
                return true;
            }
            return false;
        }
    }
}
