using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace EchoDemo.Editor.WorldPcg
{
    /// <summary>Builds sculpted HD-2D Hero architecture prefabs (Hero_Homestead_HD2D & Hero_Cottage_HD2D)
    /// with projecting stone plinths, recessed plaster walls, 3D oak half-timber trusses & rafters,
    /// thick multi-tiered overhanging thatch roofs, recessed arched doors, glowing mullioned windows,
    /// window flower boxes, entrance stone stoops, and crisp pixel-art PBR + OpenGL normal maps.</summary>
    public static class GridRoomHeroBuildingBuilder
    {
        public const string HeroAssetsDir = "Assets/Valley/Pcg/Rooms/HeroAssets";
        public const string HeroTexDir = "Assets/Valley/Pcg/Rooms/HeroAssets/Tex";
        public const string HeroHomesteadPrefabPath = "Assets/Valley/Pcg/Rooms/HeroAssets/Hero_Homestead_HD2D.prefab";
        public const string HeroCottagePrefabPath = "Assets/Valley/Pcg/Rooms/HeroAssets/Hero_Cottage_HD2D.prefab";

        const int SubPlaster = 0;
        const int SubRoof = 1;
        const int SubStone = 2;
        const int SubTimber = 3;
        const int SubGlow = 4;
        const int SubIron = 5;
        const int SubFlower = 6;

        sealed class MeshBuilder
        {
            public readonly List<Vector3> verts = new List<Vector3>();
            public readonly List<Vector3> norms = new List<Vector3>();
            public readonly List<Vector2> uvs = new List<Vector2>();
            public readonly List<int>[] subTris = new List<int>[7];

            public MeshBuilder()
            {
                for (int i = 0; i < subTris.Length; i++)
                    subTris[i] = new List<int>();
            }

            public void AddQuad(Vector3 p0, Vector3 p1, Vector3 p2, Vector3 p3, Vector2 uv0, Vector2 uv1, Vector2 uv2, Vector2 uv3, int submesh)
            {
                Vector3 n = Vector3.Cross(p1 - p0, p3 - p0).normalized;
                if (n.sqrMagnitude < 1e-6f) n = Vector3.up;
                int idx = verts.Count;
                verts.Add(p0); verts.Add(p1); verts.Add(p2); verts.Add(p3);
                norms.Add(n); norms.Add(n); norms.Add(n); norms.Add(n);
                uvs.Add(uv0); uvs.Add(uv1); uvs.Add(uv2); uvs.Add(uv3);

                var t = subTris[submesh];
                t.Add(idx); t.Add(idx + 1); t.Add(idx + 2);
                t.Add(idx); t.Add(idx + 2); t.Add(idx + 3);
            }

            public void AddTri(Vector3 p0, Vector3 p1, Vector3 p2, Vector2 uv0, Vector2 uv1, Vector2 uv2, int submesh)
            {
                Vector3 n = Vector3.Cross(p1 - p0, p2 - p0).normalized;
                if (n.sqrMagnitude < 1e-6f) n = Vector3.forward;
                int idx = verts.Count;
                verts.Add(p0); verts.Add(p1); verts.Add(p2);
                norms.Add(n); norms.Add(n); norms.Add(n);
                uvs.Add(uv0); uvs.Add(uv1); uvs.Add(uv2);
                var t = subTris[submesh];
                t.Add(idx); t.Add(idx + 1); t.Add(idx + 2);
            }

            /// <summary>Adds an axis-aligned 3D box. World-scale UVs tile cleanly; if stretchV=true, maps bottom->top [0..1] for baked AO.</summary>
            public void AddBox(float x0, float x1, float y0, float y1, float z0, float z1, int submesh, float uvScale = 0.45f, bool stretchV = false)
            {
                float w = x1 - x0;
                float h = y1 - y0;
                float d = z1 - z0;
                float v0 = 0f;
                float v1 = stretchV ? 1f : h * uvScale;

                // Front (+Z) — facing outward in +Z
                AddQuad(new Vector3(x1, y0, z1), new Vector3(x0, y0, z1), new Vector3(x0, y1, z1), new Vector3(x1, y1, z1),
                    new Vector2(0, v0), new Vector2(w * uvScale, v0), new Vector2(w * uvScale, v1), new Vector2(0, v1), submesh);
                // Back (-Z)
                AddQuad(new Vector3(x0, y0, z0), new Vector3(x1, y0, z0), new Vector3(x1, y1, z0), new Vector3(x0, y1, z0),
                    new Vector2(0, v0), new Vector2(w * uvScale, v0), new Vector2(w * uvScale, v1), new Vector2(0, v1), submesh);
                // Left (-X)
                AddQuad(new Vector3(x0, y0, z1), new Vector3(x0, y0, z0), new Vector3(x0, y1, z0), new Vector3(x0, y1, z1),
                    new Vector2(0, v0), new Vector2(d * uvScale, v0), new Vector2(d * uvScale, v1), new Vector2(0, v1), submesh);
                // Right (+X)
                AddQuad(new Vector3(x1, y0, z0), new Vector3(x1, y0, z1), new Vector3(x1, y1, z1), new Vector3(x1, y1, z0),
                    new Vector2(0, v0), new Vector2(d * uvScale, v0), new Vector2(d * uvScale, v1), new Vector2(0, v1), submesh);
                // Top (+Y)
                AddQuad(new Vector3(x0, y1, z1), new Vector3(x0, y1, z0), new Vector3(x1, y1, z0), new Vector3(x1, y1, z1),
                    new Vector2(0, 0), new Vector2(0, d * uvScale), new Vector2(w * uvScale, d * uvScale), new Vector2(w * uvScale, 0), submesh);
                // Bottom (-Y)
                AddQuad(new Vector3(x0, y0, z0), new Vector3(x0, y0, z1), new Vector3(x1, y0, z1), new Vector3(x1, y0, z0),
                    new Vector2(0, 0), new Vector2(0, d * uvScale), new Vector2(w * uvScale, d * uvScale), new Vector2(w * uvScale, 0), submesh);
            }

            /// <summary>Adds an extruded timber beam along any diagonal/horizontal segment in the XY plane (at zCenter, thickness dz).</summary>
            public void AddBeamXY(Vector2 a, Vector2 b, float thickXY, float z0, float z1, int submesh, float uvScale = 0.5f)
            {
                Vector2 dir = (b - a).normalized;
                Vector2 perp = new Vector2(-dir.y, dir.x) * (thickXY * 0.5f);
                Vector3 a0 = new Vector3(a.x - perp.x, a.y - perp.y, z0);
                Vector3 a1 = new Vector3(a.x + perp.x, a.y + perp.y, z0);
                Vector3 b1 = new Vector3(b.x + perp.x, b.y + perp.y, z0);
                Vector3 b0 = new Vector3(b.x - perp.x, b.y - perp.y, z0);

                Vector3 fa0 = new Vector3(a0.x, a0.y, z1);
                Vector3 fa1 = new Vector3(a1.x, a1.y, z1);
                Vector3 fb1 = new Vector3(b1.x, b1.y, z1);
                Vector3 fb0 = new Vector3(b0.x, b0.y, z1);

                float len = Vector2.Distance(a, b) * uvScale;
                float tUv = thickXY * uvScale;
                float zUv = (z1 - z0) * uvScale;

                AddQuad(fa1, fa0, fb0, fb1, new Vector2(0, 0), new Vector2(tUv, 0), new Vector2(tUv, len), new Vector2(0, len), submesh); // +Z
                AddQuad(a0, a1, b1, b0, new Vector2(0, 0), new Vector2(tUv, 0), new Vector2(tUv, len), new Vector2(0, len), submesh);     // -Z
                AddQuad(a1, fa1, fb1, b1, new Vector2(0, 0), new Vector2(zUv, 0), new Vector2(zUv, len), new Vector2(0, len), submesh);   // outer
                AddQuad(fa0, a0, b0, fb0, new Vector2(0, 0), new Vector2(zUv, 0), new Vector2(zUv, len), new Vector2(0, len), submesh);   // inner
                AddQuad(a0, fa0, fa1, a1, new Vector2(0, 0), new Vector2(zUv, 0), new Vector2(zUv, tUv), new Vector2(0, tUv), submesh);   // capA
                AddQuad(b1, fb1, fb0, b0, new Vector2(0, 0), new Vector2(zUv, 0), new Vector2(zUv, tUv), new Vector2(0, tUv), submesh);   // capB
            }

            public Mesh ToMesh(string name)
            {
                var m = new Mesh { name = name, indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 };
                m.SetVertices(verts);
                m.SetNormals(norms);
                m.SetUVs(0, uvs);
                m.subMeshCount = 7;
                for (int i = 0; i < 7; i++) m.SetTriangles(subTris[i], i);
                m.RecalculateBounds();
                m.RecalculateTangents();
                return m;
            }
        }

        public static void EnsureHeroPrefabs()
        {
            EnsureFolders();
            ConfigureHeroTextures();
            var mats = BuildHeroMaterials();

            BuildHeroHousePrefab(
                "Hero_Homestead_HD2D",
                HeroHomesteadPrefabPath,
                width: 7.8f,
                depth: 5.4f,
                plinthH: 0.85f,
                wallH: 2.85f,
                ridgeExtraH: 2.65f,
                overhang: 0.72f,
                roofThick: 0.32f,
                isHomestead: true,
                mats: mats);

            BuildHeroHousePrefab(
                "Hero_Cottage_HD2D",
                HeroCottagePrefabPath,
                width: 6.2f,
                depth: 4.6f,
                plinthH: 0.75f,
                wallH: 2.55f,
                ridgeExtraH: 2.25f,
                overhang: 0.62f,
                roofThick: 0.28f,
                isHomestead: false,
                mats: mats);
        }

        static void BuildHeroHousePrefab(
            string prefabName,
            string prefabPath,
            float width,
            float depth,
            float plinthH,
            float wallH,
            float ridgeExtraH,
            float overhang,
            float roofThick,
            bool isHomestead,
            Material[] mats)
        {
            var mb = new MeshBuilder();
            float hw = width * 0.5f;
            float hd = depth * 0.5f;
            float eaveY = plinthH + wallH;
            float ridgeY = eaveY + ridgeExtraH;

            // 1. Projecting cobblestone plinth + corner quoins
            float pExpand = 0.14f;
            mb.AddBox(-hw - pExpand, hw + pExpand, -0.08f, plinthH, -hd - pExpand, hd + pExpand, SubStone, 0.42f, true);
            for (int sx = -1; sx <= 1; sx += 2)
            for (int sz = -1; sz <= 1; sz += 2)
            {
                float qx = sx * (hw + pExpand + 0.04f);
                float qz = sz * (hd + pExpand + 0.04f);
                mb.AddBox(Mathf.Min(qx, sx * hw), Mathf.Max(qx, sx * hw), -0.08f, plinthH + 0.06f, Mathf.Min(qz, sz * hd), Mathf.Max(qz, sz * hd), SubStone, 0.55f);
            }

            // 2. Main recessed plaster body + front/back gable triangles
            mb.AddBox(-hw, hw, plinthH, eaveY, -hd, hd, SubPlaster, 0.34f, true);
            // Front (+Z) & Back (-Z) gable triangles
            mb.AddTri(new Vector3(hw, eaveY, hd), new Vector3(-hw, eaveY, hd), new Vector3(0f, ridgeY, hd),
                new Vector2(0, 0), new Vector2(width * 0.34f, 0), new Vector2(width * 0.17f, 1f), SubPlaster);
            mb.AddTri(new Vector3(-hw, eaveY, -hd), new Vector3(hw, eaveY, -hd), new Vector3(0f, ridgeY, -hd),
                new Vector2(0, 0), new Vector2(width * 0.34f, 0), new Vector2(width * 0.17f, 1f), SubPlaster);

            // 3. Real 3D dark-oak half-timber framing (posts, belt beams, gable truss & brackets)
            float postT = 0.24f;
            float beamD = 0.14f;
            for (int sx = -1; sx <= 1; sx += 2)
            for (int sz = -1; sz <= 1; sz += 2)
            {
                float cx = sx * (hw - postT * 0.25f);
                float cz = sz * (hd - postT * 0.25f);
                mb.AddBox(cx - postT * 0.5f, cx + postT * 0.5f, plinthH, eaveY, cz - postT * 0.5f, cz + postT * 0.5f, SubTimber);
            }
            // Front & back horizontal belt beams + eaves header
            for (int sz = -1; sz <= 1; sz += 2)
            {
                float zIn = sz > 0 ? hd - 0.02f : -hd - beamD;
                float zOut = sz > 0 ? hd + beamD : -hd + 0.02f;
                mb.AddBox(-hw - 0.04f, hw + 0.04f, plinthH + wallH * 0.52f, plinthH + wallH * 0.52f + 0.18f, zIn, zOut, SubTimber);
                mb.AddBox(-hw - 0.06f, hw + 0.06f, eaveY - 0.20f, eaveY + 0.02f, zIn, zOut, SubTimber);
                // Gable king post & diagonal struts
                mb.AddBox(-0.10f, 0.10f, eaveY, ridgeY - 0.10f, zIn, zOut, SubTimber);
                mb.AddBeamXY(new Vector2(-hw + 0.1f, eaveY - 0.05f), new Vector2(0f, ridgeY - 0.02f), 0.18f, zIn, zOut, SubTimber);
                mb.AddBeamXY(new Vector2(hw - 0.1f, eaveY - 0.05f), new Vector2(0f, ridgeY - 0.02f), 0.18f, zIn, zOut, SubTimber);
            }
            // Side horizontal eaves beams & diagonal wall braces
            for (int sx = -1; sx <= 1; sx += 2)
            {
                float xIn = sx > 0 ? hw - 0.02f : -hw - beamD;
                float xOut = sx > 0 ? hw + beamD : -hw + 0.02f;
                mb.AddBox(xIn, xOut, eaveY - 0.20f, eaveY + 0.02f, -hd - 0.04f, hd + 0.04f, SubTimber);
                mb.AddBox(xIn, xOut, plinthH + wallH * 0.52f, plinthH + wallH * 0.52f + 0.16f, -hd, hd, SubTimber);
            }

            // 4. Thick overhanging pitched multi-tier roof + stepped ridge beam + exposed eaves rafter tails
            EmitPitchedRoofSlab(mb, hw + overhang, hd + overhang, eaveY, ridgeY, roofThick);
            // Ridge cap timber + stone ridge crest
            mb.AddBox(-0.18f, 0.18f, ridgeY + 0.04f, ridgeY + roofThick + 0.14f, -hd - overhang - 0.08f, hd + overhang + 0.08f, SubTimber);
            // Exposed eaves rafter tails along left & right sides
            int rafterCount = isHomestead ? 7 : 5;
            for (int r = 0; r < rafterCount; r++)
            {
                float rz = Mathf.Lerp(-hd - 0.25f, hd + 0.25f, r / (float)(rafterCount - 1));
                mb.AddBox(-hw - overhang + 0.08f, -hw + 0.05f, eaveY - 0.24f, eaveY - 0.08f, rz - 0.07f, rz + 0.07f, SubTimber);
                mb.AddBox(hw - 0.05f, hw + overhang - 0.08f, eaveY - 0.24f, eaveY - 0.08f, rz - 0.07f, rz + 0.07f, SubTimber);
            }

            // 5. Front Porch Gable Dormer + Recessed Arched Oak Door + Warm Brass Lantern + 3-Step Stone Stoop (facing +Z!)
            float doorCenterX = isHomestead ? -0.35f : -0.55f;
            float doorW = 1.32f;
            float doorH = 2.05f;
            float porchD = 0.72f;
            float porchEaveY = plinthH + doorH + 0.26f;
            float porchRidgeY = porchEaveY + 1.15f;

            // Stone stoop steps projecting in front of door (+Z)
            int stoopSteps = isHomestead ? 3 : 2;
            for (int s = 0; s < stoopSteps; s++)
            {
                float stepTop = plinthH * (stoopSteps - s) / stoopSteps;
                float stepOut = hd + pExpand + 0.42f + s * 0.40f;
                float stepHalfW = doorW * 0.5f + 0.52f + s * 0.12f;
                mb.AddBox(doorCenterX - stepHalfW, doorCenterX + stepHalfW, -0.06f, stepTop, hd + pExpand - 0.05f, stepOut, SubStone, 0.55f);
            }

            // Stone arch surround + recessed dark oak door + iron straps
            float dLeft = doorCenterX - doorW * 0.5f;
            float dRight = doorCenterX + doorW * 0.5f;
            float dTop = plinthH + doorH;
            mb.AddBox(dLeft - 0.26f, dLeft, plinthH, dTop + 0.18f, hd - 0.02f, hd + 0.22f, SubStone, 0.55f);
            mb.AddBox(dRight, dRight + 0.26f, plinthH, dTop + 0.18f, hd - 0.02f, hd + 0.22f, SubStone, 0.55f);
            mb.AddBox(dLeft - 0.30f, dRight + 0.30f, dTop, dTop + 0.32f, hd - 0.02f, hd + 0.24f, SubStone, 0.55f);
            // Recessed door leaf
            mb.AddBox(dLeft, dRight, plinthH, dTop, hd - 0.06f, hd + 0.07f, SubTimber, 0.6f);
            // Iron hinge straps & handle ring
            mb.AddBox(dLeft + 0.06f, dLeft + 0.75f, plinthH + 0.48f, plinthH + 0.58f, hd + 0.07f, hd + 0.11f, SubIron);
            mb.AddBox(dLeft + 0.06f, dLeft + 0.75f, plinthH + 1.50f, plinthH + 1.60f, hd + 0.07f, hd + 0.11f, SubIron);
            mb.AddBox(dRight - 0.28f, dRight - 0.16f, plinthH + 0.92f, plinthH + 1.08f, hd + 0.07f, hd + 0.13f, SubIron);

            // Front porch gable roof & oak support posts
            mb.AddBox(dLeft - 0.42f, dLeft - 0.24f, plinthH, porchEaveY, hd + porchD - 0.16f, hd + porchD + 0.02f, SubTimber);
            mb.AddBox(dRight + 0.24f, dRight + 0.42f, plinthH, porchEaveY, hd + porchD - 0.16f, hd + porchD + 0.02f, SubTimber);
            EmitPorchCrossRoof(mb, doorCenterX, doorW * 0.5f + 0.72f, hd - 0.15f, hd + porchD + 0.32f, porchEaveY, porchRidgeY, 0.22f);

            // Hanging brass porch lantern with glowing core beside door
            float lanX = dRight + 0.42f;
            float lanY = dTop - 0.15f;
            float lanZ = hd + 0.38f;
            mb.AddBox(lanX - 0.04f, lanX + 0.04f, lanY + 0.14f, lanY + 0.34f, hd + 0.04f, lanZ + 0.04f, SubIron);
            mb.AddBox(lanX - 0.13f, lanX + 0.13f, lanY + 0.08f, lanY + 0.16f, lanZ - 0.13f, lanZ + 0.13f, SubIron);
            mb.AddBox(lanX - 0.10f, lanX + 0.10f, lanY - 0.18f, lanY + 0.08f, lanZ - 0.10f, lanZ + 0.10f, SubGlow);
            mb.AddBox(lanX - 0.13f, lanX + 0.13f, lanY - 0.24f, lanY - 0.18f, lanZ - 0.13f, lanZ + 0.13f, SubIron);

            // 6. Recessed Glowing Mullioned Windows + 3D Open Shutters + Flower Boxes
            if (isHomestead)
            {
                EmitWindowWithFlowerBox(mb, -hw + 1.35f, plinthH + 1.18f, hd, 1.05f, 1.08f, true, true, SubTimber, SubGlow, SubFlower, 1);
                EmitWindowWithFlowerBox(mb, hw - 1.45f, plinthH + 1.18f, hd, 1.15f, 1.08f, true, true, SubTimber, SubGlow, SubFlower, 2);
                EmitWindowWithFlowerBox(mb, 0f, eaveY + ridgeExtraH * 0.34f, hd, 0.92f, 0.95f, false, true, SubTimber, SubGlow, SubFlower, 3);
                // Side windows
                EmitSideWindow(mb, hw, plinthH + 1.25f, 0.2f, 0.96f, 0.96f);
                EmitSideWindow(mb, -hw, plinthH + 1.25f, -0.2f, 0.96f, 0.96f);
            }
            else
            {
                EmitWindowWithFlowerBox(mb, hw - 1.35f, plinthH + 1.08f, hd, 1.05f, 1.00f, true, true, SubTimber, SubGlow, SubFlower, 4);
                EmitWindowWithFlowerBox(mb, 0f, eaveY + ridgeExtraH * 0.34f, hd, 0.78f, 0.82f, false, false, SubTimber, SubGlow, SubFlower, 5);
                EmitSideWindow(mb, hw, plinthH + 1.15f, 0.0f, 0.88f, 0.88f);
            }

            // 7. Tall Stepped Stone Chimney
            float chimX0 = isHomestead ? hw - 0.35f : -hw - 0.52f;
            float chimX1 = isHomestead ? hw + 0.55f : -hw + 0.32f;
            float chimZ0 = -0.75f;
            float chimZ1 = 0.45f;
            mb.AddBox(chimX0 - 0.12f, chimX1 + 0.12f, -0.08f, plinthH + wallH * 0.45f, chimZ0 - 0.10f, chimZ1 + 0.10f, SubStone, 0.45f);
            mb.AddBox(chimX0, chimX1, plinthH + wallH * 0.45f, ridgeY + 0.65f, chimZ0, chimZ1, SubStone, 0.45f);
            mb.AddBox(chimX0 - 0.10f, chimX1 + 0.10f, ridgeY + 0.65f, ridgeY + 0.85f, chimZ0 - 0.10f, chimZ1 + 0.10f, SubStone, 0.55f);

            var mesh = mb.ToMesh($"{prefabName}_Mesh");
            string meshPath = $"{HeroAssetsDir}/{prefabName}_Mesh.asset";
            if (AssetDatabase.LoadAssetAtPath<Mesh>(meshPath) != null)
                AssetDatabase.DeleteAsset(meshPath);
            AssetDatabase.CreateAsset(mesh, meshPath);

            var existingPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
            if (existingPrefab != null)
                AssetDatabase.DeleteAsset(prefabPath);

            var go = new GameObject(prefabName);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterials = mats;
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
            mr.receiveShadows = true;

            var col = go.AddComponent<BoxCollider>();
            col.size = new Vector3(width, eaveY + ridgeExtraH, depth);
            col.center = new Vector3(0f, (eaveY + ridgeExtraH) * 0.5f, 0f);

            PrefabUtility.SaveAsPrefabAsset(go, prefabPath);
            UnityEngine.Object.DestroyImmediate(go);
        }

        static void EmitPitchedRoofSlab(MeshBuilder mb, float halfW, float halfD, float eaveY, float ridgeY, float thick)
        {
            // Left slope (x = -halfW -> 0) and Right slope (x = 0 -> +halfW)
            Vector3 lEaveF = new Vector3(-halfW, eaveY - 0.12f, halfD);
            Vector3 lEaveB = new Vector3(-halfW, eaveY - 0.12f, -halfD);
            Vector3 ridgeF = new Vector3(0f, ridgeY, halfD);
            Vector3 ridgeB = new Vector3(0f, ridgeY, -halfD);
            Vector3 rEaveF = new Vector3(halfW, eaveY - 0.12f, halfD);
            Vector3 rEaveB = new Vector3(halfW, eaveY - 0.12f, -halfD);

            Vector3 up = new Vector3(0f, thick, 0f);
            float uLen = halfD * 2f * 0.35f;

            // Left slope top (v=1 at eave, v=0 at ridge so horizontal courses run along Z)
            mb.AddQuad(lEaveF + up, lEaveB + up, ridgeB + up, ridgeF + up,
                new Vector2(0, 1), new Vector2(uLen, 1), new Vector2(uLen, 0), new Vector2(0, 0), SubRoof);
            // Left underside
            mb.AddQuad(lEaveB, lEaveF, ridgeF, ridgeB,
                new Vector2(0, 1), new Vector2(uLen, 1), new Vector2(uLen, 0), new Vector2(0, 0), SubTimber);
            // Left outer eave fascia
            mb.AddQuad(lEaveB, lEaveB + up, lEaveF + up, lEaveF,
                new Vector2(0, 0), new Vector2(0, 0.25f), new Vector2(uLen, 0.25f), new Vector2(uLen, 0), SubTimber);

            // Right slope top
            mb.AddQuad(ridgeF + up, ridgeB + up, rEaveB + up, rEaveF + up,
                new Vector2(0, 0), new Vector2(uLen, 0), new Vector2(uLen, 1), new Vector2(0, 1), SubRoof);
            // Right underside
            mb.AddQuad(ridgeB, ridgeF, rEaveF, rEaveB,
                new Vector2(0, 0), new Vector2(uLen, 0), new Vector2(uLen, 1), new Vector2(0, 1), SubTimber);
            // Right outer eave fascia
            mb.AddQuad(rEaveF, rEaveF + up, rEaveB + up, rEaveB,
                new Vector2(0, 0), new Vector2(0, 0.25f), new Vector2(uLen, 0.25f), new Vector2(uLen, 0), SubTimber);

            // Front (+Z) & Back (-Z) thick bargeboards
            mb.AddQuad(lEaveF, lEaveF + up, ridgeF + up, ridgeF, new Vector2(0, 0), new Vector2(0, 0.3f), new Vector2(1.4f, 0.3f), new Vector2(1.4f, 0), SubTimber);
            mb.AddQuad(ridgeF, ridgeF + up, rEaveF + up, rEaveF, new Vector2(0, 0), new Vector2(0, 0.3f), new Vector2(1.4f, 0.3f), new Vector2(1.4f, 0), SubTimber);
            mb.AddQuad(ridgeB, ridgeB + up, lEaveB + up, lEaveB, new Vector2(0, 0), new Vector2(0, 0.3f), new Vector2(1.4f, 0.3f), new Vector2(1.4f, 0), SubTimber);
            mb.AddQuad(rEaveB, rEaveB + up, ridgeB + up, ridgeB, new Vector2(0, 0), new Vector2(0, 0.3f), new Vector2(1.4f, 0.3f), new Vector2(1.4f, 0), SubTimber);
        }

        static void EmitPorchCrossRoof(MeshBuilder mb, float cx, float halfSpanX, float zBack, float zFront, float eaveY, float ridgeY, float thick)
        {
            Vector3 up = new Vector3(0f, thick, 0f);
            Vector3 lF = new Vector3(cx - halfSpanX, eaveY, zFront);
            Vector3 lB = new Vector3(cx - halfSpanX, eaveY, zBack);
            Vector3 rF = new Vector3(cx + halfSpanX, eaveY, zFront);
            Vector3 rB = new Vector3(cx + halfSpanX, eaveY, zBack);
            Vector3 topF = new Vector3(cx, ridgeY, zFront);
            Vector3 topB = new Vector3(cx, ridgeY, zBack);

            mb.AddQuad(lF + up, lB + up, topB + up, topF + up, new Vector2(0, 1), new Vector2(1, 1), new Vector2(1, 0), new Vector2(0, 0), SubRoof);
            mb.AddQuad(topF + up, topB + up, rB + up, rF + up, new Vector2(0, 0), new Vector2(1, 0), new Vector2(1, 1), new Vector2(0, 1), SubRoof);
            // Front (+Z) bargeboards facing outward toward camera
            mb.AddQuad(topF, lF, lF + up, topF + up, new Vector2(0, 0), new Vector2(1.2f, 0), new Vector2(1.2f, 0.3f), new Vector2(0, 0.3f), SubTimber);
            mb.AddQuad(rF, topF, topF + up, rF + up, new Vector2(0, 0), new Vector2(1.2f, 0), new Vector2(1.2f, 0.3f), new Vector2(0, 0.3f), SubTimber);
            mb.AddTri(rF, lF, topF, new Vector2(0, 0), new Vector2(1, 0), new Vector2(0.5f, 1), SubPlaster);
        }

        static void EmitWindowWithFlowerBox(
            MeshBuilder mb, float cx, float cy, float frontZ, float w, float h,
            bool hasShutters, bool hasFlowerBox, int subFrame, int subGlow, int subFlower, int seed)
        {
            float hw = w * 0.5f;
            float hh = h * 0.5f;
            float fThick = 0.12f;

            // Outer frame
            mb.AddBox(cx - hw - fThick, cx - hw, cy - hh, cy + hh, frontZ - 0.02f, frontZ + 0.16f, subFrame);
            mb.AddBox(cx + hw, cx + hw + fThick, cy - hh, cy + hh, frontZ - 0.02f, frontZ + 0.16f, subFrame);
            mb.AddBox(cx - hw - fThick - 0.04f, cx + hw + fThick + 0.04f, cy + hh, cy + hh + fThick, frontZ - 0.02f, frontZ + 0.18f, subFrame);
            mb.AddBox(cx - hw - fThick - 0.04f, cx + hw + fThick + 0.04f, cy - hh - fThick, cy - hh, frontZ - 0.02f, frontZ + 0.22f, subFrame);

            // Recessed glowing glass pane + cross mullions
            mb.AddBox(cx - hw, cx + hw, cy - hh, cy + hh, frontZ - 0.02f, frontZ + 0.06f, subGlow);
            mb.AddBox(cx - 0.045f, cx + 0.045f, cy - hh, cy + hh, frontZ + 0.06f, frontZ + 0.11f, subFrame);
            mb.AddBox(cx - hw, cx + hw, cy - 0.045f, cy + 0.045f, frontZ + 0.06f, frontZ + 0.11f, subFrame);

            if (hasShutters)
            {
                float sw = w * 0.36f;
                mb.AddBox(cx - hw - fThick - sw, cx - hw - fThick - 0.02f, cy - hh + 0.04f, cy + hh - 0.04f, frontZ + 0.02f, frontZ + 0.14f, subFrame);
                mb.AddBox(cx + hw + fThick + 0.02f, cx + hw + fThick + sw, cy - hh + 0.04f, cy + hh - 0.04f, frontZ + 0.02f, frontZ + 0.14f, subFrame);
            }

            if (hasFlowerBox)
            {
                float boxY0 = cy - hh - fThick - 0.24f;
                float boxY1 = cy - hh - fThick + 0.02f;
                mb.AddBox(cx - hw - 0.14f, cx + hw + 0.14f, boxY0, boxY1, frontZ + 0.02f, frontZ + 0.38f, subFrame);
                // Clustered pixel foliage & colorful flower tufts sitting atop the planter
                var rng = new System.Random(seed * 997);
                int tufts = 7;
                for (int i = 0; i < tufts; i++)
                {
                    float fx = Mathf.Lerp(cx - hw - 0.04f, cx + hw + 0.04f, i / (float)(tufts - 1));
                    float fy = boxY1 + (float)rng.NextDouble() * 0.08f;
                    float fz = frontZ + 0.16f + (float)(rng.NextDouble() - 0.5) * 0.10f;
                    float r = 0.08f + (float)rng.NextDouble() * 0.05f;
                    mb.AddBox(fx - r, fx + r, boxY1 - 0.02f, fy + r * 1.4f, fz - r, fz + r, subFlower, 0.25f);
                }
            }
        }

        static void EmitSideWindow(MeshBuilder mb, float sideX, float cy, float cz, float d, float h)
        {
            float hd = d * 0.5f;
            float hh = h * 0.5f;
            float sign = sideX > 0 ? 1f : -1f;
            float xOut = sideX + sign * 0.14f;
            float xIn = sideX - sign * 0.02f;
            float x0 = Mathf.Min(xIn, xOut);
            float x1 = Mathf.Max(xIn, xOut);
            mb.AddBox(x0, x1, cy - hh - 0.10f, cy + hh + 0.10f, cz - hd - 0.10f, cz + hd + 0.10f, SubTimber);
            float gx0 = sideX > 0 ? sideX : sideX - 0.05f;
            float gx1 = sideX > 0 ? sideX + 0.05f : sideX;
            mb.AddBox(gx0, gx1, cy - hh, cy + hh, cz - hd, cz + hd, SubGlow);
        }

        static void ConfigureHeroTextures()
        {
            AssetDatabase.Refresh();
            string[] guids = AssetDatabase.FindAssets("t:Texture2D", new[] { HeroTexDir });
            foreach (string guid in guids)
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                var ti = AssetImporter.GetAtPath(path) as TextureImporter;
                if (!ti) continue;
                bool isNormal = path.EndsWith("_n.png", StringComparison.OrdinalIgnoreCase);
                TextureImporterType targetType = isNormal ? TextureImporterType.NormalMap : TextureImporterType.Default;
                FilterMode targetFilter = isNormal ? FilterMode.Bilinear : FilterMode.Point;
                bool changed = ti.textureType != targetType
                            || ti.wrapMode != TextureWrapMode.Repeat
                            || ti.filterMode != targetFilter
                            || ti.anisoLevel != 8;
                if (!changed) continue;
                ti.textureType = targetType;
                ti.wrapMode = TextureWrapMode.Repeat;
                ti.filterMode = targetFilter;
                ti.anisoLevel = 8;
                ti.mipmapEnabled = true;
                ti.SaveAndReimport();
            }
        }

        static Material[] BuildHeroMaterials()
        {
            var urpLit = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");

            Material MakePbr(string matName, string texStem, Color tint, float smoothness, float bumpScale)
            {
                string path = $"{HeroAssetsDir}/{matName}.mat";
                var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
                if (!mat || mat.shader != urpLit)
                {
                    if (mat) AssetDatabase.DeleteAsset(path);
                    mat = new Material(urpLit) { name = matName };
                    AssetDatabase.CreateAsset(mat, path);
                }
                var d = AssetDatabase.LoadAssetAtPath<Texture2D>($"{HeroTexDir}/{texStem}_d.png");
                var n = AssetDatabase.LoadAssetAtPath<Texture2D>($"{HeroTexDir}/{texStem}_n.png");
                if (d) mat.SetTexture("_BaseMap", d);
                if (n)
                {
                    mat.SetTexture("_BumpMap", n);
                    mat.SetFloat("_BumpScale", bumpScale);
                    mat.EnableKeyword("_NORMALMAP");
                }
                mat.SetColor("_BaseColor", tint);
                mat.SetFloat("_Smoothness", smoothness);
                EditorUtility.SetDirty(mat);
                return mat;
            }

            Material MakeFlat(string matName, Color baseCol, Color emitCol, float smoothness)
            {
                string path = $"{HeroAssetsDir}/{matName}.mat";
                var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
                if (!mat || mat.shader != urpLit)
                {
                    if (mat) AssetDatabase.DeleteAsset(path);
                    mat = new Material(urpLit) { name = matName };
                    AssetDatabase.CreateAsset(mat, path);
                }
                mat.SetColor("_BaseColor", baseCol);
                mat.SetFloat("_Smoothness", smoothness);
                if (emitCol.maxColorComponent > 0.01f)
                {
                    mat.EnableKeyword("_EMISSION");
                    mat.SetColor("_EmissionColor", emitCol);
                }
                EditorUtility.SetDirty(mat);
                return mat;
            }

            return new[]
            {
                MakePbr("HeroMat_Plaster", "hero_plaster", new Color(1.22f, 1.15f, 1.02f), 0.08f, 1.35f),
                MakePbr("HeroMat_RoofThatch", "hero_roof_thatch", new Color(1.32f, 1.22f, 1.04f), 0.10f, 1.65f),
                MakePbr("HeroMat_StonePlinth", "hero_stone_plinth", new Color(1.06f, 1.02f, 0.96f), 0.14f, 1.75f),
                MakePbr("HeroMat_OakTimber", "hero_oak_timber", new Color(1.15f, 1.05f, 0.92f), 0.16f, 1.45f),
                MakeFlat("HeroMat_WindowGlow", new Color(0.95f, 0.72f, 0.34f), new Color(1.85f, 1.15f, 0.38f), 0.35f),
                MakeFlat("HeroMat_BrassIron", new Color(0.28f, 0.25f, 0.22f), Color.black, 0.38f),
                MakeFlat("HeroMat_FlowerBlooms", new Color(0.90f, 0.46f, 0.34f), new Color(0.20f, 0.09f, 0.04f), 0.12f),
            };
        }

        static void EnsureFolders()
        {
            if (!AssetDatabase.IsValidFolder(HeroAssetsDir))
                AssetDatabase.CreateFolder("Assets/Valley/Pcg/Rooms", "HeroAssets");
            if (!AssetDatabase.IsValidFolder(HeroTexDir))
                AssetDatabase.CreateFolder(HeroAssetsDir, "Tex");
        }
    }
}
