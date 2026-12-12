using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace EchoDemo
{
    /// <summary>
    /// Route B + C (§627–§633): 1.75x Grand Valley Expansion (630x630m world) + Blender 3D Multi-Tier Terraces
    /// (VillageTerraces_OT2.glb + EasternTerraces_OT2.glb) with custom per-pixel Splat & Triplanar shader
    /// (Echo/TerraceSplatLit) and 1:1 bidirectional Blender override JSON support (Resources/EchoStage/valley_layout_overrides).
    /// </summary>
    public class EchoTerraceScene : MonoBehaviour
    {
        public const float MapScale = 1.75f;

        Terrain terrain;
        TerrainData origTd;
        TerrainData runtimeTd;
        Vector3 origTerrainPos;
        Vector3 origTerrainSize;
        bool isEditorBake;
        Transform mountParent;

        [System.Serializable]
        public class OverrideEntry { public string n; public float x, y, z, yaw; }
        [System.Serializable]
        class OverrideList { public OverrideEntry[] items; }

        public static void Boot()
        {
            if (EchoValleySceneManifest.IsAnyLoadedValleyBaked()) return;
            if (UnityEngine.SceneManagement.SceneManager.GetActiveScene().name == "FxLab") return;
            if (System.Array.IndexOf(System.Environment.GetCommandLineArgs(), "-noblen") >= 0) return;
            var ter = EchoTerrain.T;
            if (!ter || !ter.terrainData) return;
            var host = new GameObject("EchoTerraceScene").AddComponent<EchoTerraceScene>();
            host.Build(ter);
        }

#if UNITY_EDITOR
        /// <summary>Synchronous Editor bake entry point for EchoValleyBaker. Expands terrain &amp; snaps village only on first bake (!alreadyScaled);
        /// always mounts fresh VillageTerraces_OT2, EasternTerraces_OT2 &amp; OT2_ScenicRocks under worldGenRoot.</summary>
        public static void BakeInEditor(Terrain ter, Transform worldGenRoot, bool alreadyScaled)
        {
            if (!ter || !ter.terrainData) return;
            var hostGo = new GameObject("EchoTerraceScene_BakeTemp");
            var host = hostGo.AddComponent<EchoTerraceScene>();
            host.isEditorBake = true;
            host.mountParent = worldGenRoot;
            host.terrain = ter;
            host.origTd = ter.terrainData;
            host.origTerrainPos = ter.transform.position;
            host.origTerrainSize = ter.terrainData.size;

            if (!alreadyScaled)
            {
                var td = ter.terrainData;
                td.size = new Vector3(host.origTerrainSize.x * MapScale, host.origTerrainSize.y, host.origTerrainSize.z * MapScale);
                ter.transform.position = new Vector3(host.origTerrainPos.x * MapScale, host.origTerrainPos.y, host.origTerrainPos.z * MapScale);

                Vector3 tPos = ter.transform.position;
                Vector3 tSize = td.size;
                int hRes = td.heightmapResolution;
                float[,] hs = td.GetHeights(0, 0, hRes, hRes);
                for (int j = 0; j < hRes; j++)
                {
                    float z = tPos.z + j * tSize.z / (hRes - 1);
                    for (int i = 0; i < hRes; i++)
                    {
                        float x = tPos.x + i * tSize.x / (hRes - 1);
                        float y0 = tPos.y + hs[j, i] * tSize.y;
                        float y1 = y0 + OuterDeltaH(x, z);
                        hs[j, i] = Mathf.Clamp01((y1 - tPos.y) / tSize.y);
                    }
                }
                td.SetHeights(0, 0, hs);
                var tc = ter.GetComponent<TerrainCollider>();
                if (tc) tc.terrainData = td;
            }

            EchoTerrain.RefreshActiveTerrain();
            host.MountBlenderTerraces();
            Physics.SyncTransforms();

            if (!alreadyScaled)
            {
                host.SnapAndCompactVillage();
                Physics.SyncTransforms();
            }

            host.ScatterExtraScenicRocks();
            Physics.SyncTransforms();

            DestroyImmediate(hostGo);
        }
#endif

        static float SS(float a, float b, float x) => Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(Mathf.InverseLerp(a, b, x)));

        static float SS2(float a, float b, float x)
        {
            float t = Mathf.Clamp01(Mathf.InverseLerp(a, b, x));
            return t * t * t * (t * (t * 6f - 15f) + 10f);
        }

        /// <summary>True when world (x, z) lies inside either 1.75x sculpted Blender 3D mesh footprint.</summary>
        public static bool InTerraceRegion(float x, float z)
        {
            bool inWestNorth = x >= -84.0f && x <= 32.5f && z >= -70.0f && z <= 89.5f && !(x > 20.25f && z < 59.45f);
            bool inEast = x >= 46.5f && x <= 105.0f && z >= -129.5f && z <= 42.0f;
            return inWestNorth || inEast;
        }

        /// <summary>True when world (x, z) lies inside any of the 9 stone staircase chutes (+ cheek wall clearance).</summary>
        public static bool IsStairChute(float x, float z)
        {
            if (x > -10.3f && x < -0.5f && z > 12.5f && z < 28.2f) return true;   // S1 Grand Chapel Stairs
            if (x > -25.5f && x < -18.5f && z > 21.8f && z < 29.0f) return true;  // S1w West-to-Chapel Stairs
            if (x > -20.5f && x < -10.0f && z > -41.5f && z < -33.7f) return true;// S2 SW Cottage Stairs + foot apron
            if (x > -18.6f && x < -8.5f && z > -8.6f && z < -2.0f) return true;   // S2b Mid-Village Bakery Street Stairs
            if (x > -14.4f && x < -6.6f && z > 53.5f && z < 63.4f) return true;   // S3 Upper Shrine Stairs
            if (x > -64.1f && x < -54.9f && z > 30.2f && z < 39.0f) return true;  // S4 Guild Stairs
            if (x > -72.8f && x < -65.4f && z > -69.2f && z < -60.4f) return true;// S5 Windmill Stairs
            if (x > 57.0f && x < 67.8f && z > -113.0f && z < -104.0f) return true;// S6 East Temple Stairs
            if (x > -50.6f && x < -45.4f && z > -7.2f && z < -1.8f) return true;  // S7 Watchtower Bastion Stairs
            return false;
        }

        /// <summary>Keeps EchoGrass tufts off all 9 staircase chutes, stone promontory & central cobbled plazas / shrines in 1.75x world.</summary>
        public static bool ShouldClearGrass(float x, float z)
        {
            if (IsStairChute(x, z)) return true;
            if (x > -16.8f && x < -12.4f && z > -21.5f && z < -13.2f) return true;// West Overlook Promontory Stone Deck
            if (x * x + z * z < 11.8f * 11.8f) return true;                       // Expanded Central Plaza
            if (x > -9.5f && x < 7.8f && z > 26.0f && z < 47.0f) return true;     // Chapel Forecourt
            if (x > -25.8f && x < -18.5f && z > 28.0f && z < 37.0f) return true;  // Well Cobble Court
            if (x > -13.0f && x < 1.0f && z > 63.0f && z < 75.5f) return true;    // North Shrine Court
            if (x > 66.5f && x < 88.5f && z > -118.0f && z < -83.0f) return true; // Eastern Temple Court
            return false;
        }

        /// <summary>Seamless terrain height delta outside the 1.75x Blender 3D mesh shells (630x630m Valley).</summary>
        public static float OuterDeltaH(float x, float z)
        {
            float eastCutoffX = z < 59.5f ? (1f - SS2(15.2f, 19.9f, x)) : (1f - SS2(27.3f, 32.0f, x));
            if (z >= 57.5f && x > 18.0f) eastCutoffX *= SS2(58.0f, 63.0f, z);
            float inW = SS2(-83.6f, -78.5f, x) * eastCutoffX * SS2(-69.6f, -64.5f, z) * (1f - SS2(84.8f, 89.2f, z));
            float inE = SS2(46.6f, 51.8f, x) * (1f - SS2(100.0f, 104.6f, x)) * SS2(-128.8f, -123.5f, z) * (1f - SS2(36.8f, 41.6f, z));
            float depress = -0.95f * Mathf.Clamp01(inW + inE);

            float passX = SS2(-21.5f * MapScale, -16.5f * MapScale, x) * (1f - SS2(2.5f * MapScale, 6.5f * MapScale, x));
            float northPass = 4.85f * SS2(46.0f * MapScale, 50.5f * MapScale, z) * (1f - Mathf.Clamp01(inW + inE)) * passX;
            float backHill = SS2(49.5f * MapScale, 70.0f * MapScale, z) * 12.5f;
            float sideFlank = SS2(58f * MapScale, 88f * MapScale, Mathf.Abs(x)) * SS2(10f * MapScale, 44f * MapScale, z) * 11.0f;

            return depress + Mathf.Max(northPass, backHill) + sideFlank;
        }

        /// <summary>Original pre-depress ground height at 1.75x world (x, z).</summary>
        float OrigGround(float x175, float z175)
        {
            if (!terrain || !origTd) return EchoTerrain.Ground(x175, z175);
            float ox = x175 / MapScale, oz = z175 / MapScale;
            return origTd.GetInterpolatedHeight((ox - origTerrainPos.x) / origTerrainSize.x, (oz - origTerrainPos.z) / origTerrainSize.z) + origTerrainPos.y;
        }

        void Build(Terrain ter)
        {
            terrain = ter;
            origTd = ter.terrainData;
            origTerrainPos = ter.transform.position;
            origTerrainSize = origTd.size;

            // Expand ValleyTerrain footprint 1.75x (360m -> 630m) while keeping terrainLayers tileSize in world metres!
            runtimeTd = Instantiate(origTd);
            runtimeTd.name = origTd.name + " (630m Valley)";
            runtimeTd.size = new Vector3(origTerrainSize.x * MapScale, origTerrainSize.y, origTerrainSize.z * MapScale);
            ter.transform.position = new Vector3(origTerrainPos.x * MapScale, origTerrainPos.y, origTerrainPos.z * MapScale);
            ter.terrainData = runtimeTd;

            Vector3 tPos = ter.transform.position;
            Vector3 tSize = runtimeTd.size;
            int hRes = runtimeTd.heightmapResolution;
            float[,] hs = runtimeTd.GetHeights(0, 0, hRes, hRes);
            for (int j = 0; j < hRes; j++)
            {
                float z = tPos.z + j * tSize.z / (hRes - 1);
                for (int i = 0; i < hRes; i++)
                {
                    float x = tPos.x + i * tSize.x / (hRes - 1);
                    float y0 = tPos.y + hs[j, i] * tSize.y;
                    float y1 = y0 + OuterDeltaH(x, z);
                    hs[j, i] = Mathf.Clamp01((y1 - tPos.y) / tSize.y);
                }
            }
            runtimeTd.SetHeights(0, 0, hs);
            var tc = ter.GetComponent<TerrainCollider>();
            if (tc) tc.terrainData = runtimeTd;

            if (RenderSettings.fog) RenderSettings.fogDensity = Mathf.Min(RenderSettings.fogDensity, 0.0012f);

            MountBlenderTerraces();
            Physics.SyncTransforms();

            SnapAndCompactVillage();
            Physics.SyncTransforms();

            ScatterExtraScenicRocks();
            Physics.SyncTransforms();
        }

        void MountBlenderTerraces()
        {
            Texture2D LoadTex(string p)
            {
                var t = Resources.Load<Texture2D>(p);
                if (t) EchoGroundTiles.Smooth(t);
                return t;
            }

            var splatSh = Shader.Find("Echo/TerraceSplatLit");
            var stoneSh = Shader.Find("Echo/TerraceStoneLit");
            var urpLit = Shader.Find("Universal Render Pipeline/Lit");

            Material matSplat;
            if (splatSh)
            {
                matSplat = new Material(splatSh) { name = "OT2_TerraceSplat" };
                matSplat.SetTexture("_GrassMap",   LoadTex("EchoGround/grass_d"));
                matSplat.SetTexture("_GrassBump",  LoadTex("EchoGround/grass_n"));
                matSplat.SetTexture("_CobbleMap",  LoadTex("EchoGround/cobble_d"));
                matSplat.SetTexture("_CobbleBump", LoadTex("EchoGround/cobble_n"));
                matSplat.SetTexture("_DirtMap",    LoadTex("EchoGround/dirt_d"));
                matSplat.SetTexture("_DirtBump",   LoadTex("EchoGround/dirt_n"));
                matSplat.SetTexture("_SoilMap",    LoadTex("EchoGround/moss_d"));
                matSplat.SetTexture("_SoilBump",   LoadTex("EchoGround/moss_n"));
                matSplat.SetTexture("_TempleMap",  LoadTex("EchoGround/temple_stone_d"));
                matSplat.SetTexture("_TempleBump", LoadTex("EchoGround/temple_stone_n"));
                matSplat.SetTexture("_CliffMap",   LoadTex("EchoGround/mountain_rock_d"));
                matSplat.SetTexture("_CliffBump",  LoadTex("EchoGround/boulder_n"));
                matSplat.SetTexture("_BoulderMap",  LoadTex("EchoGround/mountain_rock_d"));
                matSplat.SetTexture("_BoulderBump", LoadTex("EchoGround/boulder_n"));
                matSplat.SetFloat("_BumpStrength", 1.0f);
                matSplat.SetFloat("_CliffBumpStrength", 0.50f);
            }
            else
            {
                Debug.LogWarning("[TerraceScene] Echo/TerraceSplatLit shader missing");
                matSplat = new Material(urpLit) { name = "OT2_TerraceSplatFallback" };
                matSplat.SetTexture("_BaseMap", LoadTex("EchoGround/grass_d"));
                matSplat.SetFloat("_Smoothness", 0f);
                matSplat.SetFloat("_SpecularHighlights", 0f);
                matSplat.SetFloat("_EnvironmentReflections", 0f);
            }

            Material MakeStoneLit(string name, string dPath, string nPath, float bumpScale, Color tint, float cavity, float bevelLift)
            {
                var td = LoadTex(dPath);
                var tn = LoadTex(nPath);
                if (stoneSh)
                {
                    var mat = new Material(stoneSh) { name = name };
                    if (td) mat.SetTexture("_MainTex", td);
                    if (tn) mat.SetTexture("_BumpMap", tn);
                    mat.SetColor("_Color", tint);
                    mat.SetFloat("_BumpScale", bumpScale);
                    mat.SetFloat("_DetailBump", 0.30f);
                    mat.SetFloat("_Cavity", cavity);
                    mat.SetFloat("_BevelLift", bevelLift);
                    return mat;
                }
                var fb = new Material(urpLit) { name = name };
                if (td) fb.SetTexture("_BaseMap", td);
                if (tn) { fb.SetTexture("_BumpMap", tn); fb.SetFloat("_BumpScale", bumpScale); fb.EnableKeyword("_NORMALMAP"); }
                fb.SetColor("_BaseColor", tint);
                fb.SetFloat("_Smoothness", 0f);
                fb.SetFloat("_Metallic", 0f);
                fb.SetFloat("_SpecularHighlights", 0f);
                fb.SetFloat("_EnvironmentReflections", 0f);
                return fb;
            }

            var matStone       = MakeStoneLit("OT2_WallStone",   "EchoGround/wall_stone_d",      "EchoGround/wall_stone_n",      1.25f, new Color(0.95f, 0.93f, 0.90f, 1f), 0.22f, 0.04f);
            var matStairStep   = MakeStoneLit("OT2_StairStep",   "EchoGround/steps_flagstone_d", "EchoGround/steps_flagstone_n", 1.35f, new Color(0.98f, 0.96f, 0.94f, 1f), 0.22f, 0.05f);
            var matTempleStair = MakeStoneLit("OT2_TempleStair", "EchoGround/temple_stone_d",    "EchoGround/temple_stone_n",    1.30f, new Color(0.94f, 0.96f, 0.94f, 1f), 0.24f, 0.04f);

            string[] resPaths = { "EchoStage/VillageTerraces_OT2", "EchoStage/EasternTerraces_OT2" };
            int mountedCount = 0;
            foreach (var rp in resPaths)
            {
                var prefab = Resources.Load<GameObject>(rp);
                if (!prefab) { Debug.LogWarning("[TerraceScene] missing Resources/" + rp); continue; }

                var inst = Instantiate(prefab, mountParent ? mountParent : transform);
                inst.name = prefab.name + "_Runtime";
                inst.transform.SetPositionAndRotation(Vector3.zero, Quaternion.Euler(0f, 180f, 0f));

                foreach (var mr in inst.GetComponentsInChildren<MeshRenderer>(true))
                {
                    bool isWalk = mr.name.Contains("GroundAndStairs");
                    mr.gameObject.layer = isWalk ? EchoTerrain.WalkLayer : 8;
                    mr.shadowCastingMode = ShadowCastingMode.On;
                    mr.receiveShadows = true;

                    var srcMats = mr.sharedMaterials;
                    var newMats = new Material[srcMats.Length];
                    for (int i = 0; i < srcMats.Length; i++)
                    {
                        string mn = srcMats[i] ? srcMats[i].name : "";
                        if (mn.Contains("StairStep")) newMats[i] = matStairStep;
                        else if (mn.Contains("TempleStair")) newMats[i] = matTempleStair;
                        else if (mn.Contains("WallStone")) newMats[i] = matStone;
                        else newMats[i] = matSplat;
                    }
                    mr.sharedMaterials = newMats;

                    var mf = mr.GetComponent<MeshFilter>();
                    if (mf && mf.sharedMesh)
                    {
                        if (mf.sharedMesh.tangents == null || mf.sharedMesh.tangents.Length == 0)
                        {
                            var copy = Instantiate(mf.sharedMesh);
                            copy.RecalculateTangents();
                            mf.sharedMesh = copy;
                        }
                        if (!mr.GetComponent<MeshCollider>())
                            mr.gameObject.AddComponent<MeshCollider>().sharedMesh = mf.sharedMesh;
                    }
                }
                mountedCount++;
            }
            Debug.Log($"[TerraceScene] 630x630m 1.75x Grand Valley: Mounted {mountedCount} Blender GLBs");
        }

        Dictionary<string, OverrideEntry> LoadOverrides()
        {
            var dict = new Dictionary<string, OverrideEntry>();
            var ta = Resources.Load<TextAsset>("EchoStage/valley_layout_overrides");
            if (!ta || string.IsNullOrEmpty(ta.text)) return dict;
            try
            {
                var ol = JsonUtility.FromJson<OverrideList>(ta.text);
                if (ol != null && ol.items != null)
                    foreach (var it in ol.items) if (it != null && !string.IsNullOrEmpty(it.n)) dict[it.n] = it;
            }
            catch { }
            return dict;
        }

        void SnapGroup(Transform gt, bool isEastern, Dictionary<string, OverrideEntry> ov)
        {
            if (!gt) return;
            foreach (Transform item in gt)
            {
                if (!item) continue;
                if (isEastern && item.name == "East_path") { item.gameObject.SetActive(false); continue; }

                Vector3 oldPos = item.position;
                Vector3 p = new Vector3(oldPos.x * MapScale, oldPos.y, oldPos.z * MapScale);

                // Keep river/boat/bridge structures aligned to 1.75x riverbed cleanly!
                if (item.name.Contains("低拱石桥") || item.name.Contains("木桥"))
                {
                    item.position = new Vector3(p.x, oldPos.y, p.z);
                    item.localScale = new Vector3(item.localScale.x * 1.68f, item.localScale.y * 1.15f, item.localScale.z * 1.35f);
                    continue;
                }
                if (item.name.Contains("水车") || item.name.Contains("小木船"))
                {
                    item.position = new Vector3(p.x, oldPos.y, p.z);
                    item.localScale *= 1.35f;
                    continue;
                }
                if (item.name.Contains("芦苇") || item.name.Contains("木码头"))
                {
                    item.position = new Vector3(p.x, oldPos.y, p.z);
                    continue;
                }

                // Compact OT2 multi-tier village street framing on flat terrace pads (keeping roads, stairs & plaza clear!)
                if (item.name.StartsWith("07_石砌礼拜堂"))
                    p = new Vector3(1.4f, p.y, 35.5f);
                else if (item.name.StartsWith("03_旅舍"))
                    p = new Vector3(18.2f, p.y, 18.5f);
                else if (item.name.StartsWith("05_乡村面包房"))
                {
                    p = new Vector3(-25.8f, p.y, -0.5f);
                    item.rotation = Quaternion.Euler(item.eulerAngles.x, 132.0f, item.eulerAngles.z);
                }
                else if (item.name.StartsWith("02_石砌灰泥小屋"))
                    p = new Vector3(-26.4f, p.y, -27.2f);
                else if (item.name.StartsWith("04_双层木梁民居") && oldPos.x < -12f && oldPos.z > 6f)
                    p = new Vector3(-24.8f, p.y, 13.8f);
                else if (item.name.StartsWith("11_石砌茅草水井"))
                    p = new Vector3(-23.2f, p.y, 34.0f);
                else if (item.name.StartsWith("17_木板条箱叠") && oldPos.x > 5f && oldPos.z > 5f)
                    p = new Vector3(13.8f, p.y, 9.6f);
                else if (item.name.StartsWith("14_加固货箱") && oldPos.x > 8f && oldPos.z > 4f)
                    p = new Vector3(21.4f, p.y, 8.8f);
                else if (item.name.StartsWith("12_木制手推车") && oldPos.x < -24f && oldPos.x > -29f && Mathf.Abs(oldPos.z + 2.8f) < 2f)
                    p = new Vector3(-40.8f, p.y, -5.2f);
                else if (item.name.StartsWith("19_木制长椅") && oldPos.x < -8f && Mathf.Abs(oldPos.z - 3.2f) < 2f)
                    p = new Vector3(-18.2f, p.y, 5.6f);
                else if (item.name.StartsWith("21_晾衣架"))
                    p = new Vector3(-31.8f, p.y, 20.5f);
                else if (item.name.StartsWith("15_村庄围栏段") && Vector2.Distance(new Vector2(oldPos.x, oldPos.z), new Vector2(-17f, -19.5f)) < 2f)
                    p = new Vector3(-16.5f * MapScale, p.y, -23.5f * MapScale);
                else if (item.name.StartsWith("10_乡村集市场摊") && oldPos.x < 0f)
                    p = new Vector3(-3.5f * MapScale, p.y, -9.8f * MapScale);
                else if (item.name.StartsWith("01_雾灯柱") && oldPos.x < -5f && oldPos.x > -9f && Mathf.Abs(oldPos.z) < 9f)
                    p = new Vector3(-6.2f * MapScale, p.y, (oldPos.z < 0f ? -6.2f : 6.2f) * MapScale);
                else if (item.name.StartsWith("22_风化古拱门"))
                    p = new Vector3(55.0f * MapScale, p.y, -22.0f * MapScale);
                else if (isEastern && item.name == "East_wallhouse")
                    p = new Vector3(51.4f * MapScale, p.y, -64.4f * MapScale);
                else if (isEastern && item.name == "East_court")
                    item.localScale = new Vector3(item.localScale.x * 1.60f, item.localScale.y * 1.60f, item.localScale.z);
                else if (item.name.StartsWith("rock_face_"))
                    item.localScale *= 1.50f;

                // Optional exact Blender layout overrides from 1:1 sync!
                string ukey = item.name + "@" + Mathf.RoundToInt(oldPos.x * 10f) + "_" + Mathf.RoundToInt(oldPos.z * 10f);
                if (ov.TryGetValue(ukey, out var oe) || ov.TryGetValue(item.name, out oe))
                {
                    p = new Vector3(oe.x, p.y, oe.z);
                    item.rotation = Quaternion.Euler(item.eulerAngles.x, oe.yaw, item.eulerAngles.z);
                }

                float origGround = OrigGround(oldPos.x * MapScale, oldPos.z * MapScale);
                float baseOffset = oldPos.y - origGround;

                bool isBoulder = (item.name.StartsWith("rock_") || item.name.StartsWith("stone_")) && !item.name.StartsWith("rock_face_");
                float targetY = InTerraceRegion(p.x, p.z) ? EchoTerrain.Height(p.x, p.z) : EchoTerrain.Ground(p.x, p.z);
                if (isBoulder)
                {
                    var mr = item.GetComponentInChildren<Renderer>();
                    float rx = mr ? Mathf.Min(3.4f, mr.bounds.extents.x * 0.70f) : 1.5f;
                    float rz = mr ? Mathf.Min(3.4f, mr.bounds.extents.z * 0.70f) : 1.5f;
                    float h  = mr ? mr.bounds.size.y : 1.2f;
                    // Align boulder slightly to terrain slope so root skirt seats flush with zero air gap!
                    float hL = EchoTerrain.Height(p.x - 1.2f, p.z), hR = EchoTerrain.Height(p.x + 1.2f, p.z);
                    float hD = EchoTerrain.Height(p.x, p.z - 1.2f), hU = EchoTerrain.Height(p.x, p.z + 1.2f);
                    Vector3 tn = new Vector3(hL - hR, 2.4f, hD - hU).normalized;
                    tn = Vector3.Slerp(Vector3.up, tn, 0.55f);
                    item.rotation = Quaternion.FromToRotation(Vector3.up, tn) * Quaternion.Euler(0f, item.eulerAngles.y, 0f);

                    float maxG = targetY;
                    for (int ix = -1; ix <= 1; ix++)
                        for (int iz = -1; iz <= 1; iz++)
                            maxG = Mathf.Max(maxG, EchoTerrain.Height(p.x + ix * rx, p.z + iz * rz));
                    // Root skirt reaches -0.32*h below origin -> seating origin near maxG guarantees 0 air gap AND 0 burial!
                    float embed = Mathf.Clamp(h * 0.14f, 0.06f, 0.18f);
                    targetY = Mathf.Max(targetY + baseOffset, maxG - embed);
                    item.position = new Vector3(p.x, targetY, p.z);
                }
                else
                {
                    item.position = new Vector3(p.x, targetY + baseOffset, p.z);
                }
            }
        }

        void SnapAndCompactVillage()
        {
            var ov = LoadOverrides();
            var val = GameObject.Find("Valley");
            if (val)
            {
                var rv = val.transform.Find("River");
                if (rv) rv.localScale = new Vector3(MapScale, 1f, MapScale);
                var ck = val.transform.Find("Creek");
                if (ck) ck.localScale = new Vector3(MapScale, 1f, MapScale);

                string[] groups = { "01_雾灯村", "02_风车农田", "03_河畔草甸", "河岸", "07_北部崖壁", "林木" };
                foreach (string gn in groups)
                    SnapGroup(val.transform.Find(gn), false, ov);
            }

            var eq = GameObject.Find("EasternQuarter-pieces");
            if (eq) SnapGroup(eq.transform, true, ov);

            var home = GameObject.Find("House_Home");
            if (home)
            {
                Vector3 oldPos = home.transform.position;
                Vector3 p = new Vector3(oldPos.x * MapScale, oldPos.y, oldPos.z * MapScale);
                if (ov.TryGetValue(home.name, out var hoe))
                {
                    p = new Vector3(hoe.x, p.y, hoe.z);
                    home.transform.rotation = Quaternion.Euler(home.transform.eulerAngles.x, hoe.yaw, home.transform.eulerAngles.z);
                }
                float origGround = OrigGround(oldPos.x * MapScale, oldPos.z * MapScale);
                float baseOffset = oldPos.y - origGround;
                float targetY = InTerraceRegion(p.x, p.z) ? EchoTerrain.Height(p.x, p.z) : EchoTerrain.Ground(p.x, p.z);
                home.transform.position = new Vector3(p.x, targetY + baseOffset, p.z);
            }

            var pl = FindFirstObjectByType<EchoPlayer>();
            if (pl) { var p = pl.transform.position; float nx = p.x * MapScale, nz = p.z * MapScale; pl.transform.position = new Vector3(nx, EchoTerrain.Height(nx, nz), nz); }
            foreach (var npc in FindObjectsByType<EchoNpc>(FindObjectsSortMode.None))
            {
                var p = npc.transform.position; float nx = p.x * MapScale, nz = p.z * MapScale;
                npc.transform.position = new Vector3(nx, EchoTerrain.Height(nx, nz), nz);
            }
        }

        /// <summary>Scatters additional varied chiseled rock outcrops with subterranean root skirts across scenic meadow borders (§652).</summary>
        void ScatterExtraScenicRocks()
        {
            var sh = Shader.Find("Echo/RockTriplanarLit");
            if (!sh) return;
            var mat = new Material(sh) { name = "OT2_ExtraScenicBoulder", enableInstancing = true };
            var bd = Resources.Load<Texture2D>("EchoGround/boulder_d");
            var bn = Resources.Load<Texture2D>("EchoGround/boulder_n");
            var md = Resources.Load<Texture2D>("EchoGround/moss_d");
            var mn = Resources.Load<Texture2D>("EchoGround/moss_n");
            if (bd) { EchoGroundTiles.Smooth(bd); mat.SetTexture("_CliffMap", bd); mat.SetTexture("_TopMap", bd); }
            if (bn) { EchoGroundTiles.Smooth(bn); mat.SetTexture("_CliffBump", bn); mat.SetTexture("_TopBump", bn); }
            if (md) { EchoGroundTiles.Smooth(md); mat.SetTexture("_MossMap", md); }
            if (mn) { EchoGroundTiles.Smooth(mn); mat.SetTexture("_MossBump", mn); }
            mat.SetColor("_Color", new Color(0.96f, 0.94f, 0.90f));
            mat.SetFloat("_Scale", 3.2f);
            mat.SetFloat("_BumpStrength", 1.05f);
            mat.SetFloat("_MossMix", 0.28f);

            string[] varPaths = { "EchoStage/rock_var_a", "EchoStage/rock_var_b", "EchoStage/rock_var_c" };
            var prefabs = new List<GameObject>();
            foreach (var vp in varPaths) { var g = Resources.Load<GameObject>(vp); if (g) prefabs.Add(g); }
            if (prefabs.Count == 0) return;

            var host = new GameObject("OT2_ScenicRocks");
            host.transform.SetParent(mountParent ? mountParent : transform, false);
            var rnd = new System.Random(20261117);
            int placed = 0;
            for (int attempt = 0; attempt < 260 && placed < 32; attempt++)
            {
                float ang = (float)(rnd.NextDouble() * Mathf.PI * 2.0);
                float rad = Mathf.Lerp(26f, 118f, Mathf.Sqrt((float)rnd.NextDouble()));
                float x = Mathf.Cos(ang) * rad, z = Mathf.Sin(ang) * rad;
                if (ShouldClearGrass(x, z)) continue;
                // Keep village dirt roads & riverbanks clear
                if (x > -55f && x < 18f && z > -42f && z < 55f) continue;
                float y = EchoTerrain.Height(x, z);
                if (y < EchoTerrain.WaterY + 0.55f) continue;
                if (Physics.CheckSphere(new Vector3(x, y + 1.1f, z), 2.4f, ~(1 << EchoTerrain.WalkLayer), QueryTriggerInteraction.Ignore)) continue;

                var pf = prefabs[placed % prefabs.Count];
                var inst = Instantiate(pf, host.transform);
                inst.name = pf.name + "_" + placed;
                float sc = Mathf.Lerp(0.85f, 1.55f, (float)rnd.NextDouble());
                inst.transform.localScale = Vector3.one * sc;

                float hL = EchoTerrain.Height(x - 1.2f, z), hR = EchoTerrain.Height(x + 1.2f, z);
                float hD = EchoTerrain.Height(x, z - 1.2f), hU = EchoTerrain.Height(x, z + 1.2f);
                Vector3 tn = Vector3.Slerp(Vector3.up, new Vector3(hL - hR, 2.4f, hD - hU).normalized, 0.55f);
                inst.transform.rotation = Quaternion.FromToRotation(Vector3.up, tn) * Quaternion.Euler(0f, (float)rnd.NextDouble() * 360f, 0f);

                float maxG = y;
                for (int ix = -1; ix <= 1; ix++)
                    for (int iz = -1; iz <= 1; iz++)
                        maxG = Mathf.Max(maxG, EchoTerrain.Height(x + ix * 1.4f * sc, z + iz * 1.4f * sc));
                inst.transform.position = new Vector3(x, maxG - 0.14f * sc, z);

                foreach (var mr in inst.GetComponentsInChildren<MeshRenderer>(true))
                {
                    mr.gameObject.layer = 8;
                    mr.sharedMaterial = mat;
                    mr.shadowCastingMode = ShadowCastingMode.On;
                    mr.receiveShadows = true;
                    var mf = mr.GetComponent<MeshFilter>();
                    if (mf && mf.sharedMesh && !mr.GetComponent<MeshCollider>())
                        mr.gameObject.AddComponent<MeshCollider>().sharedMesh = mf.sharedMesh;
                }
                placed++;
            }
            Debug.Log($"[TerraceScene] Scattered {placed} extra scenic chiseled rock outcrops");
        }

        void OnDestroy()
        {
            if (isEditorBake) return;
            if (terrain && origTd)
            {
                terrain.terrainData = origTd;
                terrain.transform.position = origTerrainPos;
            }
            if (runtimeTd) Destroy(runtimeTd);
        }
    }
}
