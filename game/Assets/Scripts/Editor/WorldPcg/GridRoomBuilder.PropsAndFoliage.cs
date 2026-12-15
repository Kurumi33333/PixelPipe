using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;

namespace EchoDemo.Editor.WorldPcg
{
    /// <summary>Assembles a GridRoom Box-Garden scene (Room 01: Home Homestead & Suburban Road)
    /// obeying all 5 HD-2D composition rules: 0/90 orthogonality & south-facing doors, sandwich DoF framing,
    /// hard architectural edges, pool-of-light theatrical lighting, and vertical storytelling.</summary>
    public static partial class GridRoomBuilder
    {
        static void PlaceProps(
            GridRoomPlan plan,
            PcgAssetCatalog catalog,
            Transform fgParent,
            Transform midParent,
            Transform bgParent,
            Transform lightParent,
            Scene scene,
            Transform geometryRoot)
        {
            foreach (var pr in plan.props)
            {
                var entry = catalog.FindBestMatch(pr.prefabKeyword);
                if (entry == null)
                {
                    Debug.LogWarning($"[GridRoom] Prop prefab not found: {pr.prefabKeyword}");
                    continue;
                }

                var bakedProp = GridRoomPrefabBaker.LoadBakedPrefab(entry.name);
                bool usingBakedProp = bakedProp != null;
                var prefab = usingBakedProp
                    ? bakedProp
                    : AssetDatabase.LoadAssetAtPath<GameObject>(entry.prefabPath);
                if (!prefab) continue;

                var inst = PrefabUtility.InstantiatePrefab(prefab, scene) as GameObject;
                if (!inst) continue;

                Transform parent = pr.layer switch
                {
                    "fg_frame" => fgParent,
                    "bg_forest" => bgParent,
                    "horizon" => bgParent,
                    _ => midParent,
                };

                inst.name = $"{pr.id}_{entry.name}";
                inst.transform.SetParent(parent, true);
                inst.transform.localScale = Vector3.one * pr.scale;
                inst.transform.rotation = Quaternion.Euler(0f, pr.yawDeg + entry.frontYawOffset, 0f);

                Vector3 pos = plan.GridToWorld(pr.gx, pr.gz);
                inst.transform.position = pos;
                bool isWet = entry.tags != null && Array.IndexOf(entry.tags, "wet") >= 0;
                float embed = isWet ? 0.16f : (pr.prefabKeyword.StartsWith("tree_") || pr.prefabKeyword.StartsWith("rock") ? 0.10f : 0.02f);
                GroundInstanceToTerrain(inst, plan, geometryRoot, false, false, embed);
                pos = inst.transform.position;

                EnsureShadowSettings(inst);
                ApplyFoliageCutoutOverrides(inst);
                if (!usingBakedProp && (pr.id.Contains("well") || pr.id.Contains("sign") || pr.id.Contains("fence")
                    || pr.id.Contains("bench") || pr.id.Contains("cart") || pr.id.Contains("gate")
                    || pr.id.Contains("barrel") || pr.id.Contains("woodpile")
                    || pr.id.Contains("parapet") || pr.id.Contains("curb") || pr.id.Contains("crates")))
                {
                    ApplyWeatheredMaterialOverrides(inst, 0.46f, new Color(0.90f, 0.85f, 0.78f), "prop_dk");
                }
                if (pr.id.Contains("fence"))
                    ApplyWeatheredMaterialOverrides(inst, 0.34f, new Color(0.66f, 0.64f, 0.60f), "fence_aged");

                if (pr.addWarmLight)
                    CreatePointLight($"WarmLight_{pr.id}", pos + new Vector3(0f, 2.3f, 0f), new Color(1.0f, 0.68f, 0.28f), 4.5f, 8.0f, lightParent);

                if (pr.addEchoLight)
                    CreatePointLight($"EchoLight_{pr.id}", pos + new Vector3(0f, 1.4f, -0.4f), new Color(0.55f, 0.36f, 1.0f), 4.8f, 7.0f, lightParent);
            }
        }

