using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEngine;

namespace EchoDemo.Editor
{
    public static partial class EchoArchitectureGuard
    {
        static readonly Regex GuidReference = new Regex(@"\bguid:\s*([0-9a-fA-F]{32})\b", RegexOptions.Compiled);

        public static string ValidateProductionScenes()
        {
            var issues = new List<string>();
            var checks = new List<string>();
            CheckProductionScenes(issues, checks);
            return Report(issues, checks);
        }

        static void CheckProductionScenes(List<string> issues, List<string> checks)
        {
            var expected = EchoBuilder.ProductionScenes;
            var enabled = EditorBuildSettings.scenes.Where(s => s.enabled).Select(s => s.path);
            if (!enabled.SequenceEqual(expected))
                issues.Add("Expected enabled scenes in order: " + string.Join(", ", expected));
            var visited = new HashSet<string>();
            foreach (var scene in expected)
            {
                if (!File.Exists(scene))
                {
                    issues.Add("Missing production scene: " + scene);
                    continue;
                }
                foreach (var path in AssetDatabase.GetDependencies(scene, true))
                {
                    if (!path.StartsWith("Assets/", StringComparison.Ordinal) || !visited.Add(path)) continue;
                    if (!File.Exists(path)) { issues.Add("Missing asset: " + path); continue; }
                    if (!File.Exists(path + ".meta")) issues.Add("Missing metadata: " + path);
                    CheckSerializedReferences(path, issues);
                }
                var yaml = File.ReadAllText(scene);
                if (scene == EchoBuilder.BootPath) RequireOne<EchoBoot>(scene, yaml, issues);
                else
                {
                    RequireOne<EchoGridRoomManifest>(scene, yaml, issues);
                    RequireOne<EchoDayNightController>(scene, yaml, issues);
                    RequireOne<EchoPlayer>(scene, yaml, issues);
                    RequireOne<ValleyScope>(scene, yaml, issues);
                }
            }
            checks.Add($"Production dependencies={visited.Count}");
        }

        static void RequireOne<T>(string path, string yaml, List<string> issues) where T : MonoBehaviour
        {
            var ids = AssetDatabase.FindAssets(typeof(T).Name + " t:MonoScript", new[] { "Assets/Scripts" })
                .Where(id => Path.GetFileNameWithoutExtension(AssetDatabase.GUIDToAssetPath(id)) == typeof(T).Name).ToArray();
            if (ids.Length != 1 || Regex.Matches(yaml, @"m_Script: [^\r\n]*guid: " + ids[0]).Count != 1)
                issues.Add($"{path}: expected one authored {typeof(T).Name}");
        }

        static void CheckSerializedReferences(string path, List<string> issues)
        {
            using var file = File.OpenText(path);
            if (file.Peek() != '%' || !file.ReadLine().StartsWith("%YAML")) return;
            var seen = new HashSet<string>();
            while (file.ReadLine() is string line)
            {
                if (line.Contains("m_Script: {fileID: 0}")) issues.Add(path + ": missing script");
                if (!line.Contains("guid:")) continue;
                foreach (Match match in GuidReference.Matches(line))
                {
                    var guid = match.Groups[1].Value;
                    if (!seen.Add(guid) || guid.StartsWith("0000000000000000", StringComparison.Ordinal)) continue;
                    if (string.IsNullOrEmpty(AssetDatabase.GUIDToAssetPath(guid)))
                        issues.Add($"{path}: unresolved GUID {guid}");
                }
            }
        }

        public static string[] ReferencedBy(string path)
        {
            if (!path.StartsWith("Assets/", StringComparison.Ordinal) || !File.Exists(path) || !File.Exists(path + ".meta"))
                throw new ArgumentException("Expected an existing Unity asset path with .meta: " + path);
            var refs = new List<string>();
            foreach (var source in AssetDatabase.GetAllAssetPaths())
            {
                if (!source.StartsWith("Assets/", StringComparison.Ordinal) || source == path || !File.Exists(source)) continue;
                if (AssetDatabase.GetDependencies(source, false).Contains(path)) refs.Add(source);
            }
            if (EditorBuildSettings.scenes.Any(s => s.path == path)) refs.Add("ProjectSettings/EditorBuildSettings.asset");
            return refs.ToArray();
        }
    }
}
