using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace EchoDemo
{
    /// <summary>Reads the painted terrain and dresses two things it cannot show itself. Slopes: long rock ledges laid along the contour, turf and bushes on them, leaves hanging over
    /// their fronts, so a hillside stops being a gravel sheet. Road edges: grass roots on the grass side and pebbles on the road side, so the soft blend between the two gets a real
    /// border. Everything is merged per 40 m chunk (culled as a unit, one draw per material) and appears at once.</summary>
    public class EchoTerrainDressing : MonoBehaviour
    {
        public static void Boot()
        {
            if (EchoValleySceneManifest.IsAnyLoadedValleyBaked()) return;
            if (FindFirstObjectByType<EchoTerrainDressing>()) return;
            if (System.Array.IndexOf(System.Environment.GetCommandLineArgs(), "-nodressing") >= 0) return;
            new GameObject("EchoTerrainDressing").AddComponent<EchoTerrainDressing>();
        }

        const float Chunk = 40f, Reach = 130f, WaterY = -0.55f;

        class Part
        {
            public readonly List<Vector3> v = new(), n = new(); public readonly List<Vector2> uv = new(); public readonly List<Color32> c = new(); public readonly List<int> t = new();
            public Mesh Build(string name, Vector3 origin)
            {
                for (int i = 0; i < v.Count; i++) v[i] -= origin;
                var m = new Mesh { name = name, indexFormat = IndexFormat.UInt32 };
                m.SetVertices(v); m.SetNormals(n); m.SetUVs(0, uv); if (c.Count == v.Count) m.SetColors(c); m.SetTriangles(t, 0); m.RecalculateBounds();
                return m;
            }
        }
        class Cell { public Part rock = new(), blade = new(), leaf = new(); public float y; public int n; }
        readonly Dictionary<Vector2Int, Cell> cells = new();

        Cell At(Vector3 p)
        {
            var k = new Vector2Int(Mathf.FloorToInt(p.x / Chunk), Mathf.FloorToInt(p.z / Chunk));
            if (!cells.TryGetValue(k, out var c)) cells[k] = c = new Cell();
            c.y += p.y; c.n++;
            return c;
        }

        // a lumpy unit ball: three shapes are enough once stretched and turned
        struct Lump { public Vector3[] v, n; public Vector2[] uv; public int[] t; }
        static Lump MakeLump(int seed)
        {
            const int Lat = 6, Lon = 10; var r = new System.Random(seed);
            var bumps = new Vector3[7]; var amp = new float[7];
            for (int i = 0; i < 7; i++) { bumps[i] = new Vector3((float)r.NextDouble() - 0.5f, (float)r.NextDouble() - 0.5f, (float)r.NextDouble() - 0.5f).normalized; amp[i] = 0.1f + (float)r.NextDouble() * 0.2f; }
            var v = new List<Vector3>(); var uv = new List<Vector2>(); var t = new List<int>();
            for (int y = 0; y <= Lat; y++)
                for (int x = 0; x <= Lon; x++)
                {
                    float a = x * 6.2832f / Lon, b = y * 3.1416f / Lat; var d = new Vector3(Mathf.Sin(b) * Mathf.Cos(a), Mathf.Cos(b), Mathf.Sin(b) * Mathf.Sin(a));
                    float h = 1f; for (int i = 0; i < 7; i++) h += amp[i] * (Mathf.Max(0, Vector3.Dot(d, bumps[i])) - 0.3f);
                    v.Add(d * h); uv.Add(new Vector2(x / (float)Lon * 2f, y / (float)Lat));
                }
            for (int y = 0; y < Lat; y++)
                for (int x = 0; x < Lon; x++) { int p = y * (Lon + 1) + x, q = p + Lon + 1; t.Add(p); t.Add(p + 1); t.Add(q); t.Add(p + 1); t.Add(q + 1); t.Add(q); }
            var m = new Mesh(); m.SetVertices(v); m.SetTriangles(t, 0); m.RecalculateNormals(); var n = m.normals;
            for (int y = 0; y <= Lat; y++) { var e = (n[y * (Lon + 1)] + n[y * (Lon + 1) + Lon]).normalized; n[y * (Lon + 1)] = e; n[y * (Lon + 1) + Lon] = e; }
            Destroy(m);
            return new Lump { v = v.ToArray(), n = n, uv = uv.ToArray(), t = t.ToArray() };
        }

        static void AddLump(Part p, in Lump l, Vector3 pos, Quaternion rot, Vector3 size, float uvScale)
        {
            int s = p.v.Count; var inv = new Vector3(1f / Mathf.Max(size.x, 0.01f), 1f / Mathf.Max(size.y, 0.01f), 1f / Mathf.Max(size.z, 0.01f));
            for (int i = 0; i < l.v.Length; i++)
            {
                var s3 = Vector3.Scale(l.v[i], size);
                p.v.Add(pos + rot * s3);
                p.n.Add((rot * Vector3.Scale(l.n[i], inv)).normalized);
                p.uv.Add(new Vector2(s3.x + s3.z, s3.y) * uvScale + new Vector2(pos.x * 0.13f, pos.z * 0.13f));   // texture at its true size, never drawn out along the stone
            }
            foreach (var i in l.t) p.t.Add(s + i);
        }

        static void AddLeafCard(Part p, System.Random r, Vector3 c, float size, Vector3 normal, float shade)
        {
            var fw = (normal + new Vector3((float)r.NextDouble() - 0.5f, (float)r.NextDouble() - 0.5f, (float)r.NextDouble() - 0.5f) * 0.6f).normalized;
            var a = Vector3.Cross(fw, Mathf.Abs(fw.y) > 0.9f ? Vector3.right : Vector3.up).normalized * size * 0.5f; var b = Vector3.Cross(fw, a);
            byte sh = (byte)(Mathf.Clamp01(shade) * 255), wind = (byte)r.Next(256); var col = new Color32(sh, sh, sh, wind); int s = p.v.Count;
            p.v.Add(c - a - b); p.v.Add(c - a + b); p.v.Add(c + a + b); p.v.Add(c + a - b);
            p.uv.Add(new Vector2(0, 0)); p.uv.Add(new Vector2(0, 1)); p.uv.Add(new Vector2(1, 1)); p.uv.Add(new Vector2(1, 0));
            for (int k = 0; k < 4; k++) { p.n.Add(normal); p.c.Add(col); }
            p.t.Add(s); p.t.Add(s + 1); p.t.Add(s + 2); p.t.Add(s); p.t.Add(s + 2); p.t.Add(s + 3);
        }

        IEnumerator Start()
        {
            yield return new WaitForSeconds(5.5f);   // after EchoTownMaterials Pass 1 and EchoStyleUnify 4s pass
            var terrain = FindFirstObjectByType<Terrain>(); if (!terrain) yield break;
            Material bladeMat = null, leafMat = null, rockMat = null;
            for (int attempt = 0; attempt < 6; attempt++)
            {
                foreach (var r in FindObjectsByType<MeshRenderer>(FindObjectsSortMode.None))
                {
                    foreach (var m in r.sharedMaterials)
                    {
                        if (!m || !m.shader) continue;
                        if (m.shader.name == "Echo/Foliage" && m.GetTexture("_MainTex") is Texture t)
                        {
                            if (!bladeMat && t.name == "grass_tuft") bladeMat = m;
                            else if (!leafMat && t.name == "leaf_clump") leafMat = m;
                        }
                        else if (!rockMat && r.name.StartsWith("stone_01") && (m.shader.name == "Echo/RockTriplanarLit" || m.shader.name == "Universal Render Pipeline/Lit")) rockMat = m;
                    }
                    if (bladeMat && leafMat && rockMat) break;
                }
                if (leafMat && rockMat) break;
                yield return new WaitForSeconds(1f);
            }
            if (!bladeMat && leafMat)
            {
                var gt = Resources.Load<Texture2D>("EchoMaterials/grass_tuft");
                if (gt)
                {
                    gt.wrapMode = TextureWrapMode.Clamp;
                    bladeMat = new Material(leafMat) { name = "grass_tuft (Dressing)" };
                    bladeMat.SetTexture("_MainTex", gt);
                    bladeMat.SetColor("_Tint", new Color(0.36f, 0.48f, 0.32f));
                }
            }
            if (!bladeMat || !leafMat || !rockMat) { Debug.LogWarning($"[Dressing] materials missing: blade {bladeMat} leaf {leafMat} rock {rockMat}"); yield break; }

            // stone_01 alone is a warm brown, close to mud at this size; these belong with the grey walls and bridge
            rockMat = new Material(rockMat) { name = "Hill stone" };
            if (rockMat.HasProperty("_Color")) rockMat.SetColor("_Color", new Color(0.82f, 0.84f, 0.84f));
            if (rockMat.HasProperty("_BaseColor")) rockMat.SetColor("_BaseColor", new Color(0.72f, 0.78f, 0.84f));
            var clock = System.Diagnostics.Stopwatch.StartNew(); var total = System.Diagnostics.Stopwatch.StartNew();
            var d = terrain.terrainData; int res = d.alphamapResolution, layers = d.alphamapLayers; var a = d.GetAlphamaps(0, 0, res, res);
            int rock = 5, grass = 0, moss = 1, bank = 7; var road = new List<int> { 2, 3, 4, 9, 10 };
            for (int i = 0; i < d.terrainLayers.Length; i++)
            {
                var ln = d.terrainLayers[i].name;
                if (ln.StartsWith("rock")) rock = i; else if (ln.StartsWith("bank")) bank = i;
            }
            var org = terrain.transform.position; float cell = d.size.x / res;
            // The map paints river gravel far up the valley sides. Keep it at the water's edge; above that it turns to grass and moss, with bands of rock where it is steep.
            if (Application.isEditor && !d.name.Contains("(Clone)")) { d = Instantiate(d); terrain.terrainData = d; var tc = terrain.GetComponent<TerrainCollider>(); if (tc) tc.terrainData = d; }
            var hill = new bool[res, res]; var band = new bool[res, res]; int x0 = res, x1 = -1, y0 = res, y1 = -1;
            for (int y = 0; y < res; y++)
                for (int x = 0; x < res; x++)
                {
                    float w = a[y, x, bank]; if (w < 0.25f) continue;
                    float wx = org.x + (x + 0.5f) * cell, wz = org.z + (y + 0.5f) * cell, h = terrain.SampleHeight(new Vector3(wx, 0, wz)) + org.y;
                    float up = Mathf.InverseLerp(0.9f, 2.4f, h + (Mathf.PerlinNoise(wx * 0.31f, wz * 0.31f) - 0.5f) * 0.9f); if (up <= 0) continue;
                    float steep = d.GetSteepness((wx - org.x) / d.size.x, (wz - org.z) / d.size.z);
                    bool stone = steep > 24f && Mathf.PerlinNoise(wx * 0.09f + 7f, wz * 0.09f) + Mathf.Sin(h * 2.1f) * 0.14f > 0.5f;
                    float moved = w * up, mossShare = Mathf.PerlinNoise(wx * 0.17f, wz * 0.17f + 3f);
                    a[y, x, bank] -= moved;
                    a[y, x, moss] += moved * mossShare; a[y, x, grass] += moved * (1 - mossShare);   // never the terrain's rock layer: it smears on a slope; the rock is real ledges
                    hill[y, x] = up > 0.5f; band[y, x] = stone && up > 0.5f;
                    x0 = Mathf.Min(x0, x); x1 = Mathf.Max(x1, x); y0 = Mathf.Min(y0, y); y1 = Mathf.Max(y1, y);
                }
            if (x1 >= x0)
            {
                var part = new float[y1 - y0 + 1, x1 - x0 + 1, d.alphamapLayers];
                for (int y = y0; y <= y1; y++) for (int x = x0; x <= x1; x++) for (int l = 0; l < d.alphamapLayers; l++) part[y - y0, x - x0, l] = a[y, x, l];
                d.SetAlphamaps(x0, y0, part);
            }
            // reeds the map stood on the gravel, now well up a dry hillside
            foreach (var r in FindObjectsByType<MeshRenderer>(FindObjectsSortMode.None))
                if (r.name.StartsWith("23") && terrain.SampleHeight(r.bounds.center) + org.y > WaterY + 0.7f) r.gameObject.SetActive(false);
            var rng = new System.Random(911); var shapes = new[] { MakeLump(1), MakeLump(2), MakeLump(3) };
            int slabs = 0, tufts = 0, pebbles = 0, vines = 0;
            for (int y = 2; y < res - 2; y++)
            {
                for (int x = 2; x < res - 2; x++)
                {
                    float wx = org.x + (x + 0.5f) * cell, wz = org.z + (y + 0.5f) * cell;
                    if (EchoTerraceScene.InTerraceRegion(wx, wz)) continue;   // Blender 3D Terraces own expanded Village, Windmill/Guild & East Sanctuary cliffs/paths
                    if (wx * wx + wz * wz > Reach * Reach) continue;
                    float rockW = a[y, x, rock], grassW = a[y, x, grass] + a[y, x, moss], roadW = 0; foreach (var l in road) roadW += a[y, x, l];
                    if (rockW < 0.4f && !hill[y, x] && (roadW < 0.2f || roadW > 0.8f)) continue;
                    float roll = (float)rng.NextDouble(), jx = (float)rng.NextDouble() * cell, jz = (float)rng.NextDouble() * cell;
                    var p = new Vector3(wx + jx - cell * 0.5f, 0, wz + jz - cell * 0.5f); p.y = terrain.SampleHeight(p) + org.y;
                    if (p.y < WaterY + 0.2f) continue;
                    var n = d.GetInterpolatedNormal((p.x - org.x) / d.size.x, (p.z - org.z) / d.size.z);
                    if (rockW >= 0.4f || band[y, x])
                    {
                        var contour = Vector3.Cross(Vector3.up, n); if (contour.sqrMagnitude < 0.004f) continue;
                        contour.Normalize(); var down = Vector3.Cross(contour, Vector3.up).normalized; if (Vector3.Dot(down, n) < 0) down = -down;
                        if (roll < 0.075f)
                        {
                            // a long ledge along the contour, half sunk in the slope, its top tilted back into the hill
                            float len = 0.6f + (float)rng.NextDouble() * 0.9f, tall = 0.3f + (float)rng.NextDouble() * 0.38f, deep = 0.5f + (float)rng.NextDouble() * 0.4f;
                            var rot = Quaternion.LookRotation(down, Vector3.up) * Quaternion.Euler(-6f + (float)rng.NextDouble() * 12f, 90f, 0);
                            AddLump(At(p).rock, shapes[rng.Next(3)], p + Vector3.up * tall * 0.2f, rot, new Vector3(deep, tall, len), 0.8f); slabs++;
                            // leaves over its front, in a little cascade down the slope
                            if (rng.NextDouble() < 0.5)
                            {
                                var top = p + Vector3.up * tall * 0.8f; int k = 2 + rng.Next(3); var side = contour * ((float)rng.NextDouble() - 0.5f) * len;
                                for (int i = 0; i < k; i++)
                                    AddLeafCard(At(p).leaf, rng, top + side + down * (deep * 0.8f + i * 0.2f) - Vector3.up * i * 0.26f, 0.62f - i * 0.05f, (down + Vector3.up * 0.8f).normalized, 0.85f - i * 0.1f);
                                vines++;
                            }
                        }
                        else if (roll < 0.21f) {  }
                        else if (roll < 0.235f)
                        {
                            var bc = p + Vector3.up * 0.3f; var cl = At(p).leaf; float sz = 0.6f + (float)rng.NextDouble() * 0.5f;
                            for (int i = 0; i < 9; i++) { var q = new Vector3((float)rng.NextDouble() - 0.5f, (float)rng.NextDouble() * 0.8f, (float)rng.NextDouble() - 0.5f) * sz * 1.4f; AddLeafCard(cl, rng, bc + q, sz, (q.normalized * 0.6f + Vector3.up).normalized, 0.72f + q.y * 0.3f); }
                        }
                    }
                    else if (hill[y, x])
                    {
                        if (roll < 0.1f) {  }
                    }
                    else if (grassW > 0.12f)
                    {
                        if (roadW >= 0.22f && roadW <= 0.78f && roll < 0.36f)
                        {
                            // Road-border flat curb cobbles & grass tufts softening the road/lawn seam
                            float s = 0.09f + (float)rng.NextDouble() * 0.16f;
                            AddLump(At(p).rock, shapes[rng.Next(3)], p + Vector3.up * s * 0.22f, Quaternion.Euler(0, (float)rng.NextDouble() * 360f, 0), new Vector3(s * 1.35f, s * 0.52f, s * 1.1f), 0.3f); pebbles++;
                            if (rng.NextDouble() < 0.55)
                            {
                                AddLeafCard(At(p).blade, rng, p + Vector3.up * 0.08f, 0.22f + (float)rng.NextDouble() * 0.12f, Vector3.up, 0.65f + (float)rng.NextDouble() * 0.25f);
                                tufts++;
                            }
                        }
                        else if (roadW >= 0.3f && roll < 0.56f)
                        {
                            float s = 0.045f + (float)(rng.NextDouble() * rng.NextDouble()) * 0.12f;
                            AddLump(At(p).rock, shapes[rng.Next(3)], p + Vector3.up * s * 0.2f, Quaternion.Euler(0, (float)rng.NextDouble() * 360f, 0), new Vector3(s * 1.2f, s * 0.65f, s), 0.25f); pebbles++;
                        }
                    }
                }
                if (clock.ElapsedMilliseconds > 8) { yield return null; clock.Restart(); }
            }

            // Targeted OT2 Terrace Retaining-Wall & Cliff Dressing Pass:
            // Uses EchoTerrain.Height gradient across a 1.4m kernel inside InTerraceRegion (excluding stair chutes)
            // to drape hanging ivy/vine cascades down stone retaining walls + cluster cobbles & grass tufts along wall feet.
            var hitBuf = new RaycastHit[8];
            const float tStep = 1.35f, kH = 0.70f; // 2 * 0.70m = 1.40m gradient kernel
            var regions = new (float x0, float x1, float z0, float z1)[]
            {
                (-81f, 30f, -67f, 86f),
                (50f, 102f, -124f, 38f),
            };
            foreach (var reg in regions)
            {
                for (float wz = reg.z0; wz <= reg.z1; wz += tStep)
                {
                    for (float wx = reg.x0; wx <= reg.x1; wx += tStep)
                    {
                        if (!EchoTerraceScene.InTerraceRegion(wx, wz)) continue;
                        if (EchoTerraceScene.IsStairChute(wx, wz) ||
                            EchoTerraceScene.IsStairChute(wx - 0.95f, wz) || EchoTerraceScene.IsStairChute(wx + 0.95f, wz) ||
                            EchoTerraceScene.IsStairChute(wx, wz - 0.95f) || EchoTerraceScene.IsStairChute(wx, wz + 0.95f))
                            continue;

                        float hL = EchoTerrain.Height(wx - kH, wz), hR = EchoTerrain.Height(wx + kH, wz);
                        float hD = EchoTerrain.Height(wx, wz - kH), hU = EchoTerrain.Height(wx, wz + kH);
                        float hMax = Mathf.Max(Mathf.Max(hL, hR), Mathf.Max(hD, hU));
                        float hMin = Mathf.Min(Mathf.Min(hL, hR), Mathf.Min(hD, hU));
                        float dH = hMax - hMin;
                        if (dH <= 1.4f || hMin < WaterY + 0.2f) continue;

                        Vector3 grad = new Vector3(hL - hR, 0f, hD - hU);
                        if (grad.sqrMagnitude < 0.04f) continue;
                        Vector3 down = grad.normalized;
                        Vector3 contour = new Vector3(-down.z, 0f, down.x);

                        // Snap precisely onto the 3D stone masonry retaining wall outer face (Layer 8 WallsAndCliffs)
                        Vector3 wallFace = new Vector3(wx, hMax, wz);
                        float crestY = hMax + 0.05f;
                        bool hitMasonry = false, blockedByProp = false;
                        Vector3 probeStart = new Vector3(wx, Mathf.Lerp(hMin, hMax, 0.68f), wz) + down * 1.55f;
                        int nh = Physics.RaycastNonAlloc(probeStart, -down, hitBuf, 3.1f, 1 << 8, QueryTriggerInteraction.Ignore);
                        float bestDist = 99f;
                        for (int hi = 0; hi < nh; hi++)
                        {
                            var col = hitBuf[hi].collider;
                            if (!col) continue;
                            if (col.name.Contains("WallsAndCliffs"))
                            {
                                if (hitBuf[hi].distance < bestDist)
                                {
                                    bestDist = hitBuf[hi].distance;
                                    wallFace = new Vector3(hitBuf[hi].point.x, hMax, hitBuf[hi].point.z);
                                    hitMasonry = true;
                                }
                            }
                            else if (hitBuf[hi].distance < 1.8f)
                            {
                                blockedByProp = true;
                            }
                        }
                        if (blockedByProp) continue;

                        if (hitMasonry)
                        {
                            // Detect parapet / coping crest height directly above the wall face
                            Vector3 topProbe = new Vector3(wallFace.x - down.x * 0.16f, hMax + 1.15f, wallFace.z - down.z * 0.16f);
                            int nTop = Physics.RaycastNonAlloc(topProbe, Vector3.down, hitBuf, 1.5f, 1 << 8, QueryTriggerInteraction.Ignore);
                            for (int ti = 0; ti < nTop; ti++)
                                if (hitBuf[ti].collider && hitBuf[ti].collider.name.Contains("WallsAndCliffs"))
                                    crestY = Mathf.Max(crestY, Mathf.Min(hMax + 0.72f, hitBuf[ti].point.y));
                        }

                        // 1. Hanging OT2 ivy/vine cascades draping down the stone parapet & battered retaining wall
                        float vineNoise = Mathf.PerlinNoise(wx * 0.17f + 13.7f, wz * 0.17f - 8.3f);
                        if (vineNoise > 0.42f && rng.NextDouble() < 0.68)
                        {
                            int strands = vineNoise > 0.64f ? 2 : 1;
                            for (int st = 0; st < strands; st++)
                            {
                                float alongJitter = ((float)rng.NextDouble() - 0.5f) * 1.10f;
                                Vector3 anchor = new Vector3(wallFace.x, crestY - 0.06f, wallFace.z) + contour * alongJitter;
                                float dropSpan = Mathf.Min(crestY - hMin - 0.28f, (0.45f + 0.45f * (float)rng.NextDouble()) * (crestY - hMin));
                                int cards = Mathf.Clamp(Mathf.RoundToInt(dropSpan / 0.34f) + 2, 3, 9);
                                var leafPart = At(anchor).leaf;
                                float swayDir = rng.Next(2) == 0 ? 1f : -1f;
                                for (int ci = 0; ci < cards; ci++)
                                {
                                    float ft = ci / (float)Mathf.Max(1, cards - 1);
                                    float drop = ft * dropSpan;
                                    // Follow 0.10 * height masonry batter outward so leaves never sink behind stone courses
                                    float outOff = 0.11f + drop * 0.105f + (ci == 0 ? -0.03f : 0.02f);
                                    float sway = Mathf.Sin(ft * 2.6f + st) * 0.14f * swayDir;
                                    Vector3 leafPos = anchor + contour * sway + down * outOff - Vector3.up * drop;
                                    float cardSz = Mathf.Lerp(0.58f, 0.30f, ft) * (0.90f + 0.20f * (float)rng.NextDouble());
                                    Vector3 cardNrm = (down + Vector3.up * Mathf.Lerp(0.65f, 0.30f, ft)).normalized;
                                    float shade = Mathf.Lerp(0.90f, 0.62f, ft);
                                    AddLeafCard(leafPart, rng, leafPos, cardSz, cardNrm, shade);
                                }
                                vines++;
                            }
                        }

                        // 2. Clustered base cobbles/pebbles & grass tufts tucked along the foot of the retaining wall
                        if (rng.NextDouble() < 0.72)
                        {
                            int nPeb = 1 + rng.Next(3);
                            for (int pi = 0; pi < nPeb; pi++)
                            {
                                float footOut = (hitMasonry ? 0.10f * dH + 0.16f : 0.22f) + (float)rng.NextDouble() * 0.38f;
                                float footSide = ((float)rng.NextDouble() - 0.5f) * 1.15f;
                                Vector3 fp = new Vector3(wallFace.x, 0f, wallFace.z) + down * footOut + contour * footSide;
                                if (EchoTerraceScene.IsStairChute(fp.x, fp.z)) continue;
                                float fy = EchoTerrain.Height(fp.x, fp.z);
                                if (Mathf.Abs(fy - hMin) > 0.40f) continue;
                                fp.y = fy;

                                float s = 0.08f + (float)rng.NextDouble() * 0.17f;
                                Quaternion rot = Quaternion.Euler(((float)rng.NextDouble() - 0.5f) * 14f, (float)rng.NextDouble() * 360f, ((float)rng.NextDouble() - 0.5f) * 14f);
                                AddLump(At(fp).rock, shapes[rng.Next(3)], fp + Vector3.up * (s * 0.22f), rot, new Vector3(s * 1.38f, s * 0.56f, s * 1.12f), 0.32f);
                                pebbles++;

                                if (pi == 0 && rng.NextDouble() < 0.58)
                                {
                                    AddLeafCard(At(fp).blade, rng, fp + Vector3.up * 0.09f, 0.24f + (float)rng.NextDouble() * 0.14f, Vector3.up, 0.68f + (float)rng.NextDouble() * 0.22f);
                                    tufts++;
                                }
                            }
                        }
                    }
                    if (clock.ElapsedMilliseconds > 8) { yield return null; clock.Restart(); }
                }
            }
            int verts = 0;
            foreach (var kv in cells)
            {
                var c = kv.Value; var origin = new Vector3((kv.Key.x + 0.5f) * Chunk, c.y / Mathf.Max(1, c.n), (kv.Key.y + 0.5f) * Chunk);
                void Show(Part part, string name, Material mat, bool shadows)
                {
                    if (part.t.Count == 0) return;
                    verts += part.v.Count;
                    var go = new GameObject(name); go.transform.SetParent(transform, false); go.transform.position = origin;
                    go.AddComponent<MeshFilter>().sharedMesh = part.Build(name, origin);
                    var r = go.AddComponent<MeshRenderer>(); r.sharedMaterial = mat; r.shadowCastingMode = shadows ? ShadowCastingMode.On : ShadowCastingMode.Off;
                }
                Show(c.rock, "Ledges and pebbles", rockMat, true); Show(c.blade, "Edge grass", bladeMat, true); Show(c.leaf, "Slope leaves", leafMat, true);
                if (clock.ElapsedMilliseconds > 8) { yield return null; clock.Restart(); }
            }
            Debug.Log($"[Dressing] {slabs} ledges, {vines} hanging, {tufts} tufts, {pebbles} pebbles, {cells.Count} chunks, {verts} verts, {total.ElapsedMilliseconds} ms");
            cells.Clear();
        }
    }
}