        static void PlaceTerraceLedgeRailingsAndOrganics(
            GridRoomPlan plan,
            PcgAssetCatalog catalog,
            Transform parent,
            Scene scene,
            Transform geometryRoot)
        {
            var wallEntry = catalog.FindBestMatch("23a_石矮墙段") ?? catalog.FindBestMatch("石矮墙段");
            var rock07 = catalog.FindBestMatch("rock_07");
            var rock09 = catalog.FindBestMatch("rock_09");
            var bush0 = catalog.FindBestMatch("bush_0");
            var rng = new System.Random(plan.seed);

            GameObject wallPrefab = wallEntry != null ? AssetDatabase.LoadAssetAtPath<GameObject>(wallEntry.prefabPath) : null;
            GameObject rock07Prefab = rock07 != null ? AssetDatabase.LoadAssetAtPath<GameObject>(rock07.prefabPath) : null;
            GameObject rock09Prefab = rock09 != null ? AssetDatabase.LoadAssetAtPath<GameObject>(rock09.prefabPath) : null;
            GameObject bushPrefab = bush0 != null ? AssetDatabase.LoadAssetAtPath<GameObject>(bush0.prefabPath) : null;

            for (int gz = 1; gz < plan.depth - 1; gz++)
            for (int gx = 1; gx < plan.width - 1; gx++)
            {
                int lvl = plan.GetLevel(gx, gz);
                char surf = plan.GetSurface(gx, gz);
                if (lvl < 2 || surf != 'G') continue;

                int southLvl = plan.GetLevel(gx, gz - 1);
                char southSurf = plan.GetSurface(gx, gz - 1);

                // Keep organic mossy rocks along elevated courtyard edges (zero pale unbaked lego wall blocks)
                if (southLvl < lvl && southSurf != 'S')
                {
                    bool nearGate = gx >= 7 && gx <= 8 && gz == 9;
                    bool nearStairs = (gx >= 6 && gx <= 9 && gz == 8);
                    if (!nearGate && !nearStairs && rng.NextDouble() < 0.36)
                    {
                        // Natural mossy rocks along organic cliff edges instead of rigid blocks
                        var rEntry = rng.NextDouble() > 0.5 ? rock07 : rock09;
                        var rPrefab = rEntry == rock07 ? rock07Prefab : rock09Prefab;
                        if (rPrefab != null && rEntry != null)
                        {
                            Vector3 pos = plan.GridToWorld(gx + (float)(rng.NextDouble() * 0.4 - 0.2), gz - 0.28f, lvl);
                            var rk = PrefabUtility.InstantiatePrefab(rPrefab, scene) as GameObject;
                            if (rk)
                            {
                                float sc = Mathf.Lerp(0.65f, 0.95f, (float)rng.NextDouble());
                                rk.name = $"LedgeRock_{gx}_{gz}";
                                rk.transform.SetParent(parent, true);
                                rk.transform.rotation = Quaternion.Euler(0f, (float)rng.NextDouble() * 360f, 0f);
                                rk.transform.localScale = Vector3.one * sc;
                                rk.transform.position = pos;
                                GroundInstanceToTerrain(rk, plan, geometryRoot, false, false, 0.16f);
                                EnsureShadowSettings(rk);
                            }
                        }
                    }
                }

                if (gz == 15 && gx == 2 && bushPrefab)
                {
                    Vector3 bp = plan.GridToWorld(gx, gz, lvl);
                    var b = PrefabUtility.InstantiatePrefab(bushPrefab, scene) as GameObject;
                    if (b)
                    {
                        b.name = $"BgBush_{gx}_{gz}";
                        b.transform.SetParent(parent, true);
                        b.transform.rotation = Quaternion.Euler(0f, (float)rng.NextDouble() * 360f, 0f);
                        b.transform.position = bp;
                        GroundInstanceToTerrain(b, plan, geometryRoot, false, false, 0.06f);
                        EnsureShadowSettings(b);
                    }
                }
            }

            // Tuck small mossy cheek boulders along left & right outer shoulders of every contiguous 'S' stair run
            for (int gz = 0; gz < plan.depth; gz++)
            {
                int gx = 0;
                while (gx < plan.width)
                {
                    if (plan.GetSurface(gx, gz) != 'S') { gx++; continue; }
                    int gxStart = gx;
                    while (gx + 1 < plan.width && plan.GetSurface(gx + 1, gz) == 'S') gx++;
                    int gxEnd = gx;

                    for (int stepRow = 0; stepRow < 2; stepRow++)
                    {
                        float fz = gz - 0.15f + stepRow * 0.55f;
                        foreach (float fx in new[] { gxStart - 0.48f, gxEnd + 0.48f })
                        {
                            var rEntry = ((gxStart + stepRow + (int)fx) & 1) == 0 ? rock07 : rock09;
                            var rPrefab = rEntry == rock07 ? rock07Prefab : rock09Prefab;
                            if (rPrefab == null || rEntry == null) continue;
                            var rk = PrefabUtility.InstantiatePrefab(rPrefab, scene) as GameObject;
                            if (!rk) continue;
                            Vector3 wp = plan.GridToWorld(fx, fz);
                            float sc = Mathf.Lerp(0.38f, 0.52f, (float)rng.NextDouble());
                            rk.name = $"StairCheekRock_{gxStart}_{gz}_{stepRow}";
                            rk.transform.SetParent(parent, true);
                            rk.transform.rotation = Quaternion.Euler(0f, (float)rng.NextDouble() * 360f, 0f);
                            rk.transform.localScale = Vector3.one * sc;
                            rk.transform.position = wp;
                            GroundInstanceToTerrain(rk, plan, geometryRoot, false, false, 0.14f);
                            EnsureShadowSettings(rk);
                        }
                    }
                    gx++;
                }
            }
        }

