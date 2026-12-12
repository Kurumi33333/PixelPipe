using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace EchoDemo.Editor
{
    /// <summary>Automated architectural &amp; WYSIWYG compliance gate for the Echo project:
    /// 1) Verifies the 6 layered .asmdef modules, absence of Scripts/Runtime, zero loose .cs in Scripts/, and acyclic dependencies.
    /// 2) Verifies at most 1 [RuntimeInitializeOnLoadMethod] class (EchoSubsystemBootstrap) across Core/Feedback/Rendering/Gameplay.
    /// 3) Verifies removal of Assets/Shaders, Assets/UI2, and Assets/Screenshots clutter directories.
    /// 4) Verifies Valley.unity has EchoValleySceneManifest.isBakedGrandValley == true, zero Missing Scripts, and Baked/ files &lt; 50 MB.</summary>
    public static class EchoArchitectureGuard
    {
        static readonly string[] RequiredAsmdefs =
        {
            "Assets/Scripts/Core/Echo.Core.asmdef",
            "Assets/Scripts/Feedback/Echo.Feedback.asmdef",
            "Assets/Scripts/Rendering/Echo.Rendering.asmdef",
            "Assets/Scripts/Gameplay/Echo.Gameplay.asmdef",
            "Assets/Scripts/Diagnostics/Echo.Diagnostics.asmdef",
            "Assets/Scripts/Editor/Echo.Editor.asmdef",
        };

        static readonly string[] ProductionAssemblies =
        {
            "Echo.Core",
            "Echo.Feedback",
            "Echo.Rendering",
            "Echo.Gameplay",
        };

        static readonly string[] ForbiddenRootDirs =
        {
            "Assets/Shaders",
            "Assets/UI2",
            "Assets/Screenshots",
        };

        const long MaxBakedFileBytes = 30L * 1024L * 1024L; // 30 MB strict ceiling (well below 40 MB / 50 MB limits)

        [Serializable]
        class AsmdefDto
        {
            public string name;
            public string[] references;
        }

        [MenuItem("Echo/Diagnostics/Validate Project Architecture")]
        public static void RunMenuValidation()
        {
            ValidateAll();
        }

        public static string ValidateAll()
        {
            var violations = new List<string>();
            var checks = new List<string>();

            // Check 1: 6 .asmdef modules, no Scripts/Runtime, 0 loose .cs in Scripts/, acyclic Echo.* graph
            foreach (var asmPath in RequiredAsmdefs)
            {
                if (!File.Exists(Path.GetFullPath(asmPath)))
                    violations.Add($"Missing required asmdef: {asmPath}");
            }
            if (Directory.Exists(Path.GetFullPath("Assets/Scripts/Runtime")))
                violations.Add("Legacy dump folder still exists: Assets/Scripts/Runtime");

            var looseScripts = Directory.Exists(Path.GetFullPath("Assets/Scripts"))
                ? Directory.GetFiles(Path.GetFullPath("Assets/Scripts"), "*.cs", SearchOption.TopDirectoryOnly)
                : Array.Empty<string>();
            if (looseScripts.Length > 0)
                violations.Add($"Found {looseScripts.Length} loose .cs file(s) directly inside Assets/Scripts/: {string.Join(", ", looseScripts.Select(Path.GetFileName))}");

            ValidateAcyclicAsmdefs(violations);
            checks.Add($"AsmdefLayers={RequiredAsmdefs.Length}/6, LooseScripts={looseScripts.Length}");

            // Check 2: Production assemblies contain at most 1 [RuntimeInitializeOnLoadMethod] class (EchoSubsystemBootstrap)
            var bootTypes = new HashSet<string>(StringComparer.Ordinal);
            var loadedAssemblies = AppDomain.CurrentDomain.GetAssemblies();
            foreach (var prodName in ProductionAssemblies)
            {
                var asm = loadedAssemblies.FirstOrDefault(a => string.Equals(a.GetName().Name, prodName, StringComparison.Ordinal));
                if (asm == null)
                {
                    violations.Add($"Production assembly not loaded: {prodName}");
                    continue;
                }

                const BindingFlags flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly;
                foreach (var type in asm.GetTypes())
                {
                    foreach (var method in type.GetMethods(flags))
                    {
                        if (method.GetCustomAttributes(typeof(RuntimeInitializeOnLoadMethodAttribute), false).Length > 0)
                            bootTypes.Add(type.FullName ?? type.Name);
                    }
                }
            }

            if (bootTypes.Count > 1 || (bootTypes.Count == 1 && !bootTypes.Contains("EchoDemo.EchoSubsystemBootstrap")))
            {
                violations.Add($"Expected only EchoDemo.EchoSubsystemBootstrap to declare [RuntimeInitializeOnLoadMethod] in production assemblies, found ({bootTypes.Count}): {string.Join(", ", bootTypes)}");
            }
            checks.Add($"ProductionRuntimeInitClasses={bootTypes.Count} ({string.Join(",", bootTypes)})");

            // Check 3: No Assets/Shaders/, Assets/UI2/, or Assets/Screenshots/ clutter directories
            foreach (var dir in ForbiddenRootDirs)
            {
                if (Directory.Exists(Path.GetFullPath(dir)))
                    violations.Add($"Forbidden root clutter directory exists: {dir}");
            }
            checks.Add("RootClutterDirs=0");

            // Check 4: Valley.unity has EchoValleySceneManifest.isBakedGrandValley == true, 0 Missing Scripts, and Baked/ files <= 30 MB
            ValidateBakedValley(violations, checks);

            // Check 5: All baked-world scripts respect IsAnyLoadedValleyBaked() so Scene edits are never clobbered on Play
            ValidateBakedPlayModeRespectsScene(violations, checks);

            // Check 6-8: Governance Redlines (Max 600 LOC, VolumeProfile Sub-Asset Persistence, RenderSettings Authority)
            ValidateGovernanceRedlines(violations, checks);
            CheckLightingPresets(violations, checks);

            return Report(violations, checks);
        }

        public static string ValidateLightingPresets()
        {
            var violations = new List<string>();
            var checks = new List<string>();
            CheckLightingPresets(violations, checks);
            return Report(violations, checks);
        }

        static void CheckLightingPresets(List<string> violations, List<string> checks)
        {
            foreach (var preset in WorldPcg.EchoDayNightEditor.Presets)
            {
                try
                {
                    var profile = WorldPcg.EchoDayNightEditor.LoadPreset(preset, createDefault: false);
                    checks.Add($"{preset}={profile.keyframes.Length} keys");
                }
                catch (InvalidOperationException ex) { violations.Add(ex.Message); }
            }
        }

        static string Report(List<string> violations, List<string> checks)
        {
            var sb = new StringBuilder();
            if (violations.Count == 0)
            {
                sb.Append("PASS (0 violations) | ");
                sb.Append(string.Join(" | ", checks));
                string report = sb.ToString();
                Debug.Log($"[EchoArchitectureGuard] {report}");
                return report;
            }
            else
            {
                sb.AppendLine($"FAIL ({violations.Count} violations):");
                for (int i = 0; i < violations.Count; i++)
                    sb.AppendLine($"  {i + 1}. {violations[i]}");
                string report = sb.ToString().TrimEnd();
                Debug.LogError($"[EchoArchitectureGuard] {report}");
                return report;
            }
        }

        static void ValidateAcyclicAsmdefs(List<string> violations)
        {
            var graph = new Dictionary<string, List<string>>(StringComparer.Ordinal);
            foreach (var asmPath in RequiredAsmdefs)
            {
                string full = Path.GetFullPath(asmPath);
                if (!File.Exists(full)) continue;
                var dto = JsonUtility.FromJson<AsmdefDto>(File.ReadAllText(full));
                if (dto == null || string.IsNullOrEmpty(dto.name)) continue;
                var echoRefs = (dto.references ?? Array.Empty<string>())
                    .Where(r => r != null && r.StartsWith("Echo.", StringComparison.Ordinal))
                    .ToList();
                graph[dto.name] = echoRefs;
            }

            // Expected strict downward DAG order
            var layerRank = new Dictionary<string, int>(StringComparer.Ordinal)
            {
                ["Echo.Core"] = 0,
                ["Echo.Feedback"] = 1,
                ["Echo.Rendering"] = 1,
                ["Echo.Gameplay"] = 2,
                ["Echo.Diagnostics"] = 3,
                ["Echo.Editor"] = 4,
            };

            foreach (var kv in graph)
            {
                if (!layerRank.TryGetValue(kv.Key, out int fromRank)) continue;
                foreach (var dep in kv.Value)
                {
                    if (!layerRank.TryGetValue(dep, out int toRank)) continue;
                    if (toRank >= fromRank)
                        violations.Add($"Upward or circular asmdef dependency: {kv.Key} -> {dep}");
                }
            }
        }

        static void ValidateBakedValley(List<string> violations, List<string> checks)
        {
            const string valleyPath = "Assets/Valley/Valley.unity";
            if (!File.Exists(Path.GetFullPath(valleyPath)))
            {
                violations.Add($"Missing scene: {valleyPath}");
                return;
            }

            // Missing prefab instances can log errors yet report zero missing scripts.
            var source = new Regex(@"^\s*m_SourcePrefab:.*?guid:\s*([0-9a-fA-F]{32})");
            var missing = File.ReadLines(valleyPath).Select(line => source.Match(line))
                .Where(match => match.Success).Select(match => match.Groups[1].Value).Distinct()
                .Where(guid => string.IsNullOrEmpty(AssetDatabase.GUIDToAssetPath(guid))).ToArray();
            if (missing.Length > 0)
                violations.Add($"{valleyPath}: {missing.Length} missing source prefab GUIDs (e.g. {missing[0]}). Scene inspection skipped.");

            Scene valleyScene = default;
            for (int i = 0; i < SceneManager.sceneCount; i++)
            {
                var s = SceneManager.GetSceneAt(i);
                if (s.path == valleyPath && s.isLoaded) { valleyScene = s; break; }
            }

            bool openedTemporarily = false;
            if (missing.Length == 0 && !valleyScene.IsValid() && !EditorApplication.isPlayingOrWillChangePlaymode)
            {
                valleyScene = EditorSceneManager.OpenScene(valleyPath, OpenSceneMode.Additive);
                openedTemporarily = true;
            }

            try
            {
                if (missing.Length == 0 && valleyScene.IsValid() && valleyScene.isLoaded)
                {
                    var manifest = EchoValleySceneManifest.FindInScene(valleyScene);
                    if (!manifest || !manifest.isBakedGrandValley)
                        violations.Add("Valley.unity is missing EchoValleySceneManifest with isBakedGrandValley == true.");

                    int missingScripts = 0;
                    foreach (var root in valleyScene.GetRootGameObjects())
                    {
                        if (!root) continue;
                        foreach (var tr in root.GetComponentsInChildren<Transform>(true))
                            if (tr) missingScripts += GameObjectUtility.GetMonoBehavioursWithMissingScriptCount(tr.gameObject);
                    }
                    if (missingScripts > 0)
                        violations.Add($"Valley.unity contains {missingScripts} Missing Script component(s).");

                    checks.Add($"ValleyBaked={(manifest && manifest.isBakedGrandValley)}, MissingScripts={missingScripts}");
                }
                else if (missing.Length == 0)
                {
                    violations.Add("Valley.unity could not be inspected.");
                }
            }
            finally
            {
                if (openedTemporarily && valleyScene.IsValid())
                    EditorSceneManager.CloseScene(valleyScene, true);
            }

            string bakedFullDir = Path.GetFullPath("Assets/Valley/Baked");
            if (!Directory.Exists(bakedFullDir))
            {
                violations.Add("Missing baked assets directory: Assets/Valley/Baked");
                return;
            }

            long maxBytes = 0;
            string largestName = "none";
            var files = Directory.GetFiles(bakedFullDir, "*", SearchOption.AllDirectories)
                .Where(f => !f.EndsWith(".meta", StringComparison.OrdinalIgnoreCase))
                .ToArray();

            foreach (var f in files)
            {
                var info = new FileInfo(f);
                if (info.Length > maxBytes)
                {
                    maxBytes = info.Length;
                    largestName = info.Name;
                }
                if (info.Length > MaxBakedFileBytes)
                {
                    violations.Add($"Baked asset exceeds {MaxBakedFileBytes / (1024L * 1024L)} MB limit: {f} ({info.Length / (1024f * 1024f):F2} MB)");
                }
            }
            checks.Add($"BakedFiles={files.Length}, MaxBakedFile={largestName} ({maxBytes / (1024f * 1024f):F2} MB)");
        }

        static void ValidateBakedPlayModeRespectsScene(List<string> violations, List<string> checks)
        {
            string[] worldBuilders =
            {
                "Assets/Scripts/Gameplay/World/EchoTerraceScene.cs",
                "Assets/Scripts/Gameplay/World/EchoTownStage.cs",
                "Assets/Scripts/Gameplay/World/EchoTownKit.cs",
                "Assets/Scripts/Gameplay/World/EchoTownMaterials.cs",
                "Assets/Scripts/Gameplay/World/EchoWaterLife.cs",
                "Assets/Scripts/Gameplay/World/EchoHd2dArea.cs",
                "Assets/Scripts/Gameplay/World/EchoEdgeDressing.cs",
                "Assets/Scripts/Gameplay/World/EchoTerrainDressing.cs",
                "Assets/Scripts/Gameplay/World/EchoGuide.cs",
                "Assets/Scripts/Gameplay/World/EchoRuins.cs",
                "Assets/Scripts/Gameplay/World/EchoLdtkLayout.cs",
                "Assets/Scripts/Rendering/EchoStyleUnify.cs",
            };

            int guarded = 0;
            foreach (var rel in worldBuilders)
            {
                string full = Path.GetFullPath(rel);
                if (!File.Exists(full)) continue;
                string txt = File.ReadAllText(full);
                if (!txt.Contains("IsAnyLoadedValleyBaked", StringComparison.Ordinal))
                    violations.Add($"World/Rendering script lacks baked-scene guard (may overwrite Scene Mode edits on Play): {rel}");
                else
                    guarded++;
            }
            checks.Add($"BakedPlayGuards={guarded}/{worldBuilders.Length}");
        }

        static readonly Dictionary<string, int> LegacyLargeFileCaps = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
        {
            ["Assets/Scripts/Editor/EchoMemoryBench.cs"] = 661,
            ["Assets/Scripts/Editor/EchoShaderGraphFactory.cs"] = 688,
            ["Assets/Scripts/Editor/EchoValleyBaker.cs"] = 1052,
            ["Assets/Scripts/Editor/EchoVfxGraphFactory.cs"] = 645,
            ["Assets/Scripts/Editor/EchoVfxStudioBuilder.cs"] = 1710,
            ["Assets/Scripts/Editor/EchoVfxTextureAndMeshGen.cs"] = 899,
            ["Assets/Scripts/Editor/ValleyMap.cs"] = 780,
            ["Assets/Scripts/Editor/WorldPcg/EchoAssetIngest.cs"] = 637,
            ["Assets/Scripts/Editor/WorldPcg/GridRoomMeshBuilder.cs"] = 1226,
            ["Assets/Scripts/Editor/WorldPcg/PcgSceneBuilder.cs"] = 794,
            ["Assets/Scripts/Editor/WorldPcg/PcgTerrainEngine.cs"] = 665,
            ["Assets/Scripts/Gameplay/Combat/EchoBattle.cs"] = 1365,
            ["Assets/Scripts/Gameplay/Combat/EchoBattleHud.cs"] = 1111,
            ["Assets/Scripts/Gameplay/Combat/EchoBattleStage.cs"] = 1828,
            ["Assets/Scripts/Gameplay/Combat/EchoCast.cs"] = 774,
            ["Assets/Scripts/Gameplay/UI/EchoTitle.cs"] = 782,
            ["Assets/Scripts/Gameplay/World/EchoBanners.cs"] = 840,
            ["Assets/Scripts/Gameplay/World/EchoHd2dTrees.cs"] = 1777,
            ["Assets/Scripts/Gameplay/World/EchoHouseDetails.cs"] = 965,
            ["Assets/Scripts/Gameplay/World/EchoLanternLights.cs"] = 1140,
            ["Assets/Scripts/Gameplay/World/EchoLanterns.cs"] = 1193,
            ["Assets/Scripts/Gameplay/World/EchoPolyHaven.cs"] = 694,
            ["Assets/Scripts/Gameplay/World/EchoTerraceCliff.cs"] = 637,
            ["Assets/Scripts/Gameplay/World/EchoTownKit.cs"] = 925,
            ["Assets/Scripts/Gameplay/World/EchoTownMaterials.cs"] = 1483,
            ["Assets/Scripts/Gameplay/World/EchoTownStage.cs"] = 1642,
            ["Assets/Scripts/Gameplay/World/EchoWaterfalls.cs"] = 1188,
            ["Assets/Scripts/Rendering/EchoLook.cs"] = 609,
        };

        static readonly HashSet<string> AllowedRenderSettingsWriters = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "Assets/Scripts/Diagnostics/EchoFxLab.cs",
            "Assets/Scripts/Editor/EchoBuilder.cs",
            "Assets/Scripts/Editor/EchoForestSkyEditor.cs",
            "Assets/Scripts/Editor/EchoNormalTest.cs",
            "Assets/Scripts/Editor/EchoValleyBaker.cs",
            "Assets/Scripts/Editor/FxLabBuilder.cs",
            "Assets/Scripts/Editor/ValleyKit.cs",
            "Assets/Scripts/Editor/WorldPcg/EchoTerraceCliffEditor.cs",
            "Assets/Scripts/Editor/WorldPcg/GridRoomBuilder.LightingAndCamera.cs",
            "Assets/Scripts/Editor/WorldPcg/LightingLabCore.cs",
            "Assets/Scripts/Editor/WorldPcg/LightingLabPbrUpgrade.cs",
            "Assets/Scripts/Editor/WorldPcg/LightingLabRounds.cs",
            "Assets/Scripts/Editor/WorldPcg/PcgSceneBuilder.cs",
            "Assets/Scripts/Gameplay/Interaction/EchoInterior.cs",
            "Assets/Scripts/Gameplay/World/EchoPolyHaven.cs",
            "Assets/Scripts/Gameplay/World/EchoTerraceScene.cs",
            "Assets/Scripts/Rendering/EchoForestSkyDriver.cs",
            "Assets/Scripts/Rendering/EchoLook.cs",
            "Assets/Scripts/Rendering/EchoLookTune.cs",
            "Assets/Scripts/Rendering/EchoSky.cs",
            "Assets/Scripts/Rendering/EchoTimeOfDay.cs",
            "Assets/Scripts/Rendering/RoomLightingProfile.cs",
        };

        static void ValidateGovernanceRedlines(List<string> violations, List<string> checks)
        {
            const int MaxNewFileLoc = 600;
            string scriptsRoot = Path.GetFullPath("Assets/Scripts");
            string projectRoot = Path.GetFullPath(".");
            var csFiles = Directory.GetFiles(scriptsRoot, "*.cs", SearchOption.AllDirectories);

            int locViolations = 0, volScriptViolations = 0, rsViolations = 0;
            var rsRegex = new Regex(@"\bRenderSettings\.\w+\s*=(?!=)", RegexOptions.Compiled);

            foreach (var fp in csFiles)
            {
                string rel = Path.GetRelativePath(projectRoot, fp).Replace('\\', '/');
                string txt = File.ReadAllText(fp);
                int loc = txt.Split('\n').Length;

                // Redline 1: Max LOC (600 for new/split files, frozen cap for legacy monoliths)
                int cap = LegacyLargeFileCaps.TryGetValue(rel, out int legacyCap) ? legacyCap : MaxNewFileLoc;
                if (loc > cap)
                {
                    violations.Add($"File exceeds LOC cap ({loc} > {cap}): {rel}");
                    locViolations++;
                }

                // Redline 2a: Editor VolumeProfile persistence check
                if (rel.StartsWith("Assets/Scripts/Editor/", StringComparison.OrdinalIgnoreCase) &&
                    !rel.EndsWith("EchoArchitectureGuard.cs", StringComparison.OrdinalIgnoreCase) &&
                    txt.Contains("VolumeProfile", StringComparison.Ordinal) &&
                    txt.Contains(".Add<", StringComparison.Ordinal) &&
                    (txt.Contains("CreateAsset", StringComparison.Ordinal) || txt.Contains("LoadAssetAtPath<VolumeProfile>", StringComparison.Ordinal)) &&
                    !txt.Contains("AddObjectToAsset", StringComparison.Ordinal))
                {
                    violations.Add($"Editor VolumeProfile script adds components without AssetDatabase.AddObjectToAsset: {rel}");
                    volScriptViolations++;
                }

                // Redline 3: RenderSettings write authority
                if (!rel.EndsWith("EchoArchitectureGuard.cs", StringComparison.OrdinalIgnoreCase) &&
                    rsRegex.IsMatch(txt) &&
                    !AllowedRenderSettingsWriters.Contains(rel))
                {
                    violations.Add($"Unauthorized RenderSettings writer (use RoomLightingProfile / EchoRoomLightingAuthority): {rel}");
                    rsViolations++;
                }
            }

            // Redline 2b: Disk VolumeProfile YAML null-slot check
            int brokenProfiles = 0;
            var compBlockRegex = new Regex(@"components:\s*\r?\n((?:\s*-\s*\{[^\n]+\}\s*\r?\n)+)", RegexOptions.Compiled);
            foreach (var fp in Directory.GetFiles(Path.GetFullPath("Assets"), "*.asset", SearchOption.AllDirectories))
            {
                string txt = File.ReadAllText(fp);
                if (!txt.Contains("VolumeProfile", StringComparison.Ordinal)) continue;
                var m = compBlockRegex.Match(txt);
                if (m.Success && m.Groups[1].Value.Contains("{fileID: 0}", StringComparison.Ordinal))
                {
                    string rel = Path.GetRelativePath(projectRoot, fp).Replace('\\', '/');
                    violations.Add($"Broken VolumeProfile on disk (null component fileID: 0): {rel}");
                    brokenProfiles++;
                }
            }

            checks.Add($"Redlines(LocErr={locViolations},VolErr={volScriptViolations + brokenProfiles},RsErr={rsViolations})");
        }
    }
}
