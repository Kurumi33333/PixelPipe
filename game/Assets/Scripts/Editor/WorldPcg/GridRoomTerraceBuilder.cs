using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace EchoDemo.Editor.WorldPcg
{
    /// <summary>
    /// Places art-directed EchoTerraceCliff continuous forest terrace formations into Room 01
    /// matching the multi-tier woodland clearing, winding dirt path, and right-hand stone steps.
    /// </summary>
    public static class GridRoomTerraceBuilder
    {
        const string MatDir = "Assets/Valley/Pcg/Rooms/MatOverrides";
        const string BlendMatPath = "Assets/Valley/Pcg/Rooms/MatOverrides/Room01_TerraceCliffBlendMat.mat";

        public static bool TrySampleGeometryGroundY(Transform geometryRoot, float wx, float wz, out float hitY)
        {
            hitY = 0f;
            if (!geometryRoot) return false;
            return TrySampleGeometryGroundY(geometryRoot.GetComponentsInChildren<Collider>(false), wx, wz, out hitY);
        }

        internal static bool TrySampleGeometryGroundY(Collider[] colliders, float wx, float wz, out float hitY)
        {
            hitY = 0f;
            var ray = new Ray(new Vector3(wx, 40f, wz), Vector3.down);
            bool any = false;
            float bestY = float.MinValue;
            for (int i = 0; i < colliders.Length; i++)
            {
                var col = colliders[i];
                if (!col || !col.enabled) continue;
                if (col.Raycast(ray, out RaycastHit hit, 80f) && hit.point.y > bestY)
                {
                    bestY = hit.point.y;
                    any = true;
                }
            }
            if (any) hitY = bestY;
            return any;
        }

        public static void BuildRoom01Terraces(GridRoomPlan plan, Transform geometryParent)
        {
            if (plan == null || !geometryParent) return;

            var existing = geometryParent.Find("TerraceCliffs");
            if (existing) Object.DestroyImmediate(existing.gameObject);

            var container = new GameObject("TerraceCliffs");
            container.transform.SetParent(geometryParent, false);

            Material blendMat = GetOrCreateRoom01CliffMaterial();
            float th = GridRoomPlan.TierHeight; // 1.25m

            // 1. Foreground Right Bokeh Knoll (Level 1 = 1.50m sculpted ridge)
            SpawnTerrace(
                container.transform,
                "Terrace_FG_RightMound",
                center: new Vector3(17.5f, -1.25f, 2.8f),
                topWorldY: 1f * th + 0.25f,
                profile: EchoCliffProfileMode.Composite,
                baseFlareWidth: 2.00f,
                macroNoiseAmp: 0.65f,
                strataRidgeAmp: 0.26f,
                erosionNotchAmp: 0.34f,
                rimRockWidth: 0.85f,
                seed: plan.seed + 101,
                localPoly: new List<Vector2>
                {
                    new Vector2(-9.0f, -2.5f),
                    new Vector2(-2.5f, -2.6f),
                    new Vector2( 8.0f, -2.5f),
                    new Vector2( 8.0f,  3.2f),
                    new Vector2( 1.5f,  3.4f),
                    new Vector2(-5.2f,  2.8f),
                    new Vector2(-8.8f,  0.4f),
                },
                rimWeights: new List<float> { 1f, 0.40f, 0.15f, 0.15f, 1f, 1f, 1f },
                mat: blendMat);

            // 2. Continuous Sweeping Mid-Center Shelf from behind cottage garden to stone steps (Level 1 = 1.29m sculpted rock promontory & cove)
            SpawnTerrace(
                container.transform,
                "Terrace_MidCenter_Shelf",
                center: new Vector3(1.5f, -0.75f, 18.8f),
                topWorldY: 1f * th + 0.04f,
                profile: EchoCliffProfileMode.Composite,
                baseFlareWidth: 1.80f,
                macroNoiseAmp: 0.65f,
                strataRidgeAmp: 0.28f,
                erosionNotchAmp: 0.36f,
                rimRockWidth: 0.90f,
                seed: plan.seed + 202,
                localPoly: new List<Vector2>
                {
                    new Vector2(-17.0f, -1.0f),
                    new Vector2( -9.5f, -1.6f),
                    new Vector2( -2.5f, -0.9f),
                    new Vector2(  3.6f, -2.8f),
                    new Vector2(  9.0f, -3.5f),
                    new Vector2(  9.4f, -0.2f),
                    new Vector2(  6.2f,  3.6f),
                    new Vector2( -1.5f,  3.7f),
                    new Vector2(-15.5f,  3.6f),
                    new Vector2(-17.8f,  1.2f),
                },
                rimWeights: new List<float> { 0.85f, 1f, 1f, 1f, 1f, 0.45f, 0f, 0f, 0f, 0.35f },
                mat: blendMat,
                contourSamples: 96);

            // 3. Far-Right Cliff Shoulder flanking east side of stone steps (Level 1 = 1.26m)
            SpawnTerrace(
                container.transform,
                "Terrace_FarRight_Cliff",
                center: new Vector3(19.6f, -0.75f, 16.8f),
                topWorldY: 1f * th + 0.01f,
                profile: EchoCliffProfileMode.Composite,
                baseFlareWidth: 1.75f,
                macroNoiseAmp: 0.58f,
                strataRidgeAmp: 0.25f,
                erosionNotchAmp: 0.32f,
                rimRockWidth: 0.82f,
                seed: plan.seed + 404,
                localPoly: new List<Vector2>
                {
                    new Vector2(-5.8f, -2.8f),
                    new Vector2( 5.4f, -3.0f),
                    new Vector2( 5.7f,  0.2f),
                    new Vector2( 5.2f,  3.2f),
                    new Vector2(-5.0f,  3.0f),
                    new Vector2(-5.9f,  0.0f),
                },
                rimWeights: new List<float> { 1f, 0.85f, 0.15f, 0.15f, 0.40f, 1f },
                mat: blendMat);

            // 5. Upper-Right Oak Ridge sweeping diagonally above the Level 1 dirt trail (Level 2 = 2.88m dramatic rock escarpment)
            SpawnTerrace(
                container.transform,
                "Terrace_UpperRight_OakRidge",
                center: new Vector3(17.5f, 0.45f, 27.8f),
                topWorldY: 2f * th + 0.38f,
                profile: EchoCliffProfileMode.Composite,
                baseFlareWidth: 2.05f,
                macroNoiseAmp: 0.72f,
                strataRidgeAmp: 0.30f,
                erosionNotchAmp: 0.38f,
                rimRockWidth: 0.95f,
                seed: plan.seed + 505,
                localPoly: new List<Vector2>
                {
                    new Vector2(-9.1f, -0.8f),
                    new Vector2(-6.8f, -4.6f),
                    new Vector2(-3.2f, -5.8f),
                    new Vector2( 0.2f, -7.8f),
                    new Vector2( 8.0f, -7.6f),
                    new Vector2( 8.1f,  0.0f),
                    new Vector2( 7.9f,  7.4f),
                    new Vector2(-6.0f,  7.4f),
                    new Vector2(-8.9f,  4.2f),
                },
                rimWeights: new List<float> { 1f, 1f, 1f, 1f, 1f, 0.15f, 0.15f, 0.15f, 1f },
                mat: blendMat,
                contourSamples: 96);

            // 6. Left Forest Bank hugging the western side behind/beside the cottage (Level 1 = 1.26m)
            SpawnTerrace(
                container.transform,
                "Terrace_LeftForest_Bank",
                center: new Vector3(-21.2f, -0.75f, 12.2f),
                topWorldY: 1f * th + 0.01f,
                profile: EchoCliffProfileMode.Composite,
                baseFlareWidth: 1.65f,
                macroNoiseAmp: 0.52f,
                strataRidgeAmp: 0.22f,
                erosionNotchAmp: 0.30f,
                rimRockWidth: 0.80f,
                seed: plan.seed + 606,
                localPoly: new List<Vector2>
                {
                    new Vector2(-4.4f, -11.6f),
                    new Vector2( 2.8f, -11.4f),
                    new Vector2( 4.4f,  -2.0f),
                    new Vector2( 4.0f,   8.0f),
                    new Vector2( 2.4f,  11.8f),
                    new Vector2(-4.4f,  11.6f),
                    new Vector2(-4.4f,   0.0f),
                },
                rimWeights: new List<float> { 0.15f, 1f, 1f, 1f, 0.15f, 0.15f, 0.15f },
                mat: blendMat);

            // 7. Northwest Pine Ridge framing behind the cottage & upper glade trail (Level 2 = 2.85m)
            SpawnTerrace(
                container.transform,
                "Terrace_NW_PineRidge",
                center: new Vector3(-18.2f, 0.45f, 29.8f),
                topWorldY: 2f * th + 0.35f,
                profile: EchoCliffProfileMode.Composite,
                baseFlareWidth: 1.90f,
                macroNoiseAmp: 0.68f,
                strataRidgeAmp: 0.26f,
                erosionNotchAmp: 0.32f,
                rimRockWidth: 0.88f,
                seed: plan.seed + 707,
                localPoly: new List<Vector2>
                {
                    new Vector2(-7.4f, -5.8f),
                    new Vector2( 7.2f, -5.6f),
                    new Vector2( 8.0f,  0.0f),
                    new Vector2( 7.4f,  5.4f),
                    new Vector2(-7.4f,  5.4f),
                    new Vector2(-7.4f,  0.0f),
                },
                rimWeights: new List<float> { 1f, 1f, 1f, 0.50f, 0.15f, 0.15f },
                mat: blendMat);

            BuildStairLedges(plan, container.transform, blendMat);
        }

        // The high caps sit back from the lower path. The low spur leaves the
        // stair landing open when viewed from either walking level.
        internal static void BuildStairLedges(GridRoomPlan plan, Transform parent, Material mat)
        {
            void Ledge(string id, float x, float z, float bottom, float top, float w, float d, int seed)
            {
                SpawnTerrace(parent, "Terrace_" + id, new Vector3(x, bottom, z), top,
                    EchoCliffProfileMode.Composite, .53f, .18f, .15f, .16f, .36f, plan.seed + seed,
                    new List<Vector2>
                    {
                        new(-w, -.34f*d), new(-.63f*w, -d), new(.1f*w, -.81f*d),
                        new(.72f*w, -.95f*d), new(w, -.26f*d), new(.86f*w, .73f*d),
                        new(.24f*w, d), new(-.74f*w, .84f*d), new(-.97f*w, .38f*d)
                    }, null, mat, contourSamples: 36);
            }

            Ledge("Garden", -1.36f, 16.98f, -.38f, 2.06f, 3.02f, 1.37f, 801);
            Ledge("Crown", -2.14f, 17.15f, 1.79f, 3.05f, 1.78f, .95f, 802);
            Ledge("Foot", -.37f, 15.73f, -.30f, .78f, 1.33f, .8f, 803);
            Ledge("Bend", 3.68f, 16.78f, -.32f, 1.92f, 1.87f, 1.08f, 804);
            Ledge("Spur", 6.52f, 15.5f, -.3f, 1.07f, 1.62f, 1.13f, 805);
            Ledge("East", 16.84f, 16.95f, .55f, 2.43f, 2.65f, 1.81f, 806);
            Ledge("EastCap", 18.15f, 17.64f, 2.14f, 3.72f, 1.53f, 1.44f, 807);
        }

        static EchoTerraceCliff SpawnTerrace(
            Transform parent,
            string name,
            Vector3 center,
            float topWorldY,
            EchoCliffProfileMode profile,
            float baseFlareWidth,
            float macroNoiseAmp,
            float strataRidgeAmp,
            float erosionNotchAmp,
            float rimRockWidth,
            int seed,
            List<Vector2> localPoly,
            List<float> rimWeights,
            Material mat,
            int contourSamples = 64)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.position = center;

            var cliff = go.AddComponent<EchoTerraceCliff>();
            cliff.preferSplineContainer = false;
            cliff.contourSamples = contourSamples;
            cliff.cornerSplitAngleDeg = 28f;
            cliff.cornerSubdivisions = 2;
            cliff.polygonPoints = localPoly;
            cliff.polygonRimWeights = rimWeights ?? new List<float>();
            cliff.profileMode = profile;
            cliff.verticalRings = 16;
            cliff.totalHeight = Mathf.Max(0.8f, topWorldY - center.y);
            cliff.baseFlareWidth = baseFlareWidth;
            cliff.seed = seed;
            cliff.macroNoiseAmp = macroNoiseAmp;
            cliff.macroNoiseFreq = 0.24f;
            cliff.strataRidgeAmp = strataRidgeAmp;
            cliff.strataFrequency = 4.5f;
            cliff.erosionNotchAmp = erosionNotchAmp;
            cliff.grassSlopeThreshold = 0.90f;
            cliff.rimRockWidth = rimRockWidth;
            cliff.rimNoiseAmp = 0.32f;
            cliff.uvScaleTop = 1f / 3.2f;      // Matches Room01_TerraceSplatMat _GrassScale = 3.2
            cliff.textureWorldSize = 3.2f;      // Crisp rock strata without micro-noise confetti
            cliff.autoRebuildInEditor = true;

            var mr = go.GetComponent<MeshRenderer>();
            if (mr)
            {
                mr.sharedMaterials = new[] { mat };
                mr.shadowCastingMode = ShadowCastingMode.On;
                mr.receiveShadows = true;
            }

            cliff.Rebuild();
            return cliff;
        }

        static Material GetOrCreateRoom01CliffMaterial()
        {
            if (!AssetDatabase.IsValidFolder(MatDir))
                AssetDatabase.CreateFolder("Assets/Valley/Pcg/Rooms", "MatOverrides");

            var mat = AssetDatabase.LoadAssetAtPath<Material>(BlendMatPath);
            var sh = Shader.Find("Echo/TerraceCliffBlend") ?? Shader.Find("Universal Render Pipeline/Lit");
            if (!mat || mat.shader != sh)
            {
                mat = new Material(sh) { name = "Room01_TerraceCliffBlendMat" };
                mat = EchoBuilder.SaveOrReplaceAsset(mat, BlendMatPath);
            }

            if (sh && sh.name == "Echo/TerraceCliffBlend")
            {
                var grassD = AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/Resources/EchoGround/grass_d.png");
                var grassN = AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/Resources/EchoGround/grass_n.png");
                var cliffD = AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/Resources/EchoGround/cliff_d.png");
                var cliffN = AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/Resources/EchoGround/cliff_n.png");
                if (grassD) mat.SetTexture("_GrassMap", grassD);
                if (grassN) mat.SetTexture("_GrassBump", grassN);
                if (cliffD) mat.SetTexture("_CliffMap", cliffD);
                if (cliffN) mat.SetTexture("_CliffBump", cliffN);

                // Warm weathered stratified stone cliffs & forest grass highlighting EchoTerraceCliff sculpture
                mat.SetColor("_GrassColor", new Color(0.70f, 0.78f, 0.58f, 1f));
                mat.SetColor("_CliffColor", new Color(0.54f, 0.49f, 0.43f, 1f));
                mat.SetFloat("_BumpScale", 0.95f);
                mat.SetFloat("_BlendSharpness", 0.20f);
            }
            EditorUtility.SetDirty(mat);
            return mat;
        }
    }
}