        static Transform SpawnRealProtagonist(GridRoomPlan plan, Transform parent, Transform geometryRoot)
        {
            string id = EchoBuilder.PlayerId;
            string dir = $"Assets/Echo/Characters/{id}";
            var ctrl = AssetDatabase.LoadAssetAtPath<UnityEditor.Animations.AnimatorController>($"{dir}/{id}.controller");
            if (!ctrl)
            {
                Debug.LogWarning($"[GridRoom] Protagonist controller not found at {dir}/{id}.controller");
                return null;
            }

            float cs = GridRoomPlan.CellSize;
            float halfX = plan.width * cs * 0.5f;
            float maxZ = plan.depth * cs;

            // Spawn protagonist cleanly on the main courtyard dirt path between Hero Cottage and right-hand terraced meadow
            Vector3 spawnPos = plan.GridToWorld(12.0f, 5.2f);
            spawnPos.y = SampleRoomGroundY(plan, geometryRoot, spawnPos.x, spawnPos.z);

            var go = new GameObject(id);
            go.transform.SetParent(parent, false);
            go.transform.position = spawnPos;

            var spriteMat = AssetDatabase.LoadAssetAtPath<Material>("Assets/Echo/SpriteMat.mat");
            if (!spriteMat)
            {
                var sh = Shader.Find("Echo/SpriteLit") ?? Shader.Find("Sprites/Default");
                spriteMat = new Material(sh) { name = "Room01_SpriteMat" };
                AssetDatabase.CreateAsset(spriteMat, "Assets/Valley/Pcg/Rooms/Room01_SpriteMat.mat");
            }

            var holder = new GameObject("sprite");
            holder.transform.SetParent(go.transform, false);
            var sr = holder.AddComponent<SpriteRenderer>();
            sr.sharedMaterial = spriteMat;
            sr.shadowCastingMode = ShadowCastingMode.On;

            string fullDir = Path.GetFullPath(dir);
            string idle = Directory.GetFiles(fullDir, "idle_s.png").FirstOrDefault()
                       ?? Directory.GetFiles(fullDir, "walk_s.png").FirstOrDefault();
            if (!string.IsNullOrEmpty(idle))
            {
                string relIdle = dir + "/" + Path.GetFileName(idle);
                sr.sprite = AssetDatabase.LoadAllAssetsAtPath(relIdle).OfType<Sprite>().OrderBy(s => s.name).FirstOrDefault();
            }

            float targetHeight = LoadCharacterHeight(id, 1.75f);
            var pngFiles = Directory.GetFiles(fullDir, "*.png")
                .Where(p => !p.EndsWith("_n.png", StringComparison.OrdinalIgnoreCase))
                .ToArray();
            var kh = holder.AddComponent<EchoKeepHeight>();
            kh.target = targetHeight;
            kh.clips = pngFiles.Select(p => AssetDatabase.LoadAssetAtPath<Texture2D>(dir + "/" + Path.GetFileName(p))).ToArray();
            kh.heightPx = pngFiles.Select(MeasureOpaqueHeightPx).ToArray();
            kh.refPx = EchoBuilder.StandingPx(kh);

            float scale = targetHeight / Mathf.Max(0.5f, sr.sprite ? sr.sprite.bounds.size.y : 3f);
            if (sr.sprite)
            {
                int k = Array.IndexOf(kh.clips, sr.sprite.texture);
                if (k >= 0 && kh.heightPx[k] > 0f)
                    scale = targetHeight / (kh.heightPx[k] / 32f);
            }
            holder.transform.localScale = Vector3.one * scale;
            holder.AddComponent<EchoBillboard>();
            holder.AddComponent<Animator>().runtimeAnimatorController = ctrl;

            var player = go.AddComponent<EchoPlayer>();
            player.useRoomColliderGround = true;
            player.roomWalkRect = new Vector4(-halfX + 4.5f, halfX - 4.5f, 6.5f, maxZ - 4.0f);

            // SpriteRenderer already casts a crisp real-time directional shadow onto the ground & stairs.
            return go.transform;
        }

