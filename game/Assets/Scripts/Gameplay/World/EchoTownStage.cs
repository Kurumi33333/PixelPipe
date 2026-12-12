using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace EchoDemo
{
    /// <summary>
    /// Step 2 + 3 + Direction 3B Hero Landmarks diorama stage (§615/§616/§618, 1.75x Grand Valley):
    /// - Horizon north curtain wall upgraded with two-tier overhanging OT2 Watchtowers (重檐箭楼) &amp; double-eave main gatehouse;
    /// - 07_石砌礼拜堂 Soaring Bell-Tower Belfry Spire (hanging cast-bronze sanctuary bell + two-tier spire + iron finial cross) &amp; South Entrance Portico;
    /// - S1 Grand Chapel Stairs Citadel Threshold Archway (牌坊/城门跨廊, 8.75m clear span, 4.6m headroom, double-eave gallery &amp; 3 lanterns);
    /// - 2nd-Floor Cantilevered Timber Balconies on 03_旅舍 (Inn) &amp; 07_冒险者公会 (Guild);
    /// - Solid bevelled stone foundation podiums, 3 off-road market pergolas, 2 framing cottages &amp; festive cross-street / stair lantern garlands.
    /// </summary>
    public sealed class EchoTownStage : MonoBehaviour
    {
        public static void Boot()
        {
            if (EchoValleySceneManifest.IsAnyLoadedValleyBaked() || GameObject.Find("TownStage")) return;
            if (UnityEngine.SceneManagement.SceneManager.GetActiveScene().name == "FxLab") return;
            if (System.Array.IndexOf(System.Environment.GetCommandLineArgs(), "-nostage") >= 0) return;
            new GameObject("EchoTownStage").AddComponent<EchoTownStage>();
        }

#if UNITY_EDITOR
        public static void BakeInEditor(Transform worldGenRoot, Texture2DArray tiles)
        {
            var hostGo = new GameObject("EchoTownStage_BakeTemp");
            var host = hostGo.AddComponent<EchoTownStage>();
            host.BuildStageImmediate(worldGenRoot, tiles);
            DestroyImmediate(hostGo);
        }
#endif

        const int Beam = 1, Planks = 2, Stone = 3, Shingle = 4, Iron = -3;
        const int SubStone = 0, SubTrim = 1, SubRoof = 2, SubBronze = 3;

        class MeshBuf
        {
            public readonly List<Vector3> v = new(), n = new();
            public readonly List<Vector2> uv = new();
            public readonly List<Vector4> t = new(), tile = new();
            public readonly List<int>[] subs = { new List<int>(), new List<int>(), new List<int>(), new List<int>() };

            public void Box(int sub, Vector3 c, Vector3 r, Vector3 u, Vector3 f, Vector3 s, int layer, float size = 3f, float bump = 4f)
            {
                Vector3 hx = r * (s.x * 0.5f), hy = u * (s.y * 0.5f), hz = f * (s.z * 0.5f);
                void Quad(Vector3 nn, Vector3 ax, Vector3 ay)
                {
                    int idx = v.Count;
                    Vector3 nrm = nn.normalized, axN = ax.normalized, ayN = ay.normalized, o = c + nn;
                    Vector3[] pts = { o - ax - ay, o - ax + ay, o + ax + ay, o + ax - ay };
                    for (int k = 0; k < 4; k++)
                    {
                        v.Add(pts[k]); n.Add(nrm); uv.Add(new Vector2(0.5f, 0.5f));
                        t.Add(new Vector4(axN.x, axN.y, axN.z, 1f));
                        tile.Add(layer < 0 ? new Vector4(0f, 0f, layer, 0f) : new Vector4(Vector3.Dot(pts[k], axN) / size, Vector3.Dot(pts[k], ayN) / size, layer, bump));
                    }
                    bool flip = Vector3.Dot(Vector3.Cross(pts[1] - pts[0], pts[3] - pts[0]), nrm) < 0f;
                    if (flip)
                    {
                        subs[sub].Add(idx); subs[sub].Add(idx + 2); subs[sub].Add(idx + 1);
                        subs[sub].Add(idx); subs[sub].Add(idx + 3); subs[sub].Add(idx + 2);
                    }
                    else
                    {
                        subs[sub].Add(idx); subs[sub].Add(idx + 1); subs[sub].Add(idx + 2);
                        subs[sub].Add(idx); subs[sub].Add(idx + 2); subs[sub].Add(idx + 3);
                    }
                }
                Quad(hz, hx, hy); Quad(-hz, -hx, hy); Quad(hx, -hz, hy); Quad(-hx, hz, hy); Quad(hy, -hx, hz); Quad(-hy, hx, hz);
            }

            public void Brace(int sub, Vector3 p0, Vector3 p1, Vector3 refSide, float w, float h, int layer)
            {
                Vector3 d = p1 - p0;
                float len = d.magnitude;
                if (len < 0.02f) return;
                d /= len;
                Vector3 r = Vector3.ProjectOnPlane(refSide, d);
                if (r.sqrMagnitude < 1e-4f) r = Vector3.Cross(Vector3.up, d);
                r.Normalize();
                Vector3 u = Vector3.Cross(d, r).normalized;
                Box(sub, (p0 + p1) * 0.5f, r, u, d, new Vector3(w, h, len), layer);
            }

            public void FaceQuad(int sub, Vector3 p0, Vector3 p1, Vector3 p2, Vector3 p3, Vector3 outwardHint, int layer, float size = 3f, float bump = 3f)
            {
                Vector3 rawN = Vector3.Cross(p1 - p0, p3 - p0);
                if (rawN.sqrMagnitude < 1e-8f) return;
                if (Vector3.Dot(rawN, outwardHint) < 0f) { var tmp = p1; p1 = p3; p3 = tmp; rawN = -rawN; }
                Vector3 nrm = rawN.normalized;
                Vector3 tan = Mathf.Abs(nrm.y) > 0.94f ? Vector3.ProjectOnPlane(Vector3.right, nrm).normalized : Vector3.Cross(Vector3.up, nrm).normalized;
                if (tan.sqrMagnitude < 0.01f) tan = Vector3.right;
                Vector3 bit = Vector3.Cross(nrm, tan);
                int idx = v.Count;
                Vector3[] pts = { p0, p1, p2, p3 };
                for (int k = 0; k < 4; k++)
                {
                    v.Add(pts[k]); n.Add(nrm); uv.Add(new Vector2(0.5f, 0.5f));
                    t.Add(new Vector4(tan.x, tan.y, tan.z, 1f));
                    tile.Add(layer < 0 ? new Vector4(0f, 0f, layer, 0f) : new Vector4(Vector3.Dot(pts[k], tan) / size, Vector3.Dot(pts[k], bit) / size, layer, bump));
                }
                subs[sub].Add(idx); subs[sub].Add(idx + 1); subs[sub].Add(idx + 2);
                subs[sub].Add(idx); subs[sub].Add(idx + 2); subs[sub].Add(idx + 3);
            }

            public void FaceTri(int sub, Vector3 p0, Vector3 p1, Vector3 p2, Vector3 outwardHint, int layer, float size = 3f, float bump = 3f)
            {
                Vector3 rawN = Vector3.Cross(p1 - p0, p2 - p0);
                if (rawN.sqrMagnitude < 1e-8f) return;
                if (Vector3.Dot(rawN, outwardHint) < 0f) { var tmp = p1; p1 = p2; p2 = tmp; rawN = -rawN; }
                Vector3 nrm = rawN.normalized;
                Vector3 tan = Mathf.Abs(nrm.y) > 0.94f ? Vector3.ProjectOnPlane(Vector3.right, nrm).normalized : Vector3.Cross(Vector3.up, nrm).normalized;
                if (tan.sqrMagnitude < 0.01f) tan = Vector3.right;
                Vector3 bit = Vector3.Cross(nrm, tan);
                int idx = v.Count;
                Vector3[] pts = { p0, p1, p2 };
                for (int k = 0; k < 3; k++)
                {
                    v.Add(pts[k]); n.Add(nrm); uv.Add(new Vector2(0.5f, 0.5f));
                    t.Add(new Vector4(tan.x, tan.y, tan.z, 1f));
                    tile.Add(layer < 0 ? new Vector4(0f, 0f, layer, 0f) : new Vector4(Vector3.Dot(pts[k], tan) / size, Vector3.Dot(pts[k], bit) / size, layer, bump));
                }
                subs[sub].Add(idx); subs[sub].Add(idx + 1); subs[sub].Add(idx + 2);
            }

            public void PyramidRoof(int sub, Vector3 baseCenter, Quaternion rot, float w, float d, float h, int layer)
            {
                float hw = w * 0.5f, hd = d * 0.5f;
                Vector3 r = rot * Vector3.right, f = rot * Vector3.forward;
                Vector3 apex = baseCenter + Vector3.up * h;
                Vector3 p00 = baseCenter - r * hw - f * hd, p10 = baseCenter + r * hw - f * hd;
                Vector3 p11 = baseCenter + r * hw + f * hd, p01 = baseCenter - r * hw + f * hd;
                FaceTri(sub, p00, apex, p10, -f + Vector3.up, layer);
                FaceTri(sub, p10, apex, p11,  r + Vector3.up, layer);
                FaceTri(sub, p11, apex, p01,  f + Vector3.up, layer);
                FaceTri(sub, p01, apex, p00, -r + Vector3.up, layer);
                FaceQuad(SubTrim, p00, p10, p11, p01, Vector3.down, Planks, 3f, 4f);
            }

            /// <summary>Trapezoidal 4-slope flared roof skirt (重檐腰檐) with dark timber eave fascia, plank soffit, hip ribs &amp; upturned OT2 corner spars.</summary>
            public void FlaredSkirtRoof(Vector3 baseCenter, Quaternion rot, float botW, float botD, float topW, float topD, float h, bool cornerSpars = true)
            {
                Vector3 r = rot * Vector3.right, f = rot * Vector3.forward;
                float bw = botW * 0.5f, bd = botD * 0.5f, tw = topW * 0.5f, td = topD * 0.5f;
                Vector3 topC = baseCenter + Vector3.up * h;

                Vector3 b00 = baseCenter - r * bw - f * bd, b10 = baseCenter + r * bw - f * bd;
                Vector3 b11 = baseCenter + r * bw + f * bd, b01 = baseCenter - r * bw + f * bd;
                Vector3 t00 = topC - r * tw - f * td, t10 = topC + r * tw - f * td;
                Vector3 t11 = topC + r * tw + f * td, t01 = topC - r * tw + f * td;

                FaceQuad(SubRoof, b00, t00, t10, b10, -f + Vector3.up, Shingle);
                FaceQuad(SubRoof, b10, t10, t11, b11,  r + Vector3.up, Shingle);
                FaceQuad(SubRoof, b11, t11, t01, b01,  f + Vector3.up, Shingle);
                FaceQuad(SubRoof, b01, t01, t00, b00, -r + Vector3.up, Shingle);
                FaceQuad(SubTrim, b00, b10, b11, b01, Vector3.down, Planks, 3f, 4f);

                // Eave drip fascia ring
                foreach (float sz in new[] { -1f, 1f })
                    Box(SubTrim, baseCenter + f * (sz * bd) - Vector3.up * 0.05f, r, Vector3.up, f, new Vector3(botW + 0.12f, 0.13f, 0.12f), Beam);
                foreach (float sx in new[] { -1f, 1f })
                    Box(SubTrim, baseCenter + r * (sx * bw) - Vector3.up * 0.05f, r, Vector3.up, f, new Vector3(0.12f, 0.13f, botD + 0.12f), Beam);

                // 4 diagonal hip-ridge ribs + upturned OT2 corner eave horns
                (Vector3 bPt, Vector3 tPt, Vector3 diag)[] corners =
                {
                    (b00, t00, (-r - f).normalized),
                    (b10, t10, ( r - f).normalized),
                    (b11, t11, ( r + f).normalized),
                    (b01, t01, (-r + f).normalized),
                };
                foreach (var c in corners)
                {
                    Brace(SubTrim, c.bPt + Vector3.up * 0.03f, c.tPt + Vector3.up * 0.03f, Vector3.Cross(Vector3.up, c.diag), 0.15f, 0.12f, Stone);
                    if (cornerSpars)
                        Brace(SubTrim, c.bPt - c.diag * 0.10f, c.bPt + c.diag * 0.30f + Vector3.up * 0.16f, Vector3.Cross(Vector3.up, c.diag), 0.12f, 0.11f, Beam);
                }
            }

            /// <summary>Authentic hipped or pyramidal upper roof (歇山/攒尖顶) with eave fascia, hip ribs, main ridge beam &amp; golden/bronze ridge horns (鸱吻).</summary>
            public void HippedCrownRoof(Vector3 baseCenter, Quaternion rot, float w, float d, float h, bool goldenHorns, float finialH = 1.15f)
            {
                Vector3 r = rot * Vector3.right, f = rot * Vector3.forward;
                float hw = w * 0.5f, hd = d * 0.5f;
                float ridgeHalf = Mathf.Max(0f, (w - d) * 0.38f);
                Vector3 b00 = baseCenter - r * hw - f * hd, b10 = baseCenter + r * hw - f * hd;
                Vector3 b11 = baseCenter + r * hw + f * hd, b01 = baseCenter - r * hw + f * hd;

                // Eave fascia + dark plank soffit
                FaceQuad(SubTrim, b00, b10, b11, b01, Vector3.down, Planks, 3f, 4f);
                foreach (float sz in new[] { -1f, 1f })
                    Box(SubTrim, baseCenter + f * (sz * hd) - Vector3.up * 0.05f, r, Vector3.up, f, new Vector3(w + 0.12f, 0.13f, 0.12f), Beam);
                foreach (float sx in new[] { -1f, 1f })
                    Box(SubTrim, baseCenter + r * (sx * hw) - Vector3.up * 0.05f, r, Vector3.up, f, new Vector3(0.12f, 0.13f, d + 0.12f), Beam);

                if (ridgeHalf > 0.18f)
                {
                    Vector3 rL = baseCenter + Vector3.up * h - r * ridgeHalf;
                    Vector3 rR = baseCenter + Vector3.up * h + r * ridgeHalf;
                    FaceQuad(SubRoof, b00, rL, rR, b10, -f + Vector3.up, Shingle);
                    FaceQuad(SubRoof, b11, rR, rL, b01,  f + Vector3.up, Shingle);
                    FaceTri(SubRoof, b10, rR, b11,  r + Vector3.up, Shingle);
                    FaceTri(SubRoof, b01, rL, b00, -r + Vector3.up, Shingle);

                    // Main ridge beam & 4 hip ribs
                    Box(SubTrim, baseCenter + Vector3.up * (h + 0.05f), r, Vector3.up, f, new Vector3(ridgeHalf * 2f + 0.28f, 0.18f, 0.20f), Stone);
                    Brace(SubTrim, b00 + Vector3.up * 0.03f, rL + Vector3.up * 0.03f, -r + f, 0.14f, 0.12f, Stone);
                    Brace(SubTrim, b10 + Vector3.up * 0.03f, rR + Vector3.up * 0.03f,  r + f, 0.14f, 0.12f, Stone);
                    Brace(SubTrim, b11 + Vector3.up * 0.03f, rR + Vector3.up * 0.03f,  r - f, 0.14f, 0.12f, Stone);
                    Brace(SubTrim, b01 + Vector3.up * 0.03f, rL + Vector3.up * 0.03f, -r - f, 0.14f, 0.12f, Stone);

                    // Upturned corner eave spars
                    foreach (var (pt, dg) in new[] { (b00, (-r - f).normalized), (b10, (r - f).normalized), (b11, (r + f).normalized), (b01, (-r + f).normalized) })
                        Brace(SubTrim, pt - dg * 0.08f, pt + dg * 0.30f + Vector3.up * 0.16f, Vector3.Cross(Vector3.up, dg), 0.12f, 0.11f, Beam);

                    if (goldenHorns)
                    {
                        // Twin upturned gilt-bronze roof-ridge horns (鸱吻) at both ridge ends + central lotus finial
                        foreach (float sx in new[] { -1f, 1f })
                        {
                            Vector3 ePt = baseCenter + Vector3.up * (h + 0.10f) + r * (sx * (ridgeHalf + 0.08f));
                            Box(SubBronze, ePt + Vector3.up * 0.14f, r, Vector3.up, f, new Vector3(0.24f, 0.28f, 0.24f), Iron);
                            Brace(SubBronze, ePt + Vector3.up * 0.16f, ePt + r * (sx * 0.34f) + Vector3.up * 0.68f, f, 0.13f, 0.18f, Iron);
                            Brace(SubBronze, ePt + r * (sx * 0.28f) + Vector3.up * 0.56f, ePt + r * (sx * 0.08f) + Vector3.up * 0.84f, f, 0.09f, 0.12f, Iron);
                        }
                        if (finialH > 0.1f)
                        {
                            Vector3 mid = baseCenter + Vector3.up * (h + 0.14f);
                            Box(SubBronze, mid + Vector3.up * 0.12f, r, Vector3.up, f, new Vector3(0.30f, 0.20f, 0.30f), Iron);
                            Box(SubBronze, mid + Vector3.up * (0.20f + finialH * 0.42f), r, Vector3.up, f, new Vector3(0.09f, finialH * 0.84f, 0.09f), Iron);
                            Box(SubBronze, mid + Vector3.up * (0.22f + finialH * 0.38f), r, Vector3.up, f, new Vector3(0.22f, 0.16f, 0.22f), Iron);
                        }
                    }
                }
                else
                {
                    Vector3 apex = baseCenter + Vector3.up * h;
                    FaceTri(SubRoof, b00, apex, b10, -f + Vector3.up, Shingle);
                    FaceTri(SubRoof, b10, apex, b11,  r + Vector3.up, Shingle);
                    FaceTri(SubRoof, b11, apex, b01,  f + Vector3.up, Shingle);
                    FaceTri(SubRoof, b01, apex, b00, -r + Vector3.up, Shingle);

                    foreach (var (pt, dg) in new[] { (b00, (-r - f).normalized), (b10, (r - f).normalized), (b11, (r + f).normalized), (b01, (-r + f).normalized) })
                    {
                        Brace(SubTrim, pt + Vector3.up * 0.03f, apex + Vector3.up * 0.03f, Vector3.Cross(Vector3.up, dg), 0.14f, 0.12f, Stone);
                        Brace(SubTrim, pt - dg * 0.08f, pt + dg * 0.30f + Vector3.up * 0.16f, Vector3.Cross(Vector3.up, dg), 0.12f, 0.11f, Beam);
                    }

                    if (goldenHorns && finialH > 0.1f)
                    {
                        Box(SubTrim, apex + Vector3.up * 0.08f, r, Vector3.up, f, new Vector3(0.42f, 0.18f, 0.42f), Stone);
                        Box(SubBronze, apex + Vector3.up * 0.24f, r, Vector3.up, f, new Vector3(0.26f, 0.22f, 0.26f), Iron);
                        Box(SubBronze, apex + Vector3.up * (0.28f + finialH * 0.5f), r, Vector3.up, f, new Vector3(0.085f, finialH, 0.085f), Iron);
                        Box(SubBronze, apex + Vector3.up * (0.30f + finialH * 0.45f), r, Vector3.up, f, new Vector3(0.22f, 0.14f, 0.22f), Iron);
                        // 4 small bronze horn scrolls around spire base
                        foreach (var dg in new[] { r, -r, f, -f })
                            Brace(SubBronze, apex + Vector3.up * 0.16f, apex + dg * 0.34f + Vector3.up * 0.48f, Vector3.Cross(Vector3.up, dg), 0.08f, 0.10f, Iron);
                    }
                }
            }

            public Mesh ToMesh(string name)
            {
                var m = new Mesh { name = name, indexFormat = IndexFormat.UInt32 };
                m.SetVertices(v); m.SetNormals(n); m.SetUVs(0, uv); m.SetTangents(t); m.SetUVs(3, tile);
                m.subMeshCount = subs.Length;
                for (int s = 0; s < subs.Length; s++) m.SetTriangles(subs[s], s, false);
                m.RecalculateBounds();
                return m;
            }
        }

        float[,,] splat;
        int sRes, sLayers;
        Vector3 tOrg, tSize;
        readonly int[] roadLayers = { 2, 3, 4 };
        readonly List<int> dirtOnlyLayers = new();

        float RoadWeight(float wx, float wz)
        {
            // Inside the sculpted 3D terrace mesh, cobble plazas & stairs are guarded by ShouldClearGrass + r < 14m;
            // only true dirt cart-tracks (not the hidden terrain's obsolete 1.0x cobble patch) count as roads.
            if (EchoTerraceScene.InTerraceRegion(wx, wz))
            {
                if (wx * wx + wz * wz < 14.0f * 14.0f) return 1f;
                float dw = 0f;
                if (splat != null && dirtOnlyLayers.Count > 0)
                {
                    int tx = Mathf.Clamp(Mathf.RoundToInt((wx - tOrg.x) / tSize.x * (sRes - 1)), 0, sRes - 1);
                    int tz = Mathf.Clamp(Mathf.RoundToInt((wz - tOrg.z) / tSize.z * (sRes - 1)), 0, sRes - 1);
                    foreach (int dl in dirtOnlyLayers) if (dl < sLayers) dw += splat[tz, tx, dl];
                }
                // Procedural sculpted dirt tracks on VillageTerraces_OT2
                if (wx >= -51f && wx <= -9.5f && Mathf.Abs(wz - (-4.9f + Mathf.Sin(wx * 0.10f))) < 3.4f) dw = Mathf.Max(dw, 1f);
                if (wz >= -38.5f && wz <= 33.5f && Mathf.Abs(wx - (-20.3f + 1.6f * Mathf.Sin(wz * 0.09f))) < 3.2f) dw = Mathf.Max(dw, 1f);
                if (wx >= -29f && wx <= -4.5f && wz >= -40.8f && wz <= -30.2f) dw = Mathf.Max(dw, 1f);
                if (wz >= -61f && wz <= -2f && Mathf.Abs(wx - (-56.0f + 3.0f * Mathf.Cos(wz * 0.09f))) < 3.4f) dw = Mathf.Max(dw, 1f);
                return dw;
            }

            if (splat == null) return 0f;
            int x = Mathf.Clamp(Mathf.RoundToInt((wx - tOrg.x) / tSize.x * (sRes - 1)), 0, sRes - 1);
            int z = Mathf.Clamp(Mathf.RoundToInt((wz - tOrg.z) / tSize.z * (sRes - 1)), 0, sRes - 1);
            float sum = 0f;
            foreach (int i in roadLayers) if (i < sLayers) sum += splat[z, x, i];
            return sum;
        }

        bool FootprintClear(float cx, float cz, float radius)
        {
            if (cx > 18.5f && cx < 48.0f) return false; // stay clear of 1.75x river shore / banks
            float gy = EchoTerrain.Height(cx, cz);
            if (gy < EchoTerrain.WaterY + 0.4f) return false;

            float minG = gy, maxG = gy;
            float step = Mathf.Max(1.1f, radius * 0.5f);
            for (float dx = -radius; dx <= radius + 0.01f; dx += step)
            {
                for (float dz = -radius; dz <= radius + 0.01f; dz += step)
                {
                    float px = cx + dx, pz = cz + dz;
                    if (EchoTerraceScene.ShouldClearGrass(px, pz)) return false;
                    if (RoadWeight(px, pz) > 0.14f) return false;
                }
            }
            for (int sx = -1; sx <= 1; sx++)
                for (int sz = -1; sz <= 1; sz++)
                {
                    float g = EchoTerrain.Height(cx + sx * radius * 0.72f, cz + sz * radius * 0.72f);
                    minG = Mathf.Min(minG, g);
                    maxG = Mathf.Max(maxG, g);
                }
            if (minG < EchoTerrain.WaterY + 0.35f || maxG - minG > 0.22f) return false;
            return !Physics.CheckSphere(new Vector3(cx, gy + radius * 0.45f, cz), radius * 0.80f, ~(1 << EchoTerrain.WalkLayer), QueryTriggerInteraction.Ignore);
        }

        IEnumerator Start()
        {
            yield return new WaitForSecondsRealtime(0.65f);
            var ter = EchoTerrain.T;
            if (!ter || !ter.terrainData) { Destroy(gameObject); yield break; }

            Texture2DArray tiles = null;
            for (int i = 0; i < 10 && !tiles; i++)
            {
                foreach (var a in Resources.FindObjectsOfTypeAll<Texture2DArray>())
                    if (a && a.name == "EchoTiles") { tiles = a; break; }
                if (!tiles) yield return new WaitForSecondsRealtime(0.15f);
            }
            BuildStageImmediate(null, tiles);
            Destroy(gameObject);
        }

        void BuildStageImmediate(Transform mountParent, Texture2DArray tiles)
        {
            var ter = EchoTerrain.T;
            if (!ter || !ter.terrainData) return;

            var td = ter.terrainData;
            dirtOnlyLayers.Clear();
            tOrg = ter.transform.position; tSize = td.size; sRes = td.alphamapResolution; sLayers = td.alphamapLayers;
            splat = td.GetAlphamaps(0, 0, sRes, sRes);
            var tLayers = td.terrainLayers;
            for (int i = 0; i < tLayers.Length; i++)
            {
                string layerName = tLayers[i] ? tLayers[i].name.ToLowerInvariant() : "";
                if (layerName.Contains("dirt") || layerName.Contains("path")) dirtOnlyLayers.Add(i);
            }
            if (dirtOnlyLayers.Count == 0) dirtOnlyLayers.Add(2);

            Material kit = null;
            foreach (var m in Resources.FindObjectsOfTypeAll<Material>())
                if (m && m.shader && m.shader.name == "Echo/KitLit") { kit = m; break; }
            if (!tiles || !kit) { Debug.LogWarning("[TownStage] EchoTiles or Echo/KitLit missing"); return; }

            Material MakeMat(string name, Color col, float smooth = 0.04f)
            {
                var mat = new Material(kit) { name = name };
                mat.EnableKeyword("_ECHO_MATTILES");
                mat.SetTexture("_EchoTiles", tiles);
                mat.SetTexture("_BaseMap", Texture2D.whiteTexture);
                mat.SetColor("_BaseColor", col);
                mat.DisableKeyword("_SPECULARHIGHLIGHTS_OFF");
                mat.DisableKeyword("_ENVIRONMENTREFLECTIONS_OFF");
                if (mat.HasProperty("_SpecularHighlights")) mat.SetFloat("_SpecularHighlights", 1f);
                if (mat.HasProperty("_EnvironmentReflections")) mat.SetFloat("_EnvironmentReflections", 1f);
                if (mat.HasProperty("_Smoothness")) mat.SetFloat("_Smoothness", smooth);
                return mat;
            }

            var matWallStone  = MakeMat("StageWallStone (Tiles)",  new Color(0.56f, 0.52f, 0.46f));
            var matDarkTrim   = MakeMat("StageDarkTrim (Tiles)",   new Color(0.26f, 0.25f, 0.27f));
            var matRoofSlate  = MakeMat("StageRoofSlate (Tiles)",  new Color(0.47f, 0.31f, 0.24f), 0f);
            var matGiltBronze = MakeMat("StageGiltBronze (Tiles)", new Color(0.78f, 0.58f, 0.24f), 0.42f);
            Material[] stageMats = { matWallStone, matDarkTrim, matRoofSlate, matGiltBronze };

            var glowMat = new Material(Shader.Find("Universal Render Pipeline/Unlit")) { name = "GarlandLanternGlow" };
            glowMat.SetColor("_BaseColor", new Color(1.75f, 0.48f, 0.15f, 1f));

            var root = new GameObject("TownStage").transform;
            if (mountParent) root.SetParent(mountParent, false);
            var mb = new MeshBuf();
            var lv = new List<Vector3>(); var ln = new List<Vector3>(); var luv = new List<Vector2>(); var lt = new List<int>();

            BuildBackdropCurtainWall(mb, lv, ln, luv, lt);
            BuildGrandStairThresholdArch(mb, root, lv, ln, luv, lt);
            int awnings = BuildOffRoadAwnings(mb, root, lv, ln, luv, lt);
            int fillers = PlaceOffRoadFillerCottages(root);
            Physics.SyncTransforms();
            int foundations = AnchorHillsideBuildings(mb);
            bool chapelSpire = BuildChapelBellTower(mb, lv, ln, luv, lt);
            int balconies = BuildLandmarkBalconies(mb, lv, ln, luv, lt);
            int posts = 0;
            int garlands = BuildLanternGarlands(mb, root, lv, ln, luv, lt, out posts);

            if (lt.Count > 0)
            {
                var lgo = new GameObject("TownLanternGarlands");
                lgo.transform.SetParent(root, false);
                var lm = new Mesh { name = "GarlandLanternCores", indexFormat = IndexFormat.UInt32 };
                lm.SetVertices(lv); lm.SetNormals(ln); lm.SetUVs(0, luv); lm.SetTriangles(lt, 0); lm.RecalculateBounds();
                lgo.AddComponent<MeshFilter>().sharedMesh = lm;
                var lmr = lgo.AddComponent<MeshRenderer>();
                lmr.sharedMaterial = glowMat;
                lmr.shadowCastingMode = ShadowCastingMode.Off;
            }

            var mf = root.gameObject.AddComponent<MeshFilter>();
            mf.sharedMesh = mb.ToMesh("TownStageGeometry");
            var mr = root.gameObject.AddComponent<MeshRenderer>();
            mr.sharedMaterials = stageMats;
            mr.shadowCastingMode = ShadowCastingMode.On;
            mr.receiveShadows = true;

            Debug.Log($"[TownStage] Hero OT2 landmarks built: double-eave north watchtowers/gatehouse, chapelBellTower={chapelSpire}, S1 threshold gatehouse, {balconies} landmark balconies, {foundations} podiums, {awnings} pergolas, {fillers} cottages, {garlands} garlands on {posts} posts");
        }

        static void AddGlowCube(List<Vector3> lv, List<Vector3> ln, List<Vector2> luv, List<int> lt, Vector3 lc, Vector3 halfExt)
        {
            Vector3 hx = Vector3.right * halfExt.x, hy = Vector3.up * halfExt.y, hz = Vector3.forward * halfExt.z;
            void LQuad(Vector3 nn, Vector3 ax, Vector3 ay)
            {
                int idx = lv.Count;
                Vector3 o = lc + nn;
                lv.Add(o - ax - ay); lv.Add(o - ax + ay); lv.Add(o + ax + ay); lv.Add(o + ax - ay);
                for (int q = 0; q < 4; q++) { ln.Add(nn.normalized); luv.Add(Vector2.zero); }
                lt.Add(idx); lt.Add(idx + 1); lt.Add(idx + 2); lt.Add(idx); lt.Add(idx + 2); lt.Add(idx + 3);
            }
            LQuad(hz, -hx, hy); LQuad(-hz, hx, hy); LQuad(hx, hz, hy); LQuad(-hx, -hz, hy); LQuad(hy, hx, hz); LQuad(-hy, -hx, hz);
        }

        static void AddHangingLantern(MeshBuf mb, List<Vector3> lv, List<Vector3> ln, List<Vector2> luv, List<int> lt, Vector3 hookPos, float scale = 1f)
        {
            float s = scale;
            Vector3 r45 = new Vector3(0.7071f, 0f, 0.7071f), f45 = new Vector3(-0.7071f, 0f, 0.7071f);
            mb.Box(SubTrim, hookPos - Vector3.up * (0.09f * s), Vector3.right, Vector3.up, Vector3.forward, new Vector3(0.032f * s, 0.18f * s, 0.032f * s), Iron);
            mb.Box(SubTrim, hookPos - Vector3.up * (0.19f * s), Vector3.right, Vector3.up, Vector3.forward, new Vector3(0.25f * s, 0.048f * s, 0.25f * s), Iron);
            mb.Box(SubTrim, hookPos - Vector3.up * (0.19f * s), r45, Vector3.up, f45, new Vector3(0.25f * s, 0.045f * s, 0.25f * s), Iron);
            mb.Box(SubTrim, hookPos - Vector3.up * (0.47f * s), Vector3.right, Vector3.up, Vector3.forward, new Vector3(0.21f * s, 0.042f * s, 0.21f * s), Iron);
            mb.Box(SubTrim, hookPos - Vector3.up * (0.47f * s), r45, Vector3.up, f45, new Vector3(0.21f * s, 0.040f * s, 0.21f * s), Iron);
            foreach (float sx in new[] { -0.08f * s, 0.08f * s })
                foreach (float sz in new[] { -0.08f * s, 0.08f * s })
                    mb.Box(SubTrim, hookPos + new Vector3(sx, -0.33f * s, sz), Vector3.right, Vector3.up, Vector3.forward, new Vector3(0.022f * s, 0.24f * s, 0.022f * s), Iron);
            AddGlowCube(lv, ln, luv, lt, hookPos - Vector3.up * (0.33f * s), new Vector3(0.145f * s, 0.125f * s, 0.145f * s));
        }

        /// <summary>Locates a landmark building root and returns its world AABB plus true world-space mesh vertices.</summary>
        static bool FindLandmarkVertices(string prefix, out Transform rootTr, out Bounds worldB, out List<Vector3> worldVerts)
        {
            rootTr = null;
            worldB = default;
            worldVerts = new List<Vector3>();

            foreach (var r in FindObjectsByType<MeshRenderer>(FindObjectsSortMode.None))
            {
                if (!r || !r.enabled || !r.gameObject.activeInHierarchy) continue;
                if (r.name.Contains("(StageCluster)") || r.name.StartsWith("Kit_") || r.name == "House details" || r.name.StartsWith("Window")) continue;
                bool direct = r.name.StartsWith(prefix);
                bool parentMatch = r.transform.parent && r.transform.parent.name.StartsWith(prefix);
                if (!direct && !parentMatch) continue;
                rootTr = parentMatch ? r.transform.parent : r.transform;
                break;
            }
            if (!rootTr) return false;

            bool first = true;
            foreach (var r in rootTr.GetComponentsInChildren<MeshRenderer>(false))
            {
                if (!r || !r.enabled || r.name.StartsWith("Kit_") || r.name == "House details" || r.name.StartsWith("Window") || r.name.StartsWith("Wall foot")) continue;
                if (first) { worldB = r.bounds; first = false; }
                else worldB.Encapsulate(r.bounds);

                var mf = r.GetComponent<MeshFilter>();
                if (mf && mf.sharedMesh && mf.sharedMesh.isReadable)
                {
                    var vs = mf.sharedMesh.vertices;
                    var l2w = mf.transform.localToWorldMatrix;
                    for (int i = 0; i < vs.Length; i++) worldVerts.Add(l2w.MultiplyPoint3x4(vs[i]));
                }
            }
            return !first;
        }

        // ========================================================================================================
        // 1. 07_石砌礼拜堂 Soaring Bell-Tower Belfry Spire & South Entrance Portico
        // ========================================================================================================
        bool BuildChapelBellTower(MeshBuf mb, List<Vector3> lv, List<Vector3> ln, List<Vector2> luv, List<int> lt)
        {
            if (!FindLandmarkVertices("07_石砌礼拜堂", out var chapelTr, out var b, out var wVerts))
            {
                Debug.LogWarning("[TownStage] 07_石砌礼拜堂 not found for Bell-Tower upgrade");
                return false;
            }

            Quaternion yawRot = Quaternion.Euler(0f, chapelTr.eulerAngles.y, 0f);
            Vector3 axA = yawRot * Vector3.right;
            Vector3 axB = yawRot * Vector3.forward;
            // Orient southDir to match the Chapel's south doorway (-Z facing Chapel Forecourt & S1)
            Vector3 southDir = Mathf.Abs(Vector3.Dot(axB, Vector3.back)) >= Mathf.Abs(Vector3.Dot(axA, Vector3.back))
                ? (Vector3.Dot(axB, Vector3.back) >= 0f ? axB : -axB)
                : (Vector3.Dot(axA, Vector3.back) >= 0f ? axA : -axA);
            Vector3 northDir = -southDir;
            Vector3 eastDir = Vector3.Cross(Vector3.up, northDir).normalized;
            Quaternion spireRot = Quaternion.LookRotation(northDir, Vector3.up);

            float floorY = b.min.y;
            float apexY = b.max.y;
            Vector3 centerXZ = new Vector3(b.center.x, 0f, b.center.z);

            // Detect exact roof ridge centerline & north-south span from top vertices
            float ridgeLatSum = 0f; int ridgeCnt = 0;
            float ridgeNMin = 1e9f, ridgeNMax = -1e9f;
            float southWallDist = 0f;
            bool hasVerts = wVerts.Count >= 40;
            if (hasVerts)
            {
                float topBandY = apexY - Mathf.Max(0.45f, b.size.y * 0.08f);
                var southBins = new Dictionary<int, int>();
                float maxSouthExt = -1e9f;
                for (int i = 0; i < wVerts.Count; i++)
                {
                    Vector3 wp = wVerts[i];
                    float h = wp.y - floorY;
                    Vector3 rel = new Vector3(wp.x - centerXZ.x, 0f, wp.z - centerXZ.z);
                    float nCoord = Vector3.Dot(rel, northDir);
                    float eCoord = Vector3.Dot(rel, eastDir);
                    if (wp.y >= topBandY)
                    {
                        ridgeLatSum += eCoord;
                        ridgeCnt++;
                        ridgeNMin = Mathf.Min(ridgeNMin, nCoord);
                        ridgeNMax = Mathf.Max(ridgeNMax, nCoord);
                    }
                    if (h >= 0.35f && h <= 2.3f)
                    {
                        float sCoord = -nCoord;
                        maxSouthExt = Mathf.Max(maxSouthExt, sCoord);
                    }
                }
                for (int i = 0; i < wVerts.Count; i++)
                {
                    Vector3 wp = wVerts[i];
                    float h = wp.y - floorY;
                    if (h < 0.35f || h > 2.3f) continue;
                    float sCoord = -Vector3.Dot(new Vector3(wp.x - centerXZ.x, 0f, wp.z - centerXZ.z), northDir);
                    if (Mathf.Abs(sCoord - maxSouthExt) > 1.1f) continue;
                    int bin = Mathf.RoundToInt(sCoord / 0.05f);
                    southBins[bin] = southBins.TryGetValue(bin, out int c) ? c + 1 : 1;
                }
                int bestBin = 0, bestCnt = 0;
                foreach (var kv in southBins) if (kv.Value > bestCnt) { bestCnt = kv.Value; bestBin = kv.Key; }
                southWallDist = bestCnt > 0 ? bestBin * 0.05f : Mathf.Abs(Vector3.Dot(b.extents, southDir)) * 0.90f;
            }
            else
            {
                float halfN = Mathf.Abs(northDir.x) * b.extents.x + Mathf.Abs(northDir.z) * b.extents.z;
                ridgeNMin = -halfN * 0.85f;
                ridgeNMax =  halfN * 0.85f;
                southWallDist = halfN * 0.90f;
            }

            float ridgeEast = ridgeCnt > 0 ? ridgeLatSum / ridgeCnt : 0f;
            float ridgeSpanN = Mathf.Max(4.0f, ridgeNMax - ridgeNMin);
            float spireNorth = Mathf.Clamp(Mathf.Lerp(0f, ridgeNMax, 0.42f), ridgeNMin + 2.0f, ridgeNMax - 2.0f);
            Vector3 spireXZ = centerXZ + eastDir * ridgeEast + northDir * spireNorth;

            // Sample exact roof peak height right around the belfry footprint
            float localPeakY = apexY;
            if (hasVerts)
            {
                float bestY = -1e9f;
                for (int i = 0; i < wVerts.Count; i++)
                {
                    Vector3 wp = wVerts[i];
                    float dx = wp.x - spireXZ.x, dz = wp.z - spireXZ.z;
                    if (dx * dx + dz * dz < 1.8f * 1.8f) bestY = Mathf.Max(bestY, wp.y);
                }
                if (bestY > floorY + 3f) localPeakY = bestY;
            }

            // ---- A. Monumental Bell-Tower Spire straddling the rear/north-center roof ridge ----
            const float belfryW = 2.80f;
            float baseBotY = localPeakY - 2.75f; // Sunk deeply into both pitched roof slopes so zero air gap
            float baseTopY = localPeakY + 1.55f;
            float baseH = baseTopY - baseBotY;
            Vector3 belfryC = new Vector3(spireXZ.x, 0f, spireXZ.z);

            // 1) Square coursed-stone lower belfry base (2.8m x 2.8m) + roof saddle flashing + corner pilasters + blind arches + water-table cornice
            mb.Box(SubStone, belfryC + Vector3.up * ((baseBotY + baseTopY) * 0.5f), eastDir, Vector3.up, northDir, new Vector3(belfryW, baseH, belfryW), Stone);
            mb.Box(SubTrim,  belfryC + Vector3.up * (localPeakY - 0.32f), eastDir, Vector3.up, northDir, new Vector3(belfryW + 0.28f, 0.34f, belfryW + 0.28f), Stone);
            foreach (float sx in new[] { -1f, 1f })
                foreach (float sz in new[] { -1f, 1f })
                    mb.Box(SubStone, belfryC + eastDir * (sx * 1.32f) + northDir * (sz * 1.32f) + Vector3.up * ((localPeakY - 0.8f + baseTopY) * 0.5f),
                        eastDir, Vector3.up, northDir, new Vector3(0.32f, baseTopY - (localPeakY - 0.8f), 0.32f), Stone);
            // Stepped stone cornice & dark-timber gallery deck sill at baseTopY
            mb.Box(SubStone, belfryC + Vector3.up * (baseTopY + 0.11f), eastDir, Vector3.up, northDir, new Vector3(belfryW + 0.34f, 0.22f, belfryW + 0.34f), Stone);
            mb.Box(SubTrim,  belfryC + Vector3.up * (baseTopY + 0.27f), eastDir, Vector3.up, northDir, new Vector3(belfryW + 0.18f, 0.12f, belfryW + 0.18f), Beam);

            // 2) Open 4-post dark-timber arched belfry gallery (2.6m tall) + carved parapet + cast-bronze sanctuary bell + warm lantern core
            float galBotY = baseTopY + 0.33f;
            const float galH = 2.60f;
            float galTopY = galBotY + galH;
            const float postOff = 1.15f;

            foreach (float sx in new[] { -1f, 1f })
                foreach (float sz in new[] { -1f, 1f })
                {
                    Vector3 pCol = belfryC + eastDir * (sx * postOff) + northDir * (sz * postOff);
                    mb.Box(SubStone, pCol + Vector3.up * (galBotY + 0.14f), eastDir, Vector3.up, northDir, new Vector3(0.40f, 0.28f, 0.40f), Stone);
                    mb.Box(SubTrim,  pCol + Vector3.up * (galBotY + galH * 0.5f), eastDir, Vector3.up, northDir, new Vector3(0.28f, galH, 0.28f), Beam);
                    mb.Box(SubTrim,  pCol + Vector3.up * (galTopY - 0.12f), eastDir, Vector3.up, northDir, new Vector3(0.38f, 0.22f, 0.38f), Beam);
                }

            // Belfry gallery balustrade & arched timber spandrels on all 4 sides
            (Vector3 faceOut, Vector3 faceRight)[] fourFaces =
            {
                ( southDir,  eastDir),
                ( northDir, -eastDir),
                ( eastDir,   northDir),
                (-eastDir,  -northDir),
            };
            foreach (var (fOut, fRight) in fourFaces)
            {
                Vector3 fCenter = belfryC + fOut * postOff;
                // Low balustrade rail + vertical balusters
                mb.Box(SubTrim, fCenter + Vector3.up * (galBotY + 0.56f), fRight, Vector3.up, fOut, new Vector3(2.10f, 0.10f, 0.13f), Beam);
                mb.Box(SubTrim, fCenter + Vector3.up * (galBotY + 0.10f), fRight, Vector3.up, fOut, new Vector3(2.10f, 0.10f, 0.13f), Beam);
                for (int bi = -2; bi <= 2; bi++)
                    mb.Box(SubTrim, fCenter + fRight * (bi * 0.38f) + Vector3.up * (galBotY + 0.33f), fRight, Vector3.up, fOut, new Vector3(0.08f, 0.44f, 0.08f), Beam);

                // Upper ring architrave + arched timber knee-braces + keystone boss
                mb.Box(SubTrim, fCenter + Vector3.up * (galTopY - 0.11f), fRight, Vector3.up, fOut, new Vector3(2.66f, 0.22f, 0.24f), Beam);
                foreach (float sgn in new[] { -1f, 1f })
                {
                    Vector3 a0 = fCenter + fRight * (sgn * (postOff - 0.10f)) + Vector3.up * (galTopY - 0.92f);
                    Vector3 a1 = fCenter + fRight * (sgn * 0.44f) + Vector3.up * (galTopY - 0.24f);
                    Vector3 a2 = fCenter + fRight * (sgn * 0.05f) + Vector3.up * (galTopY - 0.16f);
                    mb.Brace(SubTrim, a0, a1, fOut, 0.14f, 0.16f, Beam);
                    mb.Brace(SubTrim, a1, a2, fOut, 0.14f, 0.14f, Beam);
                }
                mb.Box(SubStone, fCenter + Vector3.up * (galTopY - 0.18f), fRight, Vector3.up, fOut, new Vector3(0.20f, 0.26f, 0.28f), Stone);
            }

            // Hanging Cast-Bronze Sanctuary Bell + Heavy Timber Yoke + Warm Glowing Belfry Sanctuary Core
            Vector3 yokeC = belfryC + Vector3.up * (galTopY - 0.32f);
            mb.Box(SubTrim, yokeC, eastDir, Vector3.up, northDir, new Vector3(2.15f, 0.22f, 0.26f), Beam);
            mb.Box(SubTrim, yokeC, eastDir, Vector3.up, northDir, new Vector3(0.36f, 0.28f, 0.32f), Iron);

            Quaternion spireRot45 = spireRot * Quaternion.Euler(0f, 45f, 0f);
            Vector3 e45 = spireRot45 * Vector3.right, n45 = spireRot45 * Vector3.forward;
            float bellTopY = galTopY - 0.48f;
            // Stepped octagonal cast-bronze bell profile (crown -> shoulder -> waist -> flared sound-bow rim + iron clapper)
            (float dy, float w, float h)[] bellRings =
            {
                (-0.10f, 0.46f, 0.18f),
                (-0.32f, 0.68f, 0.28f),
                (-0.62f, 0.84f, 0.34f),
                (-0.92f, 1.12f, 0.26f),
                (-1.06f, 1.24f, 0.11f),
            };
            foreach (var br in bellRings)
            {
                Vector3 bc = belfryC + Vector3.up * (bellTopY + br.dy);
                mb.Box(SubBronze, bc, eastDir, Vector3.up, northDir, new Vector3(br.w, br.h, br.w), Iron);
                mb.Box(SubBronze, bc, e45,     Vector3.up, n45,      new Vector3(br.w, br.h * 0.98f, br.w), Iron);
            }
            mb.Box(SubTrim, belfryC + Vector3.up * (bellTopY - 1.20f), eastDir, Vector3.up, northDir, new Vector3(0.22f, 0.24f, 0.22f), Iron);
            // Warm sanctuary lantern core illuminating the open belfry interior
            AddGlowCube(lv, ln, luv, lt, belfryC + Vector3.up * (galBotY + 0.95f), new Vector3(0.26f, 0.30f, 0.26f));

            // 3) Two-tier overhanging pitched slate spire (4.2m tall) + wrought-iron finial cross
            // Tier 1: Wide flared lower roof skirt (3.78m -> 1.86m, height 1.32m)
            mb.FlaredSkirtRoof(belfryC + Vector3.up * galTopY, spireRot, 3.78f, 3.78f, 1.86f, 1.86f, 1.32f, true);

            // Intermediate louvered spire lantern collar (0.52m tall)
            float collarBotY = galTopY + 1.32f;
            mb.Box(SubTrim, belfryC + Vector3.up * (collarBotY + 0.26f), eastDir, Vector3.up, northDir, new Vector3(1.74f, 0.52f, 1.74f), Beam);
            mb.Box(SubStone, belfryC + Vector3.up * (collarBotY + 0.54f), eastDir, Vector3.up, northDir, new Vector3(1.94f, 0.12f, 1.94f), Stone);
            AddGlowCube(lv, ln, luv, lt, belfryC + Vector3.up * (collarBotY + 0.26f), new Vector3(0.20f, 0.16f, 0.20f));

            // Tier 2: Steep soaring upper slate spire (2.48m -> apex, height 2.38m -> total spire 4.22m!)
            float upperSpireBaseY = collarBotY + 0.56f;
            const float upperSpireH = 2.38f;
            mb.HippedCrownRoof(belfryC + Vector3.up * upperSpireBaseY, spireRot, 2.48f, 2.48f, upperSpireH, false, 0f);

            // Wrought-iron & gilded bronze finial cross crowning the spire apex
            Vector3 crossBase = belfryC + Vector3.up * (upperSpireBaseY + upperSpireH);
            mb.Box(SubStone,  crossBase + Vector3.up * 0.08f, eastDir, Vector3.up, northDir, new Vector3(0.36f, 0.18f, 0.36f), Stone);
            mb.Box(SubBronze, crossBase + Vector3.up * 0.24f, eastDir, Vector3.up, northDir, new Vector3(0.22f, 0.20f, 0.22f), Iron);
            mb.Box(SubTrim,   crossBase + Vector3.up * 0.92f, eastDir, Vector3.up, northDir, new Vector3(0.085f, 1.38f, 0.085f), Iron);
            mb.Box(SubTrim,   crossBase + Vector3.up * 1.18f, eastDir, Vector3.up, northDir, new Vector3(0.82f, 0.085f, 0.085f), Iron);
            mb.Box(SubBronze, crossBase + Vector3.up * 1.18f, eastDir, Vector3.up, northDir, new Vector3(0.16f, 0.16f, 0.14f), Iron);
            mb.Box(SubBronze, crossBase + Vector3.up * 1.64f, eastDir, Vector3.up, northDir, new Vector3(0.14f, 0.16f, 0.14f), Iron);
            foreach (float sx in new[] { -1f, 1f })
            {
                mb.Box(SubBronze, crossBase + eastDir * (sx * 0.43f) + Vector3.up * 1.18f, eastDir, Vector3.up, northDir, new Vector3(0.14f, 0.14f, 0.14f), Iron);
                mb.Brace(SubTrim, crossBase + Vector3.up * 0.90f, crossBase + eastDir * (sx * 0.24f) + Vector3.up * 1.16f, northDir, 0.045f, 0.045f, Iron);
            }

            // ---- B. South Doorway Stone-Pillared & Timber-Gabled Entrance Portico (3.4m wide, 1.8m south projection, 3.22m clear height, ZERO collider) ----
            Vector3 wallDoorBase = centerXZ + southDir * southWallDist;
            float portGroundY = EchoTerrain.Height(wallDoorBase.x + southDir.x * 0.9f, wallDoorBase.z + southDir.z * 0.9f);
            if (portGroundY < floorY - 1.2f) portGroundY = floorY;

            const float portW = 3.40f, portProj = 1.80f, clearH = 3.24f;
            const float pillarHalfSpan = (portW - 0.44f) * 0.5f; // 1.48m -> outer width = 3.40m, inner clear width = 2.52m!
            Vector3 portOrigin = new Vector3(wallDoorBase.x, portGroundY, wallDoorBase.z);

            // Twin front coursed-stone pillars + rear wall-engaged stone pilasters (sunk -0.65m into forecourt cobbles)
            foreach (float sx in new[] { -1f, 1f })
            {
                Vector3 frontP = portOrigin + eastDir * (sx * pillarHalfSpan) + southDir * (portProj - 0.22f);
                Vector3 rearP  = portOrigin + eastDir * (sx * pillarHalfSpan) + southDir * 0.12f;

                // Front free-standing stone pillar
                mb.Box(SubStone, frontP + Vector3.up * 0.02f, eastDir, Vector3.up, southDir, new Vector3(0.66f, 1.34f, 0.66f), Stone);
                mb.Box(SubTrim,  frontP + Vector3.up * 0.72f, eastDir, Vector3.up, southDir, new Vector3(0.56f, 0.10f, 0.56f), Stone);
                mb.Box(SubStone, frontP + Vector3.up * (0.77f + (clearH - 0.99f) * 0.5f), eastDir, Vector3.up, southDir, new Vector3(0.44f, clearH - 0.99f, 0.44f), Stone);
                mb.Box(SubStone, frontP + Vector3.up * (clearH - 0.11f), eastDir, Vector3.up, southDir, new Vector3(0.58f, 0.22f, 0.58f), Stone);

                // Rear engaged stone pilaster
                mb.Box(SubStone, rearP + Vector3.up * (clearH * 0.5f - 0.2f), eastDir, Vector3.up, southDir, new Vector3(0.46f, clearH + 0.4f, 0.34f), Stone);

                // Side architrave beam & diagonal knee-brace along projection
                mb.Box(SubTrim, portOrigin + eastDir * (sx * pillarHalfSpan) + southDir * (portProj * 0.5f - 0.05f) + Vector3.up * (clearH + 0.12f),
                    eastDir, Vector3.up, southDir, new Vector3(0.26f, 0.24f, portProj + 0.26f), Beam);
                mb.Brace(SubTrim,
                    frontP + Vector3.up * (clearH - 0.68f) - southDir * 0.06f,
                    frontP + Vector3.up * (clearH + 0.02f) - southDir * 0.66f,
                    eastDir, 0.15f, 0.15f, Beam);
            }

            // Front & rear tie lintels at y = portGroundY + 3.24m (bottom strictly >= 3.24m headroom!) + Tudor arch knee-braces
            Vector3 frontHeader = portOrigin + southDir * (portProj - 0.22f) + Vector3.up * (clearH + 0.13f);
            mb.Box(SubTrim, frontHeader, eastDir, Vector3.up, southDir, new Vector3(portW + 0.26f, 0.26f, 0.28f), Beam);
            mb.Box(SubTrim, portOrigin + southDir * 0.04f + Vector3.up * (clearH + 0.13f), eastDir, Vector3.up, southDir, new Vector3(portW + 0.26f, 0.26f, 0.24f), Beam);
            foreach (float sx in new[] { -1f, 1f })
            {
                mb.Brace(SubTrim,
                    portOrigin + eastDir * (sx * (pillarHalfSpan - 0.16f)) + southDir * (portProj - 0.22f) + Vector3.up * (clearH - 0.58f),
                    portOrigin + eastDir * (sx * 0.72f) + southDir * (portProj - 0.22f) + Vector3.up * (clearH + 0.02f),
                    southDir, 0.15f, 0.16f, Beam);
            }

            // Pitched Gable Roof over the Portico (width 3.92m, length 2.08m engaged 0.16m into Chapel south wall, rise 1.26m)
            const float roofW = 3.92f, roofLen = portProj + 0.28f, roofRise = 1.26f;
            float roofEaveY = clearH + 0.24f;
            float halfW = roofW * 0.5f;
            float slopeLen = Mathf.Sqrt(halfW * halfW + roofRise * roofRise);
            Vector3 roofMid = portOrigin + southDir * (portProj * 0.5f - 0.02f);

            foreach (float sx in new[] { -1f, 1f })
            {
                Vector3 upSlope = (-eastDir * (sx * halfW) + Vector3.up * roofRise).normalized;
                Vector3 sNorm = (eastDir * (sx * roofRise) + Vector3.up * halfW).normalized;
                Vector3 sCenter = roofMid + eastDir * (sx * halfW * 0.5f) + Vector3.up * (roofEaveY + roofRise * 0.5f);
                mb.Box(SubRoof, sCenter, southDir, sNorm, upSlope, new Vector3(roofLen, 0.13f, slopeLen + 0.10f), Shingle);
                // Front & rear carved timber bargeboards
                mb.Brace(SubTrim,
                    portOrigin + eastDir * (sx * halfW) + southDir * (portProj + 0.10f) + Vector3.up * (roofEaveY - 0.04f),
                    portOrigin + southDir * (portProj + 0.10f) + Vector3.up * (roofEaveY + roofRise + 0.06f),
                    southDir, 0.14f, 0.16f, Beam);
            }
            // Portico ridge beam, front gable king-post truss & stone finial + 2 warm hanging porch lanterns
            mb.Box(SubTrim, roofMid + Vector3.up * (roofEaveY + roofRise + 0.08f), eastDir, Vector3.up, southDir, new Vector3(0.22f, 0.18f, roofLen + 0.08f), Stone);
            Vector3 gableFront = portOrigin + southDir * (portProj - 0.20f);
            mb.Box(SubTrim, gableFront + Vector3.up * (roofEaveY + roofRise * 0.48f), eastDir, Vector3.up, southDir, new Vector3(0.18f, roofRise * 0.92f, 0.18f), Beam);
            mb.Box(SubTrim, gableFront + Vector3.up * (roofEaveY + roofRise * 0.36f), eastDir, Vector3.up, southDir, new Vector3(portW * 0.62f, 0.14f, 0.15f), Beam);
            mb.Box(SubBronze, portOrigin + southDir * (portProj + 0.10f) + Vector3.up * (roofEaveY + roofRise + 0.32f), eastDir, Vector3.up, southDir, new Vector3(0.10f, 0.42f, 0.10f), Iron);

            foreach (float sx in new[] { -1f, 1f })
            {
                Vector3 lanHook = portOrigin + eastDir * (sx * (pillarHalfSpan + 0.34f)) + southDir * (portProj - 0.16f) + Vector3.up * (clearH + 0.08f);
                mb.Box(SubTrim, lanHook + Vector3.up * 0.03f - eastDir * (sx * 0.16f), eastDir, Vector3.up, southDir, new Vector3(0.36f, 0.05f, 0.05f), Iron);
                AddHangingLantern(mb, lv, ln, luv, lt, lanHook, 0.95f);
            }
            return true;
        }

        // ========================================================================================================
        // 2. S1 Grand Chapel Stairs Citadel Threshold Archway (牌坊/城门跨廊)
        // ========================================================================================================
        void BuildGrandStairThresholdArch(MeshBuf mb, Transform root, List<Vector3> lv, List<Vector3> ln, List<Vector2> luv, List<int> lt)
        {
            // S1 clear steps span x in [-9.2 .. -1.6] at z = 27.2, y = 5.15m.
            // Piers flank strictly OUTSIDE stair cheek walls at xL = -10.35f and xR = -0.45f, z = 27.4f (clear span = 8.75m!).
            const float xL = -10.35f, xR = -0.45f, archZ = 27.40f;
            const float xC = (xL + xR) * 0.5f; // -5.40f
            float landY = Mathf.Max(5.15f, EchoTerrain.Height(xC, archZ));
            const float pierW = 1.15f, pierH = 5.20f, clearHeadroom = 4.60f;
            float botY = landY - 3.20f; // Deeply anchored into terrace retaining masonry

            foreach (float px in new[] { xL, xR })
            {
                Vector3 pBase = new Vector3(px, landY, archZ);
                // Battered coursed-stone lower gate pier (sunk to botY, proud to landY + 2.65m)
                float stoneTopY = landY + 2.65f;
                mb.Box(SubStone, new Vector3(px, (botY + landY + 0.65f) * 0.5f, archZ), Vector3.right, Vector3.up, Vector3.forward,
                    new Vector3(pierW + 0.18f, (landY + 0.65f) - botY, pierW + 0.24f), Stone);
                mb.Box(SubStone, new Vector3(px, (landY + 0.55f + stoneTopY) * 0.5f, archZ), Vector3.right, Vector3.up, Vector3.forward,
                    new Vector3(pierW, stoneTopY - (landY + 0.55f), pierW), Stone);
                mb.Box(SubStone, new Vector3(px, stoneTopY + 0.11f, archZ), Vector3.right, Vector3.up, Vector3.forward,
                    new Vector3(pierW + 0.24f, 0.22f, pierW + 0.24f), Stone);

                // Fore & aft stone drum buttresses (抱鼓石 along +/-Z only so clear X span stays 8.75m!)
                foreach (float sz in new[] { -1f, 1f })
                {
                    mb.Box(SubStone, pBase + new Vector3(0f, 0.42f, sz * (pierW * 0.5f + 0.32f)), Vector3.right, Vector3.up, Vector3.forward,
                        new Vector3(0.46f, 0.92f, 0.62f), Stone);
                    mb.Brace(SubTrim,
                        pBase + new Vector3(0f, 0.88f, sz * (pierW * 0.5f + 0.42f)),
                        pBase + new Vector3(0f, 2.35f, sz * (pierW * 0.5f + 0.04f)),
                        Vector3.right, 0.22f, 0.20f, Beam);
                }

                // Upper bundled dark-timber gate pier columns (from stoneTopY + 0.22 to landY + 5.20m) + forged iron collars
                float timBot = stoneTopY + 0.22f, timTop = landY + pierH;
                mb.Box(SubTrim, new Vector3(px, (timBot + timTop) * 0.5f, archZ), Vector3.right, Vector3.up, Vector3.forward,
                    new Vector3(0.96f, timTop - timBot, 0.96f), Beam);
                foreach (float sx in new[] { -0.44f, 0.44f })
                    foreach (float sz in new[] { -0.44f, 0.44f })
                        mb.Box(SubTrim, new Vector3(px + sx, (timBot + timTop) * 0.5f, archZ + sz), Vector3.right, Vector3.up, Vector3.forward,
                            new Vector3(0.22f, timTop - timBot + 0.06f, 0.22f), Beam);
                mb.Box(SubTrim, new Vector3(px, timBot + 0.35f, archZ), Vector3.right, Vector3.up, Vector3.forward, new Vector3(1.06f, 0.10f, 1.06f), Iron);
                mb.Box(SubTrim, new Vector3(px, landY + 4.15f, archZ),  Vector3.right, Vector3.up, Vector3.forward, new Vector3(1.08f, 0.12f, 1.08f), Iron);

                // Layer 8 BoxCollider strictly on the outer stone pier (outside stair cheek walls; also anchors the z=26.8 garland cleanly)
                var pierCol = new GameObject("CitadelGatePierCol") { layer = 8 };
                pierCol.transform.SetParent(root, false);
                pierCol.transform.position = new Vector3(px, landY + 2.5f, archZ);
                pierCol.AddComponent<BoxCollider>().size = new Vector3(1.05f, 5.0f, 1.05f);
            }

            // Overhead Crossbeam Lintel Assembly at y >= landY + 4.60m (4.60m clear headroom across full 8.75m stair throat!)
            float beamBotY = landY + clearHeadroom;
            const float spanTotalW = 12.20f; // Spans [-11.50 .. +0.70], projecting heroically past both piers
            Vector3 archMid = new Vector3(xC, 0f, archZ);

            // Twin lower main crossbeams (额枋) + central carved name-plaque tablet (匾额)
            foreach (float sz in new[] { -0.36f, 0.36f })
                mb.Box(SubTrim, archMid + new Vector3(0f, beamBotY + 0.16f, sz), Vector3.right, Vector3.up, Vector3.forward, new Vector3(spanTotalW, 0.32f, 0.26f), Beam);
            mb.Box(SubTrim, archMid + Vector3.up * (beamBotY + 0.24f), Vector3.right, Vector3.up, Vector3.forward, new Vector3(spanTotalW - 0.3f, 0.14f, 0.96f), Planks);

            // Diagonal knee-braces (雀替/斜撑) springing from inner faces of the Gate Piers
            foreach (float side in new[] { -1f, 1f })
            {
                float innerFaceX = (side < 0 ? xL : xR) - side * (pierW * 0.48f);
                foreach (float sz in new[] { -0.34f, 0.34f })
                {
                    mb.Brace(SubTrim,
                        new Vector3(innerFaceX, landY + 3.42f, archZ + sz),
                        new Vector3(innerFaceX - side * 1.38f, beamBotY + 0.06f, archZ + sz),
                        Vector3.forward, 0.16f, 0.20f, Beam);
                }
                // Outer cantilever bracket under projecting crossbeam wing
                float outerFaceX = (side < 0 ? xL : xR) + side * (pierW * 0.48f);
                mb.Brace(SubTrim,
                    new Vector3(outerFaceX, landY + 3.92f, archZ),
                    new Vector3(outerFaceX + side * 0.68f, beamBotY + 0.06f, archZ),
                    Vector3.forward, 0.18f, 0.18f, Beam);
            }

            // Corbel bracket tier (斗拱层) & ceremonial plaque on South/North faces
            float friezeY = beamBotY + 0.48f;
            mb.Box(SubTrim, archMid + Vector3.up * friezeY, Vector3.right, Vector3.up, Vector3.forward, new Vector3(spanTotalW + 0.2f, 0.34f, 1.12f), Beam);
            for (int k = -4; k <= 4; k++)
            {
                float bx = xC + k * 1.28f;
                mb.Box(SubTrim, new Vector3(bx, friezeY + 0.16f, archZ), Vector3.right, Vector3.up, Vector3.forward, new Vector3(0.32f, 0.24f, 1.52f), Beam);
            }
            // Framed stone/gilt gate tablet at centerline
            foreach (float sz in new[] { -0.62f, 0.62f })
            {
                mb.Box(SubTrim,   new Vector3(xC, friezeY + 0.05f, archZ + sz), Vector3.right, Vector3.up, Vector3.forward, new Vector3(2.15f, 0.72f, 0.12f), Beam);
                mb.Box(SubStone,  new Vector3(xC, friezeY + 0.05f, archZ + sz * 1.06f), Vector3.right, Vector3.up, Vector3.forward, new Vector3(1.88f, 0.50f, 0.08f), Stone);
                mb.Box(SubBronze, new Vector3(xC, friezeY + 0.05f, archZ + sz * 1.12f), Vector3.right, Vector3.up, Vector3.forward, new Vector3(0.95f, 0.18f, 0.05f), Iron);
            }

            // Tier 1: Lower Wide Flared Roof Skirt (下层重檐腰檐: 13.0m x 2.95m -> 10.6m x 1.72m)
            float tier1Y = friezeY + 0.28f; // landY + 5.36m
            mb.FlaredSkirtRoof(archMid + Vector3.up * tier1Y, Quaternion.identity, 13.00f, 2.95f, 10.60f, 1.72f, 0.82f, true);

            // Elevated Crossbeam Gallery (城门跨廊: y = tier1Y + 0.82 to + 2.08m) with carved wooden railings & gallery posts
            float galY = tier1Y + 0.82f;
            const float galH = 1.26f, galW = 10.30f, galD = 1.62f;
            mb.Box(SubStone, archMid + Vector3.up * (galY + 0.06f), Vector3.right, Vector3.up, Vector3.forward, new Vector3(galW + 0.16f, 0.14f, galD + 0.14f), Planks);

            for (int p = 0; p < 6; p++)
            {
                float gx = xC + Mathf.Lerp(-galW * 0.46f, galW * 0.46f, p / 5f);
                foreach (float sz in new[] { -1f, 1f })
                    mb.Box(SubTrim, new Vector3(gx, galY + galH * 0.5f, archZ + sz * (galD * 0.44f)), Vector3.right, Vector3.up, Vector3.forward, new Vector3(0.20f, galH, 0.20f), Beam);
            }
            // Carved wooden railings along both South (Plaza-facing) and North (Chapel-facing) gallery sides
            foreach (float sz in new[] { -1f, 1f })
            {
                float rz = archZ + sz * (galD * 0.48f);
                mb.Box(SubTrim, new Vector3(xC, galY + 0.68f, rz), Vector3.right, Vector3.up, Vector3.forward, new Vector3(galW + 0.14f, 0.09f, 0.11f), Beam);
                mb.Box(SubTrim, new Vector3(xC, galY + 0.16f, rz), Vector3.right, Vector3.up, Vector3.forward, new Vector3(galW + 0.10f, 0.08f, 0.09f), Beam);
                int nBal = 22;
                for (int b = 0; b <= nBal; b++)
                {
                    float bx = xC + Mathf.Lerp(-galW * 0.48f, galW * 0.48f, b / (float)nBal);
                    mb.Box(SubTrim, new Vector3(bx, galY + 0.42f, rz), Vector3.right, Vector3.up, Vector3.forward, new Vector3(0.065f, 0.48f, 0.065f), Beam);
                }
            }
            foreach (float sx in new[] { -1f, 1f })
            {
                mb.Box(SubTrim, new Vector3(xC + sx * (galW * 0.48f), galY + 0.68f, archZ), Vector3.right, Vector3.up, Vector3.forward, new Vector3(0.11f, 0.09f, galD), Beam);
                mb.Box(SubTrim, new Vector3(xC + sx * (galW * 0.48f), galY + (galH - 0.10f), archZ), Vector3.right, Vector3.up, Vector3.forward, new Vector3(0.20f, 0.20f, galD + 0.2f), Beam);
            }
            mb.Box(SubTrim, archMid + Vector3.up * (galY + galH - 0.10f), Vector3.right, Vector3.up, Vector3.forward, new Vector3(galW + 0.30f, 0.20f, galD + 0.26f), Beam);

            // Tier 2: Upper Overhanging Hipped Slate Roof (上层重檐歇山顶: 11.6m x 2.80m, rise 1.68m) + golden ridge horns
            mb.HippedCrownRoof(archMid + Vector3.up * (galY + galH), Quaternion.identity, 11.60f, 2.80f, 1.68f, true, 0.88f);

            // 3 Ceremonial Hanging Warm Lanterns beneath the Crossbeam Gallery (hooks at beamBotY, bottoms > 4.05m headroom!) + 2 outer eave lanterns
            AddHangingLantern(mb, lv, ln, luv, lt, new Vector3(xC - 2.65f, beamBotY + 0.02f, archZ), 1.05f);
            AddHangingLantern(mb, lv, ln, luv, lt, new Vector3(xC,         beamBotY + 0.04f, archZ), 1.22f);
            AddHangingLantern(mb, lv, ln, luv, lt, new Vector3(xC + 2.65f, beamBotY + 0.02f, archZ), 1.05f);
            AddHangingLantern(mb, lv, ln, luv, lt, new Vector3(xC - 6.25f, tier1Y - 0.04f,   archZ), 0.90f);
            AddHangingLantern(mb, lv, ln, luv, lt, new Vector3(xC + 6.25f, tier1Y - 0.04f,   archZ), 0.90f);
        }

        // ========================================================================================================
        // 3. 2nd-Floor Cantilevered Timber Balconies on 03_旅舍 (Inn) & 07_冒险者公会 (Guild)
        // ========================================================================================================
        int BuildLandmarkBalconies(MeshBuf mb, List<Vector3> lv, List<Vector3> ln, List<Vector2> luv, List<int> lt)
        {
            var targets = new (string prefix, Vector3 focalPt)[]
            {
                ("03_旅舍",       new Vector3( 0.0f, 0f, -2.0f)), // Central Plaza
                ("07_冒险者公会", new Vector3(-59.5f, 0f, 28.0f)), // S4 Guild Stair / Street approach
            };

            int builtCount = 0;
            foreach (var tgt in targets)
            {
                if (!FindLandmarkVertices(tgt.prefix, out var tr, out var b, out var wVerts)) continue;
                if (b.size.y < 4.6f) continue;

                Quaternion yawRot = Quaternion.Euler(0f, tr.eulerAngles.y, 0f);
                Vector3 axX = yawRot * Vector3.right;
                Vector3 axZ = yawRot * Vector3.forward;
                Vector3 centerXZ = new Vector3(b.center.x, 0f, b.center.z);
                float floorY = b.min.y;

                // If Guild was relocated closer to center, orient toward Central Plaza; otherwise toward S4 approach
                Vector3 approachPt = (tgt.prefix == "07_冒险者公会" && b.center.x > -30f) ? new Vector3(0f, 0f, 0f) : tgt.focalPt;
                Vector3 toApproach = new Vector3(approachPt.x - centerXZ.x, 0f, approachPt.z - centerXZ.z);
                toApproach = toApproach.sqrMagnitude > 0.1f ? toApproach.normalized : Vector3.back;

                // Evaluate all 4 cardinal local wall planes to pick the true Plaza/street-facing upper facade
                Vector3[] candDirs = { -axZ, axZ, -axX, axX };
                int bestSide = -1;
                float bestScore = -1e9f;
                float bestPlane = 0f, bestMidLat = 0f, bestSpanW = 5.0f, bestWallTopH = 6.2f;

                for (int si = 0; si < 4; si++)
                {
                    Vector3 outDir = candDirs[si];
                    Vector3 rightDir = Vector3.Cross(Vector3.up, outDir).normalized;

                    float planeDist = 0f, lo = -2.6f, hi = 2.6f, wallTopH = b.size.y * 0.72f;
                    bool hasDoor = false;

                    if (wVerts.Count >= 40)
                    {
                        float maxExt = -1e9f;
                        for (int i = 0; i < wVerts.Count; i++)
                        {
                            float h = wVerts[i].y - floorY;
                            if (h < 0.4f || h > 4.3f) continue;
                            float d = Vector3.Dot(new Vector3(wVerts[i].x - centerXZ.x, 0f, wVerts[i].z - centerXZ.z), outDir);
                            maxExt = Mathf.Max(maxExt, d);
                        }
                        if (maxExt < 0.8f) continue;

                        var bins = new Dictionary<int, int>();
                        for (int i = 0; i < wVerts.Count; i++)
                        {
                            float h = wVerts[i].y - floorY;
                            if (h < 2.6f || h > 4.4f) continue;
                            float d = Vector3.Dot(new Vector3(wVerts[i].x - centerXZ.x, 0f, wVerts[i].z - centerXZ.z), outDir);
                            if (Mathf.Abs(d - maxExt) > 1.35f) continue;
                            int bin = Mathf.RoundToInt(d / 0.05f);
                            bins[bin] = bins.TryGetValue(bin, out int c) ? c + 1 : 1;
                        }
                        // Fallback to lower-story wall plane if 2nd story is heavily glazed/timbered
                        if (bins.Count == 0)
                        {
                            for (int i = 0; i < wVerts.Count; i++)
                            {
                                float h = wVerts[i].y - floorY;
                                if (h < 0.4f || h > 2.4f) continue;
                                float d = Vector3.Dot(new Vector3(wVerts[i].x - centerXZ.x, 0f, wVerts[i].z - centerXZ.z), outDir);
                                if (Mathf.Abs(d - maxExt) > 1.2f) continue;
                                int bin = Mathf.RoundToInt(d / 0.05f);
                                bins[bin] = bins.TryGetValue(bin, out int c) ? c + 1 : 1;
                            }
                        }
                        if (bins.Count == 0) continue;

                        int bestBin = 0, bestCnt = 0;
                        foreach (var kv in bins) if (kv.Value > bestCnt) { bestCnt = kv.Value; bestBin = kv.Key; }
                        planeDist = bestBin * 0.05f;

                        lo = 1e9f; hi = -1e9f; wallTopH = 4.6f;
                        int prot = 0; float dLo = 1e9f, dHi = -1e9f;
                        for (int i = 0; i < wVerts.Count; i++)
                        {
                            Vector3 rel = new Vector3(wVerts[i].x - centerXZ.x, 0f, wVerts[i].z - centerXZ.z);
                            float d = Vector3.Dot(rel, outDir);
                            float lat = Vector3.Dot(rel, rightDir);
                            float h = wVerts[i].y - floorY;
                            if (h >= 2.2f && h <= 4.6f && Mathf.Abs(d - planeDist) < 0.22f)
                            {
                                lo = Mathf.Min(lo, lat);
                                hi = Mathf.Max(hi, lat);
                            }
                            if (Mathf.Abs(d - planeDist) < 0.35f) wallTopH = Mathf.Max(wallTopH, h);
                            if (h >= 0.3f && h <= 2.0f && d - planeDist > 0.14f && d - planeDist < 1.2f)
                            {
                                prot++; dLo = Mathf.Min(dLo, lat); dHi = Mathf.Max(dHi, lat);
                            }
                        }
                        if (hi <= lo + 3.2f)
                        {
                            float halfSpan = Mathf.Abs(rightDir.x) * b.extents.x + Mathf.Abs(rightDir.z) * b.extents.z;
                            lo = -halfSpan * 0.82f; hi = halfSpan * 0.82f;
                        }
                        hasDoor = prot > 12 && (dHi - dLo) > 0.4f && (dHi - dLo) < 3.6f;
                    }
                    else
                    {
                        planeDist = (Mathf.Abs(outDir.x) * b.extents.x + Mathf.Abs(outDir.z) * b.extents.z) * 0.88f;
                        float halfSpan = (Mathf.Abs(rightDir.x) * b.extents.x + Mathf.Abs(rightDir.z) * b.extents.z) * 0.84f;
                        lo = -halfSpan; hi = halfSpan;
                    }

                    float spanW = hi - lo;
                    if (spanW < 3.6f) continue;

                    float score = Vector3.Dot(outDir, toApproach) + (hasDoor ? 0.18f : 0f) + Mathf.Clamp01((spanW - 4.6f) * 0.03f);
                    if (score > bestScore)
                    {
                        bestScore = score;
                        bestSide = si;
                        bestPlane = planeDist;
                        bestMidLat = (lo + hi) * 0.5f;
                        bestSpanW = spanW;
                        bestWallTopH = wallTopH;
                    }
                }
                if (bestSide < 0) continue;

                Vector3 wOut = candDirs[bestSide];
                Vector3 wRight = Vector3.Cross(Vector3.up, wOut).normalized;
                Vector3 wallCenterXZ = centerXZ + wOut * bestPlane + wRight * bestMidLat;
                float streetGroundY = EchoTerrain.Height(wallCenterXZ.x + wOut.x * 1.2f, wallCenterXZ.z + wOut.z * 1.2f);
                float baseRefY = Mathf.Max(floorY, streetGroundY);

                // Cantilevered 2nd-story Balcony (4.6m wide x 1.35m deep at y ~ ground + 3.65m -> 100% clear of ground & awnings!)
                float balW = Mathf.Min(4.60f, bestSpanW - 0.35f);
                const float balD = 1.35f;
                float deckY = baseRefY + 3.65f;
                Vector3 mountOrigin = new Vector3(wallCenterXZ.x, deckY, wallCenterXZ.z);

                // 1) Heavy wall ledger beam (-0.08m embedded into upper wall so zero gap) + 5 projecting floor joists
                mb.Box(SubTrim, mountOrigin - Vector3.up * 0.12f, wRight, Vector3.up, wOut, new Vector3(balW + 0.22f, 0.24f, 0.24f), Beam);
                const int nJoists = 5;
                for (int j = 0; j < nJoists; j++)
                {
                    float jx = Mathf.Lerp(-balW * 0.47f, balW * 0.47f, j / (float)(nJoists - 1));
                    mb.Box(SubTrim, mountOrigin + wRight * jx + wOut * (balD * 0.5f - 0.04f) - Vector3.up * 0.11f,
                        wRight, Vector3.up, wOut, new Vector3(0.15f, 0.18f, balD + 0.22f), Beam);
                    // Angled timber knee-braces (wall foot at deckY - 0.76m = ground + 2.89m -> clears any ground-floor shop awning!)
                    if (j == 0 || j == 1 || j == nJoists - 2 || j == nJoists - 1)
                    {
                        mb.Brace(SubTrim,
                            mountOrigin + wRight * jx + wOut * 0.02f - Vector3.up * 0.76f,
                            mountOrigin + wRight * jx + wOut * (balD * 0.78f) - Vector3.up * 0.15f,
                            wRight, 0.13f, 0.14f, Beam);
                        mb.Box(SubTrim, mountOrigin + wRight * jx + wOut * 0.03f - Vector3.up * 0.78f,
                            wRight, Vector3.up, wOut, new Vector3(0.18f, 0.22f, 0.08f), Iron);
                    }
                }

                // 2) Planked deck + dark-oak perimeter fascia rim
                mb.Box(SubStone, mountOrigin + wOut * (balD * 0.5f) + Vector3.up * 0.035f, wRight, Vector3.up, wOut, new Vector3(balW, 0.08f, balD), Planks);
                mb.Box(SubTrim,  mountOrigin + wOut * (balD + 0.03f) - Vector3.up * 0.02f, wRight, Vector3.up, wOut, new Vector3(balW + 0.14f, 0.18f, 0.09f), Beam);
                foreach (float sx in new[] { -1f, 1f })
                    mb.Box(SubTrim, mountOrigin + wRight * (sx * (balW * 0.5f + 0.03f)) + wOut * (balD * 0.5f) - Vector3.up * 0.02f,
                        wRight, Vector3.up, wOut, new Vector3(0.09f, 0.18f, balD + 0.10f), Beam);

                // 3) Carved timber balustrade posts, handrails & rhythmic balusters + canopy support columns
                const float railH = 0.98f;
                float canopyEaveH = 2.18f;
                float canopyWallH = Mathf.Clamp(bestWallTopH - (deckY - floorY) + 0.18f, canopyEaveH + 0.42f, canopyEaveH + 0.68f);

                float[] postXs = { -balW * 0.48f, -balW * 0.16f, balW * 0.16f, balW * 0.48f };
                for (int pi = 0; pi < postXs.Length; pi++)
                {
                    float px = postXs[pi];
                    Vector3 fPost = mountOrigin + wRight * px + wOut * (balD - 0.06f);
                    bool isCorner = (pi == 0 || pi == postXs.Length - 1);
                    if (isCorner)
                    {
                        // Full-height corner canopy post + rear engaged wall post + corner knee-braces
                        mb.Box(SubTrim, fPost + Vector3.up * (canopyEaveH * 0.5f), wRight, Vector3.up, wOut, new Vector3(0.14f, canopyEaveH, 0.14f), Beam);
                        mb.Box(SubTrim, mountOrigin + wRight * px + wOut * 0.05f + Vector3.up * (canopyWallH * 0.5f), wRight, Vector3.up, wOut, new Vector3(0.14f, canopyWallH, 0.12f), Beam);
                        float sgn = pi == 0 ? 1f : -1f;
                        mb.Brace(SubTrim, fPost + Vector3.up * (canopyEaveH - 0.48f), fPost + wRight * (sgn * 0.44f) + Vector3.up * (canopyEaveH - 0.06f), wOut, 0.10f, 0.11f, Beam);
                        mb.Brace(SubTrim, fPost + Vector3.up * (canopyEaveH - 0.46f), fPost - wOut * 0.42f + Vector3.up * (canopyEaveH + 0.06f), wRight, 0.10f, 0.11f, Beam);
                    }
                    else
                    {
                        // Carved intermediate newel post + finial cap
                        mb.Box(SubTrim, fPost + Vector3.up * (railH * 0.5f + 0.04f), wRight, Vector3.up, wOut, new Vector3(0.14f, railH + 0.08f, 0.14f), Beam);
                        mb.Box(SubTrim, fPost + Vector3.up * (railH + 0.12f), wRight, Vector3.up, wOut, new Vector3(0.18f, 0.08f, 0.18f), Iron);
                    }
                }

                // Front handrail, bottom shoe rail & balusters
                Vector3 frontRailLine = mountOrigin + wOut * (balD - 0.06f);
                mb.Box(SubTrim, frontRailLine + Vector3.up * railH,  wRight, Vector3.up, wOut, new Vector3(balW + 0.12f, 0.09f, 0.13f), Beam);
                mb.Box(SubTrim, frontRailLine + Vector3.up * 0.15f,  wRight, Vector3.up, wOut, new Vector3(balW, 0.07f, 0.09f), Beam);
                int frontBalCount = 14;
                for (int bi = 0; bi <= frontBalCount; bi++)
                {
                    float bx = Mathf.Lerp(-balW * 0.45f, balW * 0.45f, bi / (float)frontBalCount);
                    mb.Box(SubTrim, frontRailLine + wRight * bx + Vector3.up * (0.15f + (railH - 0.15f) * 0.5f),
                        wRight, Vector3.up, wOut, new Vector3(0.065f, railH - 0.18f, 0.065f), Beam);
                }
                // Side handrails & balusters
                foreach (float sx in new[] { -1f, 1f })
                {
                    Vector3 sideLine = mountOrigin + wRight * (sx * balW * 0.48f);
                    mb.Box(SubTrim, sideLine + wOut * (balD * 0.5f) + Vector3.up * railH, wRight, Vector3.up, wOut, new Vector3(0.12f, 0.09f, balD), Beam);
                    mb.Box(SubTrim, sideLine + wOut * (balD * 0.5f) + Vector3.up * 0.15f, wRight, Vector3.up, wOut, new Vector3(0.09f, 0.07f, balD), Beam);
                    for (int si = 1; si <= 3; si++)
                    {
                        float sz = balD * (si / 4.2f);
                        mb.Box(SubTrim, sideLine + wOut * sz + Vector3.up * (0.15f + (railH - 0.15f) * 0.5f),
                            wRight, Vector3.up, wOut, new Vector3(0.065f, railH - 0.18f, 0.065f), Beam);
                    }
                }

                // 4) Overhanging Sloped Wood & Slate Canopy Hood (4.96m wide x 1.64m deep)
                float hoodW = balW + 0.36f, hoodD = balD + 0.29f;
                Vector3 frontPlate = mountOrigin + wOut * (balD - 0.06f) + Vector3.up * (canopyEaveH - 0.04f);
                mb.Box(SubTrim, frontPlate, wRight, Vector3.up, wOut, new Vector3(hoodW - 0.12f, 0.16f, 0.15f), Beam);
                mb.Box(SubTrim, mountOrigin + wOut * 0.02f + Vector3.up * canopyWallH, wRight, Vector3.up, wOut, new Vector3(hoodW, 0.18f, 0.20f), Beam);

                Vector3 slopeVec = wOut * hoodD + Vector3.up * (canopyEaveH - 0.10f - canopyWallH);
                float slopeLen = slopeVec.magnitude;
                Vector3 downSlope = slopeVec / slopeLen;
                Vector3 upSlope = -downSlope;
                Vector3 hoodNorm = Vector3.Cross(upSlope, wRight).normalized;
                if (hoodNorm.y < 0f) hoodNorm = -hoodNorm;

                Vector3 hoodCenter = mountOrigin + wOut * (hoodD * 0.5f - 0.06f) + Vector3.up * ((canopyWallH + canopyEaveH - 0.10f) * 0.5f + 0.06f);
                mb.Box(SubRoof, hoodCenter, wRight, hoodNorm, upSlope, new Vector3(hoodW, 0.11f, slopeLen + 0.12f), Shingle);
                foreach (float sx in new[] { -1f, 1f })
                    mb.Box(SubTrim, hoodCenter + wRight * (sx * (hoodW * 0.5f - 0.04f)) - hoodNorm * 0.03f, wRight, hoodNorm, upSlope, new Vector3(0.10f, 0.14f, slopeLen + 0.14f), Beam);
                mb.Box(SubTrim, mountOrigin + wOut * (hoodD - 0.06f) + Vector3.up * (canopyEaveH - 0.12f), wRight, Vector3.up, wOut, new Vector3(hoodW + 0.06f, 0.12f, 0.10f), Beam);

                // 5) 2 Hanging Warm Lanterns suspended from the front eave corners of the Balcony Canopy
                foreach (float sx in new[] { -1f, 1f })
                {
                    Vector3 lanHook = mountOrigin + wRight * (sx * (balW * 0.40f)) + wOut * (hoodD - 0.12f) + Vector3.up * (canopyEaveH - 0.15f);
                    AddHangingLantern(mb, lv, ln, luv, lt, lanHook, 0.92f);
                }

                builtCount++;
            }
            return builtCount;
        }

        // ========================================================================================================
        // Lantern Garlands
        // ========================================================================================================
        int BuildLanternGarlands(MeshBuf mb, Transform root, List<Vector3> lv, List<Vector3> ln, List<Vector2> luv, List<int> lt, out int postCount)
        {
            const float kM = EchoTerraceScene.MapScale;
            // Plaza perimeter, West Terrace link, Chapel Forecourt span, AND 2 festive cross-stair garlands flanking Grand Chapel Stairs (S1)!
            var spans = new (Vector3 a, Vector3 b, int count, float sag)[]
            {
                (new Vector3(-13.4f, 4.15f, -11.4f),       new Vector3(14.3f, 4.15f, -11.4f),        9, 0.90f),
                (new Vector3(-12.6f, 4.15f,  11.4f),       new Vector3(13.6f, 4.15f,  11.4f),        9, 0.85f),
                (new Vector3(-13.4f, 4.15f, -11.4f),       new Vector3(-12.6f, 4.15f, 11.4f),        8, 0.80f),
                (new Vector3( 14.3f, 4.15f, -11.4f),       new Vector3( 13.6f, 4.15f, 11.4f),        8, 0.80f),
                (new Vector3(-16.0f * kM, 4.0f, 3.5f * kM), new Vector3(-12.6f, 4.15f, 11.4f),       6, 0.65f),
                (new Vector3(-9.6f,  4.15f, 20.5f * kM),   new Vector3( 7.8f,  4.15f, 20.5f * kM),   7, 0.68f),
                // Festive cross-stair/terrace lantern garlands flanking Grand Chapel Stairs (S1: x = -10.4 to -0.4 at z = 14.0 & z = 26.8)
                (new Vector3(-10.4f, 4.15f, 14.0f),        new Vector3(-0.4f, 4.15f, 14.0f),         6, 0.58f),
                (new Vector3(-10.4f, 4.15f, 26.8f),        new Vector3(-0.4f, 4.15f, 26.8f),         6, 0.58f),
            };

            // Collect unique anchor coordinates & average rope pull direction so every free-standing end gets a grounded timber post
            var anchors = new List<(Vector2 xz, float hOff, Vector3 pullSum)>();
            void RegAnchor(Vector3 endPt, Vector3 otherPt)
            {
                Vector2 xz = new Vector2(endPt.x, endPt.z);
                Vector3 pull = new Vector3(otherPt.x - endPt.x, 0f, otherPt.z - endPt.z).normalized;
                for (int i = 0; i < anchors.Count; i++)
                {
                    if ((anchors[i].xz - xz).sqrMagnitude < 0.25f * 0.25f)
                    {
                        anchors[i] = (anchors[i].xz, Mathf.Max(anchors[i].hOff, endPt.y), anchors[i].pullSum + pull);
                        return;
                    }
                }
                anchors.Add((xz, endPt.y, pull));
            }
            foreach (var sp in spans) { RegAnchor(sp.a, sp.b); RegAnchor(sp.b, sp.a); }

            postCount = 0;
            int maskNonWalk = ~(1 << EchoTerrain.WalkLayer);
            foreach (var anc in anchors)
            {
                float x = anc.xz.x, z = anc.xz.y;
                float gy = EchoTerrain.Height(x, z);
                // Check if an existing building wall or S1 Citadel Gate Pier already anchors the garland at height gy + 3.2m
                bool hitsWall = Physics.CheckSphere(new Vector3(x, gy + 3.2f, z), 1.4f, maskNonWalk, QueryTriggerInteraction.Ignore);
                if (hitsWall) continue;

                // Safety check: strictly outside stairs & drivable road centerlines
                if (x > -10.1f && x < -0.7f && z > 15.0f && z < 26.6f) continue;

                Vector3 armDir = anc.pullSum.sqrMagnitude > 0.01f ? anc.pullSum.normalized : Vector3.forward;
                Vector3 sideDir = Vector3.Cross(Vector3.up, armDir).normalized;
                if (sideDir.sqrMagnitude < 0.01f) sideDir = Vector3.right;

                // 1. Bevelled carved Stone plinth (0.9m x 0.9m x 0.65m proud, sunk -0.55m into ground so zero slope air-gap)
                mb.Box(SubStone, new Vector3(x, gy + 0.01f, z), sideDir, Vector3.up, armDir, new Vector3(0.90f, 1.06f, 0.90f), Stone);
                mb.Box(SubTrim,  new Vector3(x, gy + 0.59f, z), sideDir, Vector3.up, armDir, new Vector3(0.76f, 0.12f, 0.76f), Stone);
                mb.Box(SubTrim,  new Vector3(x, gy + 0.69f, z), sideDir, Vector3.up, armDir, new Vector3(0.34f, 0.10f, 0.34f), Iron);

                // 2. Sturdy 0.24m x 4.45m x 0.24m dark-timber Beam post + lower plinth buttress cheeks + top finial cap
                float postBot = gy + 0.20f, postH = 4.45f;
                mb.Box(SubTrim, new Vector3(x, postBot + postH * 0.5f, z), sideDir, Vector3.up, armDir, new Vector3(0.24f, postH, 0.24f), Beam);
                mb.Box(SubTrim, new Vector3(x, gy + anc.hOff, z), sideDir, Vector3.up, armDir, new Vector3(0.28f, 0.08f, 0.28f), Iron);
                mb.Box(SubTrim, new Vector3(x, postBot + postH + 0.05f, z), sideDir, Vector3.up, armDir, new Vector3(0.32f, 0.10f, 0.32f), Beam);

                // 3. 0.75m top crossbeam finial + angled timber knee-brace + hanging post lantern
                float armY = gy + anc.hOff + 0.16f;
                Vector3 armC = new Vector3(x, armY, z) + armDir * 0.22f;
                mb.Box(SubTrim, armC, sideDir, Vector3.up, armDir, new Vector3(0.16f, 0.16f, 0.75f), Beam);
                Vector3 br0 = new Vector3(x, armY - 0.52f, z) + armDir * 0.06f;
                Vector3 br1 = new Vector3(x, armY - 0.04f, z) + armDir * 0.48f;
                Vector3 brD = (br1 - br0).normalized, brU = Vector3.Cross(brD, sideDir).normalized;
                mb.Box(SubTrim, (br0 + br1) * 0.5f, sideDir, brU, brD, new Vector3(0.12f, 0.12f, (br1 - br0).magnitude), Beam);

                // Warm lantern suspended from outer tip of the 0.75m crossbeam
                Vector3 tip = new Vector3(x, armY - 0.08f, z) + armDir * 0.54f;
                mb.Box(SubTrim, tip - Vector3.up * 0.08f, Vector3.right, Vector3.up, Vector3.forward, new Vector3(0.03f, 0.16f, 0.03f), Iron);
                mb.Box(SubTrim, tip - Vector3.up * 0.18f, Vector3.right, Vector3.up, Vector3.forward, new Vector3(0.24f, 0.045f, 0.24f), Iron);
                mb.Box(SubTrim, tip - Vector3.up * 0.46f, Vector3.right, Vector3.up, Vector3.forward, new Vector3(0.20f, 0.04f, 0.20f), Iron);
                AddGlowCube(lv, ln, luv, lt, tip - Vector3.up * 0.32f, new Vector3(0.135f, 0.12f, 0.135f));

                // 4. BoxCollider on Layer 8 so characters & procedural scatter respect the post
                var pCol = new GameObject("LanternPostCol") { layer = 8 };
                pCol.transform.SetParent(root, false);
                pCol.transform.position = new Vector3(x, gy + 2.25f, z);
                pCol.AddComponent<BoxCollider>().size = new Vector3(0.78f, 4.5f, 0.78f);
                postCount++;
            }

            int gCount = 0;
            foreach (var sp in spans)
            {
                Vector3 pa = new Vector3(sp.a.x, EchoTerrain.Height(sp.a.x, sp.a.z) + sp.a.y, sp.a.z);
                Vector3 pb = new Vector3(sp.b.x, EchoTerrain.Height(sp.b.x, sp.b.z) + sp.b.y, sp.b.z);
                Vector3 chord = pb - pa;
                Vector3 dir = chord.normalized;
                Vector3 side = Vector3.Cross(Vector3.up, dir).normalized;
                if (side.sqrMagnitude < 0.01f) side = Vector3.right;

                const int ropeSegs = 12;
                Vector3 PAt(float t) => Vector3.Lerp(pa, pb, t) - Vector3.up * (4f * sp.sag * t * (1f - t));
                for (int i = 0; i < ropeSegs; i++)
                {
                    Vector3 r0 = PAt(i / (float)ropeSegs), r1 = PAt((i + 1) / (float)ropeSegs);
                    Vector3 rd = (r1 - r0).normalized, ru = Vector3.Cross(side, rd).normalized;
                    mb.Box(SubTrim, (r0 + r1) * 0.5f, rd, ru, side, new Vector3((r1 - r0).magnitude + 0.02f, 0.045f, 0.045f), Iron);
                }

                for (int k = 1; k <= sp.count; k++)
                {
                    float t = k / (float)(sp.count + 1);
                    Vector3 lp = PAt(t);
                    mb.Box(SubTrim, lp - Vector3.up * 0.09f, Vector3.right, Vector3.up, Vector3.forward, new Vector3(0.03f, 0.18f, 0.03f), Iron);
                    mb.Box(SubTrim, lp - Vector3.up * 0.20f, Vector3.right, Vector3.up, Vector3.forward, new Vector3(0.22f, 0.04f, 0.22f), Iron);
                    mb.Box(SubTrim, lp - Vector3.up * 0.48f, Vector3.right, Vector3.up, Vector3.forward, new Vector3(0.20f, 0.04f, 0.20f), Iron);
                    AddGlowCube(lv, ln, luv, lt, lp - Vector3.up * 0.34f, new Vector3(0.13f, 0.12f, 0.13f));
                }
                gCount++;
            }
            return gCount;
        }

        // ========================================================================================================
        // 4. North Backdrop Curtain Wall with Double-Eave OT2 Watchtowers (重檐箭楼) & Double-Eave Gatehouse
        // ========================================================================================================
        void BuildBackdropCurtainWall(MeshBuf mb, List<Vector3> lv, List<Vector3> ln, List<Vector2> luv, List<int> lt)
        {
            const float kM = EchoTerraceScene.MapScale;
            const float wallZ = 51.5f * kM, wallThick = 2.6f, wallH = 6.5f;
            const float mainGateX = -2.0f * kM, mainGateGap = 5.4f;
            const float neRoadX = 20.0f * kM, neGap = 5.6f;

            void WallRun(float xStart, float xEnd)
            {
                if (xEnd <= xStart + 0.5f) return;
                float span = xEnd - xStart;
                int segs = Mathf.Max(1, Mathf.RoundToInt(span / 4.5f));
                float segW = span / segs;
                for (int i = 0; i < segs; i++)
                {
                    float cx = xStart + (i + 0.5f) * segW;
                    float gy = EchoTerrain.Ground(cx, wallZ);
                    mb.Box(SubStone, new Vector3(cx, gy + wallH * 0.5f - 1.5f, wallZ), Vector3.right, Vector3.up, Vector3.forward, new Vector3(segW + 0.08f, wallH + 3.0f, wallThick), Stone);
                    float topY = gy + wallH;
                    mb.Box(SubTrim,  new Vector3(cx, topY + 0.12f, wallZ), Vector3.right, Vector3.up, Vector3.forward, new Vector3(segW + 0.12f, 0.24f, wallThick + 0.28f), Stone);
                    for (int k = 0; k < 2; k++)
                    {
                        float mx = cx + (k == 0 ? -segW * 0.25f : segW * 0.25f);
                        mb.Box(SubStone, new Vector3(mx, topY + 0.62f, wallZ - wallThick * 0.34f), Vector3.right, Vector3.up, Vector3.forward, new Vector3(segW * 0.34f, 0.78f, 0.45f), Stone);
                    }
                    mb.Box(SubTrim, new Vector3(cx, topY - 0.65f, wallZ - wallThick * 0.5f - 0.12f), Vector3.right, Vector3.up, Vector3.forward, new Vector3(segW, 0.22f, 0.26f), Beam);
                }
            }

            WallRun(-42f * kM, mainGateX - mainGateGap * 0.5f - 1.5f);
            WallRun(mainGateX + mainGateGap * 0.5f + 1.5f, neRoadX - neGap * 0.5f - 1.0f);
            WallRun(neRoadX + neGap * 0.5f + 1.0f, 30f * kM);

            // 4 Monumental Two-Tier Overhanging OT2 Watchtowers (重檐箭楼, inspired by OT2 Shot #4)
            float[] towerXs = { mainGateX - mainGateGap * 0.5f - 1.8f, mainGateX + mainGateGap * 0.5f + 1.8f, -28f * kM, 15.5f * kM };
            float[] towerHs = { 9.6f, 9.6f, 8.6f, 8.6f };
            for (int i = 0; i < towerXs.Length; i++)
            {
                float tx = towerXs[i], tz = wallZ - 0.5f, gy = EchoTerrain.Ground(tx, tz), th = towerHs[i], tw = i < 2 ? 4.15f : 4.30f;

                // Battered lower stone plinth + main coursed-stone tower shaft + south arrow-slit embrasure
                mb.Box(SubStone, new Vector3(tx, gy + 0.8f, tz), Vector3.right, Vector3.up, Vector3.forward, new Vector3(tw + 0.55f, 5.2f, tw + 0.55f), Stone);
                mb.Box(SubStone, new Vector3(tx, gy + th * 0.5f - 1.8f, tz), Vector3.right, Vector3.up, Vector3.forward, new Vector3(tw, th + 3.6f, tw), Stone);
                mb.Box(SubTrim,  new Vector3(tx, gy + th * 0.58f, tz - tw * 0.5f - 0.02f), Vector3.right, Vector3.up, Vector3.forward, new Vector3(0.24f, 1.45f, 0.12f), Iron);

                // Timber machicolation corbels & parapet cornice at gy + th
                float topStoneY = gy + th;
                mb.Box(SubStone, new Vector3(tx, topStoneY + 0.14f, tz), Vector3.right, Vector3.up, Vector3.forward, new Vector3(tw + 0.62f, 0.28f, tw + 0.62f), Stone);
                for (int c = -1; c <= 1; c++)
                {
                    mb.Box(SubTrim, new Vector3(tx + c * (tw * 0.34f), topStoneY - 0.14f, tz), Vector3.right, Vector3.up, Vector3.forward, new Vector3(0.24f, 0.30f, tw + 0.72f), Beam);
                    mb.Box(SubTrim, new Vector3(tx, topStoneY - 0.14f, tz + c * (tw * 0.34f)), Vector3.right, Vector3.up, Vector3.forward, new Vector3(tw + 0.72f, 0.30f, 0.24f), Beam);
                }

                // Lower watchtower gallery story (1.35m tall)
                float lowGalBot = topStoneY + 0.28f;
                const float lowGalH = 1.35f;
                foreach (float sx in new[] { -1f, 1f })
                    foreach (float sz in new[] { -1f, 1f })
                        mb.Box(SubTrim, new Vector3(tx + sx * (tw * 0.42f), lowGalBot + lowGalH * 0.5f, tz + sz * (tw * 0.42f)),
                            Vector3.right, Vector3.up, Vector3.forward, new Vector3(0.30f, lowGalH, 0.30f), Beam);
                mb.Box(SubTrim, new Vector3(tx, lowGalBot + 0.55f, tz), Vector3.right, Vector3.up, Vector3.forward, new Vector3(tw + 0.16f, 0.14f, tw + 0.16f), Beam);
                mb.Box(SubTrim, new Vector3(tx, lowGalBot + lowGalH - 0.10f, tz), Vector3.right, Vector3.up, Vector3.forward, new Vector3(tw + 0.40f, 0.20f, tw + 0.40f), Beam);

                // Tier 1: Wide Flared Lower Roof Skirt (下层重檐腰檐)
                float skirtBaseY = lowGalBot + lowGalH;
                float upperW = tw * 0.72f;
                mb.FlaredSkirtRoof(new Vector3(tx, skirtBaseY, tz), Quaternion.identity, tw + 2.05f, tw + 2.05f, upperW + 0.20f, upperW + 0.20f, 1.24f, true);

                // Upper Lantern Gallery (上层望楼: 1.52m tall) + carved railing + warm watchtower beacon core
                float upGalBot = skirtBaseY + 1.24f;
                const float upGalH = 1.52f;
                mb.Box(SubTrim, new Vector3(tx, upGalBot + upGalH * 0.5f, tz), Vector3.right, Vector3.up, Vector3.forward, new Vector3(upperW * 0.84f, upGalH, upperW * 0.84f), Planks);
                foreach (float sx in new[] { -1f, 1f })
                    foreach (float sz in new[] { -1f, 1f })
                        mb.Box(SubTrim, new Vector3(tx + sx * (upperW * 0.46f), upGalBot + upGalH * 0.5f, tz + sz * (upperW * 0.46f)),
                            Vector3.right, Vector3.up, Vector3.forward, new Vector3(0.24f, upGalH, 0.24f), Beam);
                mb.Box(SubTrim, new Vector3(tx, upGalBot + 0.52f, tz), Vector3.right, Vector3.up, Vector3.forward, new Vector3(upperW + 0.28f, 0.11f, upperW + 0.28f), Beam);
                mb.Box(SubTrim, new Vector3(tx, upGalBot + upGalH - 0.10f, tz), Vector3.right, Vector3.up, Vector3.forward, new Vector3(upperW + 0.36f, 0.20f, upperW + 0.36f), Beam);
                AddGlowCube(lv, ln, luv, lt, new Vector3(tx, upGalBot + 0.78f, tz - upperW * 0.38f), new Vector3(0.24f, 0.22f, 0.18f));

                // Tier 2: Steeper Upper Pyramidal/Hipped Roof + Golden/Iron Roof-Ridge Finial & Horns
                mb.HippedCrownRoof(new Vector3(tx, upGalBot + upGalH, tz), Quaternion.identity, tw + 1.15f, tw + 1.15f, 2.65f, true, 1.32f);
            }

            // Double-Eave Main Gatehouse (北城门主城楼) at mainGateX
            float gGy = EchoTerrain.Ground(mainGateX, wallZ);
            float gateZ = wallZ - 0.2f;
            float gateSpanW = mainGateGap + 1.6f; // 7.0m masonry bridge
            mb.Box(SubStone, new Vector3(mainGateX, gGy + 6.45f, gateZ), Vector3.right, Vector3.up, Vector3.forward, new Vector3(gateSpanW, 3.1f, wallThick + 0.7f), Stone);
            mb.Box(SubTrim,  new Vector3(mainGateX, gGy + 4.85f, gateZ), Vector3.right, Vector3.up, Vector3.forward, new Vector3(gateSpanW + 0.2f, 0.28f, wallThick + 0.9f), Beam);
            mb.Box(SubTrim,  new Vector3(mainGateX, gGy + 2.35f, wallZ + 0.2f), Vector3.right, Vector3.up, Vector3.forward, new Vector3(mainGateGap - 0.6f, 4.7f, 0.4f), Iron);

            // Gatehouse Tier 1 Wide Flared Skirt + Upper Pavilion Gallery + Tier 2 Steep Overhanging Hipped Roof with Golden Ridge Horns
            float ghTier1Y = gGy + 8.00f;
            mb.FlaredSkirtRoof(new Vector3(mainGateX, ghTier1Y, gateZ), Quaternion.identity, gateSpanW + 2.35f, wallThick + 2.55f, gateSpanW - 0.30f, wallThick + 0.40f, 1.28f, true);

            float ghGalY = ghTier1Y + 1.28f;
            const float ghGalH = 1.62f;
            float ghUpW = gateSpanW - 0.45f, ghUpD = wallThick + 0.25f;
            mb.Box(SubTrim, new Vector3(mainGateX, ghGalY + ghGalH * 0.5f, gateZ), Vector3.right, Vector3.up, Vector3.forward, new Vector3(ghUpW * 0.88f, ghGalH, ghUpD * 0.84f), Planks);
            for (int k = 0; k < 4; k++)
            {
                float gx = mainGateX + Mathf.Lerp(-ghUpW * 0.46f, ghUpW * 0.46f, k / 3f);
                foreach (float sz in new[] { -1f, 1f })
                    mb.Box(SubTrim, new Vector3(gx, ghGalY + ghGalH * 0.5f, gateZ + sz * (ghUpD * 0.45f)), Vector3.right, Vector3.up, Vector3.forward, new Vector3(0.24f, ghGalH, 0.24f), Beam);
            }
            mb.Box(SubTrim, new Vector3(mainGateX, ghGalY + 0.56f, gateZ), Vector3.right, Vector3.up, Vector3.forward, new Vector3(ghUpW + 0.26f, 0.12f, ghUpD + 0.26f), Beam);
            mb.Box(SubTrim, new Vector3(mainGateX, ghGalY + ghGalH - 0.10f, gateZ), Vector3.right, Vector3.up, Vector3.forward, new Vector3(ghUpW + 0.36f, 0.22f, ghUpD + 0.36f), Beam);
            foreach (float lx in new[] { -1.8f, 0f, 1.8f })
                AddGlowCube(lv, ln, luv, lt, new Vector3(mainGateX + lx, ghGalY + 0.82f, gateZ - ghUpD * 0.44f), new Vector3(0.20f, 0.20f, 0.14f));

            mb.HippedCrownRoof(new Vector3(mainGateX, ghGalY + ghGalH, gateZ), Quaternion.identity, gateSpanW + 1.55f, wallThick + 1.95f, 2.38f, true, 1.10f);

            // Upgraded NE Road Arch Gatehouse with Hipped Roof & Golden Ridge Horns
            float neGy = EchoTerrain.Ground(neRoadX, wallZ);
            mb.Box(SubStone, new Vector3(neRoadX, neGy + 6.4f, wallZ), Vector3.right, Vector3.up, Vector3.forward, new Vector3(neGap + 1.8f, 2.6f, wallThick + 0.3f), Stone);
            mb.Box(SubTrim,  new Vector3(neRoadX, neGy + 5.15f, wallZ), Vector3.right, Vector3.up, Vector3.forward, new Vector3(neGap + 1.6f, 0.26f, wallThick + 0.45f), Beam);
            mb.HippedCrownRoof(new Vector3(neRoadX, neGy + 7.7f, wallZ), Quaternion.identity, neGap + 2.8f, wallThick + 1.5f, 1.75f, true, 0.72f);
        }

        // ========================================================================================================
        // Foundation Podiums, Market Pergolas & Framing Cottages
        // ========================================================================================================
        int AnchorHillsideBuildings(MeshBuf mb)
        {
            string[] hillsideTargets =
            {
                "07_石砌礼拜堂", "06_药剂师小屋", "01_木梁茅草小屋", "07_冒险者公会",
                "21_古代石神龛", "04_双层木梁民居", "02_石砌灰泥小屋", "05_乡村面包房",
                "03_旅舍", "03_宽敞农庄", "08_木构谷仓", "09_村庄瞭望塔", "East_wallhouse"
            };
            var anchoredRoots = new HashSet<int>();
            int count = 0;

            foreach (var r in FindObjectsByType<MeshRenderer>(FindObjectsSortMode.None))
            {
                if (!r || !r.enabled || !r.gameObject.activeInHierarchy) continue;
                bool isHome = r.transform.root && r.transform.root.name == "House_Home" && r.name == "Model";
                bool isCluster = r.name.Contains("(StageCluster)");
                bool match = isCluster || isHome;
                if (!match) foreach (var k in hillsideTargets) if (r.name.StartsWith(k)) { match = true; break; }
                if (!match) continue;

                Transform keyTr = isHome ? r.transform.root : r.transform;
                if (!anchoredRoots.Add(keyTr.GetInstanceID())) continue;

                var b = r.bounds;
                if (b.center.z < -165f || b.center.z > 92f) continue;

                // Sample 3x3 grid under building footprint + outer 1.5m ring to catch both sloped pads and nearby terrace drops
                float minG = 1e9f, maxG = -1e9f, ringMinG = 1e9f;
                for (int sx = -1; sx <= 1; sx++)
                    for (int sz = -1; sz <= 1; sz++)
                    {
                        float px = b.center.x + sx * b.extents.x * 0.86f;
                        float pz = b.center.z + sz * b.extents.z * 0.86f;
                        float g = EchoTerrain.Height(px, pz);
                        minG = Mathf.Min(minG, g);
                        maxG = Mathf.Max(maxG, g);

                        float rx = b.center.x + sx * (b.extents.x + 1.5f);
                        float rz = b.center.z + sz * (b.extents.z + 1.5f);
                        ringMinG = Mathf.Min(ringMinG, EchoTerrain.Height(rx, rz));
                    }

                bool hasSlope = (maxG - minG) >= 0.22f;
                bool nearTerraceDrop = (maxG - ringMinG) >= 0.42f;
                bool hoverGap = (b.min.y - minG) >= 0.14f;
                if (!hasSlope && !nearTerraceDrop && !hoverGap) continue;

                // Keep House_Home's podium top below its front picket-gate threshold while grounding any sloped outer corners
                float topY = isHome
                    ? Mathf.Min(b.min.y + 0.08f, minG + 0.06f)
                    : Mathf.Clamp(Mathf.Max(b.min.y + 0.24f, maxG + 0.04f), minG + 0.18f, b.min.y + 0.44f);
                float botY = Mathf.Min(minG, ringMinG) - 2.2f;
                float podH = Mathf.Max(1.0f, topY - botY);

                Quaternion rot = Quaternion.Euler(0f, keyTr.eulerAngles.y, 0f);
                Vector3 rr = rot * Vector3.right, ff = rot * Vector3.forward;
                Vector3 podC = new Vector3(b.center.x, (topY + botY) * 0.5f, b.center.z);
                var mf = r.GetComponent<MeshFilter>();
                Bounds lb = mf && mf.sharedMesh ? mf.sharedMesh.bounds : b;
                Vector3 sc = r.transform.lossyScale;
                float scaleFactor = isHome ? 0.86f : 0.84f;
                float pw = (mf && mf.sharedMesh ? lb.size.x * sc.x : b.size.x) * scaleFactor;
                float pd = (mf && mf.sharedMesh ? lb.size.z * sc.z : b.size.z) * scaleFactor;

                // Solid bevelled Stone masonry podium + projecting stone water-table ledge at topY + 0.05f
                mb.Box(SubStone, podC, rr, Vector3.up, ff, new Vector3(pw, podH, pd), Stone);
                mb.Box(SubStone, new Vector3(b.center.x, (Mathf.Min(topY - 0.18f, minG + 0.10f) + botY) * 0.5f, b.center.z), rr, Vector3.up, ff,
                    new Vector3(pw + 0.26f, Mathf.Max(0.6f, Mathf.Min(topY - 0.18f, minG + 0.10f) - botY), pd + 0.26f), Stone);
                mb.Box(SubTrim, new Vector3(b.center.x, topY + 0.05f, b.center.z), rr, Vector3.up, ff, new Vector3(pw + 0.18f, 0.14f, pd + 0.18f), Stone);
                count++;
            }
            return count;
        }

        int BuildOffRoadAwnings(MeshBuf mb, Transform root, List<Vector3> lv, List<Vector3> ln, List<Vector2> luv, List<int> lt)
        {
            // 3 rich timber market pergolas around South, East, and West perimeter of Central Plaza (1.75x coordinates + safe fallbacks)
            var slots = new (Vector2[] cands, float yaw, float w, float d, float h)[]
            {
                (new[] { new Vector2(-9.6f, -23.5f), new Vector2(-11.4f, -25.2f), new Vector2(-8.2f, -25.8f) },  22f, 3.8f, 2.5f, 2.95f),
                (new[] { new Vector2(14.6f,   8.8f), new Vector2(15.6f,  -15.4f), new Vector2(16.2f,   5.2f) }, -108f, 3.4f, 2.3f, 2.80f),
                (new[] { new Vector2(-26.2f,  4.5f), new Vector2(-25.6f,  10.8f), new Vector2(-27.2f,  1.2f) },   82f, 3.4f, 2.3f, 2.80f),
            };

            int placed = 0;
            foreach (var sl in slots)
            {
                Vector2 chosen = default;
                bool ok = false;
                foreach (var cd in sl.cands)
                {
                    if (FootprintClear(cd.x, cd.y, 2.2f)) { chosen = cd; ok = true; break; }
                }
                if (!ok) continue;

                float gy = EchoTerrain.Height(chosen.x, chosen.y);
                Quaternion rot = Quaternion.Euler(0f, sl.yaw, 0f);
                Vector3 r = rot * Vector3.right, f = rot * Vector3.forward;
                Vector3 c = new Vector3(chosen.x, gy, chosen.y);

                // 4 Stone post footings + Beam posts + upper ring beams + diagonal knee-braces
                foreach (float sx in new[] { -1f, 1f })
                    foreach (float sz in new[] { -1f, 1f })
                    {
                        Vector3 pBase = c + r * (sx * sl.w * 0.43f) + f * (sz * sl.d * 0.42f);
                        mb.Box(SubStone, pBase - Vector3.up * 0.08f, r, Vector3.up, f, new Vector3(0.36f, 0.42f, 0.36f), Stone);
                        mb.Box(SubTrim,  pBase + Vector3.up * (sl.h * 0.5f), r, Vector3.up, f, new Vector3(0.19f, sl.h, 0.19f), Beam);
                        Vector3 k0 = pBase + Vector3.up * (sl.h - 0.58f);
                        Vector3 k1 = pBase - r * (sx * 0.48f) + Vector3.up * (sl.h - 0.10f);
                        Vector3 kd = (k1 - k0).normalized, ku = Vector3.Cross(f, kd).normalized;
                        mb.Box(SubTrim, (k0 + k1) * 0.5f, kd, ku, f, new Vector3((k1 - k0).magnitude, 0.11f, 0.11f), Beam);
                    }
                foreach (float sz in new[] { -1f, 1f })
                    mb.Box(SubTrim, c + Vector3.up * (sl.h - 0.08f) + f * (sz * sl.d * 0.42f), r, Vector3.up, f, new Vector3(sl.w + 0.24f, 0.18f, 0.18f), Beam);
                foreach (float sx in new[] { -1f, 1f })
                    mb.Box(SubTrim, c + Vector3.up * (sl.h - 0.08f) + r * (sx * sl.w * 0.43f), r, Vector3.up, f, new Vector3(0.18f, 0.18f, sl.d + 0.24f), Beam);

                // Merchant plank counter + thick oak counter top + stacked crates & iron-banded barrel props
                Vector3 cntC = c + Vector3.up * 0.46f + f * (sl.d * 0.24f);
                mb.Box(SubStone, cntC, r, Vector3.up, f, new Vector3(sl.w * 0.80f, 0.86f, 0.68f), Planks);
                mb.Box(SubTrim,  cntC + Vector3.up * 0.46f, r, Vector3.up, f, new Vector3(sl.w * 0.86f, 0.09f, 0.78f), Beam);

                // Crate stack & coopered barrel behind counter
                Vector3 cr1 = c + Vector3.up * 0.30f - r * (sl.w * 0.24f) - f * (sl.d * 0.18f);
                mb.Box(SubStone, cr1, r, Vector3.up, f, new Vector3(0.64f, 0.56f, 0.58f), Planks);
                mb.Box(SubStone, cr1 + Vector3.up * 0.50f + r * 0.06f, Quaternion.Euler(0f, 14f, 0f) * r, Vector3.up, Quaternion.Euler(0f, 14f, 0f) * f, new Vector3(0.48f, 0.44f, 0.46f), Planks);
                Vector3 brl = c + Vector3.up * 0.40f + r * (sl.w * 0.26f) - f * (sl.d * 0.20f);
                mb.Box(SubStone, brl, r, Vector3.up, f, new Vector3(0.56f, 0.78f, 0.56f), Planks);
                mb.Box(SubTrim,  brl + Vector3.up * 0.22f, r, Vector3.up, f, new Vector3(0.60f, 0.05f, 0.60f), Iron);
                mb.Box(SubTrim,  brl - Vector3.up * 0.22f, r, Vector3.up, f, new Vector3(0.60f, 0.05f, 0.60f), Iron);

                // Tiled Shingle roof + warm hanging pergola lantern
                mb.PyramidRoof(SubRoof, c + Vector3.up * sl.h, rot, sl.w + 0.75f, sl.d + 0.75f, 1.18f, Shingle);
                Vector3 lanP = c + Vector3.up * (sl.h - 0.10f) + f * (sl.d * 0.36f);
                mb.Box(SubTrim, lanP - Vector3.up * 0.08f, Vector3.right, Vector3.up, Vector3.forward, new Vector3(0.03f, 0.16f, 0.03f), Iron);
                mb.Box(SubTrim, lanP - Vector3.up * 0.18f, Vector3.right, Vector3.up, Vector3.forward, new Vector3(0.22f, 0.04f, 0.22f), Iron);
                mb.Box(SubTrim, lanP - Vector3.up * 0.44f, Vector3.right, Vector3.up, Vector3.forward, new Vector3(0.18f, 0.04f, 0.18f), Iron);
                AddGlowCube(lv, ln, luv, lt, lanP - Vector3.up * 0.31f, new Vector3(0.12f, 0.11f, 0.12f));

                var colGo = new GameObject("StallCol") { layer = 8 };
                colGo.transform.SetParent(root, false);
                colGo.transform.SetPositionAndRotation(c + Vector3.up * (sl.h * 0.45f), rot);
                colGo.AddComponent<BoxCollider>().size = new Vector3(sl.w * 0.9f, sl.h * 0.9f, sl.d * 0.9f);
                placed++;
            }
            return placed;
        }

        int PlaceOffRoadFillerCottages(Transform root)
        {
            GameObject smallHut = null, twoStorey = null;
            foreach (var r in FindObjectsByType<MeshRenderer>(FindObjectsSortMode.None))
            {
                if (!r) continue;
                if (!smallHut && r.name.StartsWith("01_木梁茅草小屋")) smallHut = r.gameObject;
                if (!twoStorey && r.name.StartsWith("04_双层木梁民居")) twoStorey = r.gameObject;
            }
            if (!smallHut && !twoStorey) return 0;

            var placements = new (GameObject src, Vector2[] cands, float yaw, float scaleMul)[]
            {
                (smallHut ? smallHut : twoStorey, new[] { new Vector2(15.8f, -26.5f), new Vector2(16.4f, -24.0f), new Vector2(-13.5f, -26.5f) }, 308f, 0.88f),
                (twoStorey ? twoStorey : smallHut, new[] { new Vector2(14.8f,  38.5f), new Vector2(15.8f,  38.5f), new Vector2(-28.5f,  38.5f) }, 215f, 0.86f),
            };

            int placed = 0;
            foreach (var pl in placements)
            {
                if (!pl.src) continue;
                Vector2 chosen = default;
                bool ok = false;
                foreach (var cd in pl.cands)
                {
                    if (FootprintClear(cd.x, cd.y, 4.2f)) { chosen = cd; ok = true; break; }
                }
                if (!ok) continue;

                float gy = EchoTerrain.Height(chosen.x, chosen.y);
                var clone = Instantiate(pl.src, root);
                clone.name = pl.src.name + " (StageCluster)";
                clone.transform.SetPositionAndRotation(new Vector3(chosen.x, gy - 0.12f, chosen.y), Quaternion.Euler(0f, pl.yaw, 0f));
                clone.transform.localScale = pl.src.transform.lossyScale * pl.scaleMul;
                foreach (var tr in clone.GetComponentsInChildren<Transform>(true)) tr.gameObject.isStatic = false;
                placed++;
            }
            return placed;
        }
    }
}