        [Serializable]
        struct CharHeightRow { public string id; public float height; }
        [Serializable]
        struct CharHeightList { public CharHeightRow[] items; }


        static void PlaceHd2dRoomTrees(
            GridRoomPlan plan,
            Transform fgParent,
            Transform midParent,
            Transform bgParent,
            Transform geometryRoot)
        {
            int seq = 0;
            void AddTree(string species, float wx, float wz, float scale, Transform parent, bool fgBokeh = false, bool mirror = false)
            {
                float wy = SampleRoomGroundY(plan, geometryRoot, wx, wz);
                string suffix = fgBokeh ? $"FgBokeh_{seq++}" : $"{seq++}";
                var go = new GameObject($"RoomTree_{species}_{suffix}");
                go.transform.SetParent(parent, false);
                go.transform.position = new Vector3(wx, wy, wz);
                go.transform.localScale = new Vector3(mirror ? -scale : scale, scale, scale);
            }

            // 1. Iconic tall hero spruce standing behind the cottage right gable
            AddTree("pine", -8.8f, 17.6f, 1.18f, midParent, mirror: false);
            AddTree("pine", -17.6f, 16.5f, 1.08f, midParent, mirror: true);

            // 2. Dense left & northwest forest enclosing the cottage backdrop
            AddTree("pine",  -20.5f,  7.8f, 1.04f, midParent);
            AddTree("cedar", -23.0f, 11.4f, 1.06f, bgParent);
            AddTree("pine",  -19.8f, 13.8f, 1.12f, midParent, mirror: true);
            AddTree("pine",  -23.8f, 17.2f, 1.14f, bgParent);
            AddTree("oak",   -17.8f, 19.6f, 0.98f, midParent);
            AddTree("pine",  -21.5f, 22.8f, 1.16f, bgParent);
            AddTree("cedar", -17.5f, 25.0f, 1.08f, bgParent, mirror: true);
            AddTree("pine",  -24.2f, 27.6f, 1.20f, bgParent);
            AddTree("maple", -14.2f, 23.2f, 0.96f, bgParent);
            AddTree("pine",  -19.6f, 30.8f, 1.18f, bgParent);
            AddTree("pine",  -14.8f, 31.4f, 1.10f, bgParent, mirror: true);
            AddTree("cedar", -11.5f, 28.6f, 1.04f, bgParent);

            // 3. Upper-right Level 2 oak ridge + far-right pines
            AddTree("oak",   11.2f, 23.0f, 0.98f, midParent);
            AddTree("oak",   15.6f, 24.4f, 1.10f, midParent, mirror: true);
            AddTree("oak",   20.4f, 22.6f, 1.04f, midParent);
            AddTree("maple", 18.8f, 28.5f, 0.98f, bgParent);
            AddTree("oak",   13.8f, 29.8f, 0.96f, bgParent, mirror: true);
            AddTree("pine",  23.4f, 18.0f, 1.06f, midParent);
            AddTree("cedar", 24.2f, 23.6f, 1.10f, bgParent);
            AddTree("pine",  23.4f, 29.8f, 1.14f, bgParent, mirror: true);

            // 4. Upper horizon treeline sealing 100% of the far glade horizon
            var rng = new System.Random(plan.seed + 909);
            for (int i = 0; i < 28; i++)
            {
                float t = i / 27f;
                float wx = Mathf.Lerp(-33.5f, 33.5f, t) + ((float)rng.NextDouble() - 0.5f) * 1.4f;
                bool gladeGap = Mathf.Abs(wx + 1.5f) < 3.6f && i % 2 == 0;
                float wz = (gladeGap ? 47.0f : 36.2f) + (i % 3) * 4.8f + (float)rng.NextDouble() * 3.5f;
                double r = rng.NextDouble();
                string sp = r < 0.48 ? "pine" : (r < 0.78 ? "cedar" : (r < 0.90 ? "oak" : "birch"));
                float sc = Mathf.Lerp(0.95f, 1.24f, (float)rng.NextDouble());
                AddTree(sp, wx, wz, sc, bgParent, mirror: (i & 1) == 1);
            }

            // 5. Foreground bottom-left & bottom-right bokeh framing pines visible in camera lower corners
            foreach (var seed in FrameSeeds)
                AddTree(seed.species, seed.x, seed.z, seed.scale, fgParent, fgBokeh: true, mirror: seed.species == "cedar");

            // 6. Woodland & terrace shrubs softening cliff bases, stair flanks & garden yard
            (float x, float z, float s)[] shrubs =
            {
                (-17.8f, 12.2f, 0.52f), (-16.2f, 15.8f, 0.48f), (-8.6f, 17.6f, 0.52f),
                (-6.8f, 14.6f, 0.46f),  (-4.2f, 18.0f, 0.48f),  ( 1.2f, 18.0f, 0.48f),
                ( 6.2f, 17.6f, 0.50f),  ( 9.5f, 17.4f, 0.50f),  (12.2f, 22.0f, 0.56f),
                (16.0f, 22.8f, 0.58f),  (20.6f, 21.2f, 0.56f),  (22.2f, 15.8f, 0.52f),
                (18.6f,  5.6f, 0.50f),  (14.5f,  3.2f, 0.48f),  (-11.2f, 7.8f, 0.46f),
                (-2.2f, 22.8f, 0.52f),  (-9.5f, 22.4f, 0.54f),  ( 7.6f, 23.6f, 0.54f),
                (-14.2f, 8.6f, 0.46f),  (-6.2f, 12.9f, 0.45f),  (-4.8f, 13.0f, 0.45f),
                (-2.76f, 17.36f, .61f), (.73f, 16.69f, .54f), (15.88f, 16.58f, .64f),
            };
            foreach (var sh in shrubs)
                AddTree("shrub", sh.x, sh.z, sh.s, midParent, mirror: (seq & 1) == 0);
        }

        static void ActivateHd2dTrees(Transform lightingParent)
        {
            if (!lightingParent) return;
            var hostGo = new GameObject("Hd2dTreesHost");
            hostGo.transform.SetParent(lightingParent, false);
            var hd2d = hostGo.AddComponent<EchoHd2dTrees>();
            hd2d.spawnCuratedValleyShowcase = false;
            hd2d.previewInEditMode = true;
            hd2d.RebuildImmediate(isPreview: true);
            hd2d.SyncBillboardNow();
        }

        static void EnsureShadowSettings(GameObject inst)
        {
            foreach (var mr in inst.GetComponentsInChildren<MeshRenderer>(true))
            {
                mr.shadowCastingMode = ShadowCastingMode.On;
                mr.receiveShadows = true;
            }
        }

        static void ApplyFoliageCutoutOverrides(GameObject inst)
        {
            if (!AssetDatabase.IsValidFolder(MatOverridesDir))
                AssetDatabase.CreateFolder("Assets/Valley/Pcg/Rooms", "MatOverrides");

            const string leafPath = "Assets/Valley/Pcg/Rooms/Ot2Foliage/ot2_leaf_cluster.png";
            const string firPath = "Assets/Valley/Pcg/Rooms/Ot2Foliage/ot2_fir_spray.png";
            ConfigureCutoutTex(leafPath);
            ConfigureCutoutTex(firPath);
            var leafTex = AssetDatabase.LoadAssetAtPath<Texture2D>(leafPath);
            var firTex = AssetDatabase.LoadAssetAtPath<Texture2D>(firPath);
            if (!leafTex && !firTex) return;

            foreach (var mr in inst.GetComponentsInChildren<MeshRenderer>(true))
            {
                var shared = mr.sharedMaterials;
                bool changed = false;
                for (int i = 0; i < shared.Length; i++)
                {
                    var src = shared[i];
                    if (!src || !src.shader || src.shader.name != "Echo/Foliage") continue;

                    bool isFir = src.name.IndexOf("fir", StringComparison.OrdinalIgnoreCase) >= 0
                              || inst.name.IndexOf("pine", StringComparison.OrdinalIgnoreCase) >= 0;
                    string tag = isFir ? "fir" : "leaf";
                    string safeName = string.Join("_", src.name.Split(Path.GetInvalidFileNameChars()));
                    string ovPath = $"{MatOverridesDir}/{safeName}_ot2_{tag}.mat";
                    var ov = AssetDatabase.LoadAssetAtPath<Material>(ovPath);
                    if (!ov || ov.shader != src.shader)
                    {
                        ov = new Material(src) { name = $"{safeName}_ot2_{tag}" };
                        ov = EchoBuilder.SaveOrReplaceAsset(ov, ovPath);
                    }
                    var tex = isFir ? (firTex ?? leafTex) : (leafTex ?? firTex);
                    if (ov.HasProperty("_MainTex") && tex) ov.SetTexture("_MainTex", tex);
                    if (ov.HasProperty("_Tint"))
                        ov.SetColor("_Tint", isFir ? new Color(0.68f, 0.76f, 0.60f, 1f) : new Color(0.56f, 0.66f, 0.46f, 1f));
                    EditorUtility.SetDirty(ov);
                    shared[i] = ov;
                    changed = true;
                }
                if (changed) mr.sharedMaterials = shared;
            }
        }

        static void ConfigureCutoutTex(string path)
        {
            var ti = AssetImporter.GetAtPath(path) as TextureImporter;
            if (!ti) return;
            if (!ti.alphaIsTransparency || ti.filterMode != FilterMode.Point)
            {
                ti.alphaIsTransparency = true;
                ti.filterMode = FilterMode.Point;
                ti.wrapMode = TextureWrapMode.Clamp;
                ti.mipmapEnabled = true;
                ti.textureCompression = TextureImporterCompression.Uncompressed;
                ti.SaveAndReimport();
            }
        }

        static void ApplyWeatheredMaterialOverrides(GameObject inst, float mul, Color tint, string tag)
        {
            if (!AssetDatabase.IsValidFolder(MatOverridesDir))
                AssetDatabase.CreateFolder("Assets/Valley/Pcg/Rooms", "MatOverrides");

            foreach (var mr in inst.GetComponentsInChildren<MeshRenderer>(true))
            {
                var shared = mr.sharedMaterials;
                bool changed = false;
                for (int i = 0; i < shared.Length; i++)
                {
                    var src = shared[i];
                    if (!src) continue;
                    if (src.HasProperty("_Cutoff")) continue; // preserve foliage cutouts

                    string safeName = string.Join("_", src.name.Split(Path.GetInvalidFileNameChars()));
                    string overridePath = $"{MatOverridesDir}/{safeName}_{tag}.mat";

                    // An authored atlas owns its roof, facade and roughness settings.
                    // Match the embedded texture before reusing an unnamed GLB slot.
                    var authored = AssetDatabase.LoadAssetAtPath<Material>(overridePath);
                    if (authored && authored.shader.name == "Echo/BuildingAtlasLit")
                    {
                        if (!src.HasProperty("baseColorTexture") ||
                            src.GetTexture("baseColorTexture") != authored.GetTexture("baseColorTexture"))
                            throw new InvalidOperationException($"Building atlas mismatch at {overridePath}");
                        shared[i] = authored;
                        changed = true;
                        continue;
                    }

                    var ov = new Material(src) { name = $"{safeName}_{tag}" };
                    Color factor = new Color(tint.r * mul, tint.g * mul, tint.b * mul, 1f);
                    if (ov.HasProperty("_BaseColor"))
                    {
                        Color c = src.GetColor("_BaseColor");
                        ov.SetColor("_BaseColor", new Color(c.r * factor.r, c.g * factor.g, c.b * factor.b, c.a));
                    }
                    if (ov.HasProperty("_Color"))
                    {
                        Color c = src.GetColor("_Color");
                        ov.SetColor("_Color", new Color(c.r * factor.r, c.g * factor.g, c.b * factor.b, c.a));
                    }
                    if (ov.HasProperty("baseColorFactor"))
                    {
                        Color c = src.GetColor("baseColorFactor");
                        ov.SetColor("baseColorFactor", new Color(c.r * factor.r, c.g * factor.g, c.b * factor.b, c.a));
                    }
                    if (ov.HasProperty("_Smoothness"))
                        ov.SetFloat("_Smoothness", Mathf.Min(src.GetFloat("_Smoothness"), 0.12f));
                    if (ov.HasProperty("roughnessFactor"))
                        ov.SetFloat("roughnessFactor", Mathf.Max(src.GetFloat("roughnessFactor"), 0.90f));
                    ov = EchoBuilder.SaveOrReplaceAsset(ov, overridePath);
                    EditorUtility.SetDirty(ov);
                    shared[i] = ov;
                    changed = true;
                }
                if (changed) mr.sharedMaterials = shared;
            }
        }

    }
}
