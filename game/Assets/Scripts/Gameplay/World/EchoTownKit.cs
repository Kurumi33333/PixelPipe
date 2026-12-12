using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace EchoDemo
{
    /// <summary>Dresses the village buildings and plazas with the hand-modelled town kit (Resources/EchoTown/town_kit.glb):
    /// stone plinths + corner wraps, doorway porch lintels, projecting cloth/timber shop awnings, cottage chimneys,
    /// curated 3-tier lived-in wall vignettes, House_Home yard clutter, 3D plaza/forecourt curbstones, and cart-track wheel ruts.
    /// Runs at 0.85s so EchoTownMaterials upgrades all Kit_* meshes in its initial pass. `-notown` disables it.</summary>
    public static class EchoTownKit
    {
        static readonly string[] HouseNames = { "民居", "小屋", "面包房", "谷仓", "礼拜堂", "农庄", "瞭望塔", "风车", "obs_tower", "旅舍", "公会", "药剂师" };
        static readonly string[] AwningHouses = { "面包房", "药剂师", "旅舍", "公会", "双层", "农庄", "石砌灰泥小屋" };
        static readonly string[] ChimneyHouses = { "小屋", "民居", "药剂师", "农庄" };

        public static void Boot()
        {
            if (EchoValleySceneManifest.IsAnyLoadedValleyBaked() || GameObject.Find("TownKitDressing")) return;
            if (System.Array.IndexOf(System.Environment.GetCommandLineArgs(), "-notown") >= 0) return;
            new GameObject("EchoTownKit").AddComponent<Runner>();
        }

#if UNITY_EDITOR
        public static void BakeInEditor(Transform worldGenRoot)
        {
            var hostGo = new GameObject("EchoTownKit_BakeTemp");
            var runner = hostGo.AddComponent<Runner>();
            runner.BuildImmediate(worldGenRoot);
            Object.DestroyImmediate(hostGo);
        }
#endif

        class Runner : MonoBehaviour
        {
            struct WallSide
            {
                public bool valid, alongX, door;
                public float sign, plane, lo, hi, dLo, dHi, gapLo, gapHi;
                public Vector3 outward, axisW;
            }

            GameObject kit;
            Transform root;
            readonly Dictionary<string, (Mesh m, Material mat)> parts = new Dictionary<string, (Mesh, Material)>();
            Vector3 cornerLocalBisector = new Vector3(1f, 0f, 1f).normalized;
            int plinths, corners, steps, porches, awnings, chimneys, clusters, props, curbs, ruts, houses, unreadable, greens;

            bool InitKitParts()
            {
                if (!EchoTerrain.Active) return false;
                kit = Resources.Load<GameObject>("EchoTown/town_kit");
                if (!kit) { Debug.Log("[TOWN] kit missing"); return false; }
                foreach (var mf in kit.GetComponentsInChildren<MeshFilter>(true))
                {
                    var mr = mf.GetComponent<MeshRenderer>();
                    if (!mr || !mf.sharedMesh) continue;
                    parts[mf.transform.name] = (mf.sharedMesh, mr.sharedMaterial);
                }
                if (!parts.ContainsKey("plinth_stone_1m")) return false;

                var baseKitMat = parts["plinth_stone_1m"].mat;
                var stone = new Material(baseKitMat) { name = "town_stone_dark" };
                if (stone.HasProperty("baseColorFactor")) stone.SetColor("baseColorFactor", new Color(0.58f, 0.55f, 0.52f, 1f));
                if (stone.HasProperty("_BaseColor")) stone.SetColor("_BaseColor", new Color(0.58f, 0.55f, 0.52f, 1f));

                var brick = new Material(baseKitMat) { name = "town_brick_warm" };
                if (brick.HasProperty("baseColorFactor")) brick.SetColor("baseColorFactor", new Color(0.68f, 0.44f, 0.36f, 1f));
                if (brick.HasProperty("_BaseColor")) brick.SetColor("_BaseColor", new Color(0.68f, 0.44f, 0.36f, 1f));

                foreach (var key in new List<string>(parts.Keys))
                {
                    if (key.StartsWith("plinth_") || key == "doorstep_stone" || key == "curbstone_1m" || key == "porch_steps_3" || key.StartsWith("chimney_stone"))
                        parts[key] = (parts[key].m, stone);
                }

                if (!parts.ContainsKey("chimney_stone"))
                {
                    if (parts.TryGetValue("chimney_stone_tall", out var cst)) parts["chimney_stone"] = (cst.m, stone);
                    else if (parts.TryGetValue("chimney_stone_medium", out var csm)) parts["chimney_stone"] = (csm.m, stone);
                }
                if (!parts.ContainsKey("chimney_brick"))
                {
                    if (parts.TryGetValue("chimney_stone_medium", out var cbm)) parts["chimney_brick"] = (cbm.m, brick);
                    else if (parts.TryGetValue("chimney_stone_short", out var cbs)) parts["chimney_brick"] = (cbs.m, brick);
                }

                var woodRefMat = parts.TryGetValue("porch_lintel_2m", out var plm) ? plm.mat : baseKitMat;
                bool vFlip = plm.m && plm.m.uv != null && plm.m.uv.Length > 0 && plm.m.uv[0].y > 0.5f;
                if (!parts.ContainsKey("awning_cloth_2m"))
                    parts["awning_cloth_2m"] = (BuildAwningMesh("awning_cloth_2m", true, vFlip), woodRefMat);
                if (!parts.ContainsKey("awning_wood_2m"))
                    parts["awning_wood_2m"] = (BuildAwningMesh("awning_wood_2m", false, vFlip), woodRefMat);

                if (parts.TryGetValue("plinth_stone_corner", out var cPart) && cPart.m && cPart.m.isReadable)
                {
                    Vector3 sum = Vector3.zero;
                    var cvs = cPart.m.vertices;
                    for (int i = 0; i < cvs.Length; i++) sum += cvs[i];
                    var hz = new Vector3(sum.x, 0f, sum.z);
                    if (hz.sqrMagnitude > 1e-4f) cornerLocalBisector = hz.normalized;
                }
                return true;
            }

            public void BuildImmediate(Transform mountParent)
            {
                if (!InitKitParts()) return;
                root = new GameObject("TownKitDressing").transform;
                if (mountParent) root.SetParent(mountParent, false);
                var rnd = new System.Random(7);
                var allTr = FindObjectsByType<Transform>(FindObjectsSortMode.None);
                var houseList = new List<Transform>();
                foreach (var tr in allTr)
                {
                    if (!tr || !IsHouse(tr)) continue;
                    bool nested = false;
                    for (var up = tr.parent; up && !nested; up = up.parent)
                        nested = IsHouse(up) && up.GetComponentInChildren<MeshFilter>() && Wide(up);
                    if (nested) continue;
                    Dress(tr, rnd);
                    if (tr.GetComponentInChildren<MeshFilter>() && Wide(tr)) houseList.Add(tr);
                    houses++;
                }
                DressHomeYard(rnd);
                ExtrasImmediate(rnd, houseList);
                Debug.Log($"[TOWN] {houses} houses: {plinths} plinths, {corners} corners, {steps} steps, {porches} porch lintels, {awnings} awnings, {chimneys} chimneys, {clusters} lived-in clusters ({props} props), {curbs} curbstones, {ruts} wheel ruts/gravel; {unreadable} unreadable");
            }

            IEnumerator Start()
            {
                yield return new WaitForSecondsRealtime(0.85f);
                if (!InitKitParts()) { Destroy(gameObject); yield break; }

                root = new GameObject("TownKitDressing").transform;
                var rnd = new System.Random(7);
                var allTr = FindObjectsByType<Transform>(FindObjectsSortMode.None);
                var houseList = new List<Transform>();
                foreach (var tr in allTr)
                {
                    if (!tr || !IsHouse(tr)) continue;
                    bool nested = false;
                    for (var up = tr.parent; up && !nested; up = up.parent)
                        nested = IsHouse(up) && up.GetComponentInChildren<MeshFilter>() && Wide(up);
                    if (nested) continue;
                    Dress(tr, rnd);
                    if (tr.GetComponentInChildren<MeshFilter>() && Wide(tr)) houseList.Add(tr);
                    houses++;
                    if (houses % 5 == 0) yield return null;
                }

                DressHomeYard(rnd);
                yield return Extras(rnd, houseList);

                Debug.Log($"[TOWN] {houses} houses: {plinths} plinths, {corners} corners, {steps} steps, {porches} porch lintels, {awnings} awnings, {chimneys} chimneys, {clusters} lived-in clusters ({props} props), {curbs} curbstones, {ruts} wheel ruts/gravel; {unreadable} unreadable");
            }

            /// <summary>Builds a crisp, readable 2m projecting shop/cottage awning mesh mapped to town_handpainted_atlas.</summary>
            static Mesh BuildAwningMesh(string name, bool cloth, bool vFlip)
            {
                var v = new List<Vector3>();
                var n = new List<Vector3>();
                var uv = new List<Vector2>();
                var t = new List<int>();

                Vector2 CellRect(int col, int row, float u01, float v01)
                {
                    float cu = (col + Mathf.Lerp(0.08f, 0.92f, u01)) * 0.25f;
                    float cv = (row + Mathf.Lerp(0.08f, 0.92f, v01)) * 0.25f;
                    return new Vector2(cu, vFlip ? 1f - cv : cv);
                }

                void Quad(Vector3 p0, Vector3 p1, Vector3 p2, Vector3 p3, int col, int row)
                {
                    int i = v.Count;
                    Vector3 fn = Vector3.Cross(p1 - p0, p2 - p0).normalized;
                    if (fn.sqrMagnitude < 1e-6f) fn = Vector3.up;
                    v.Add(p0); v.Add(p1); v.Add(p2); v.Add(p3);
                    n.Add(fn); n.Add(fn); n.Add(fn); n.Add(fn);
                    uv.Add(CellRect(col, row, 0f, 0f));
                    uv.Add(CellRect(col, row, 0f, 1f));
                    uv.Add(CellRect(col, row, 1f, 1f));
                    uv.Add(CellRect(col, row, 1f, 0f));
                    t.Add(i); t.Add(i + 1); t.Add(i + 2);
                    t.Add(i); t.Add(i + 2); t.Add(i + 3);
                }

                void BoxM(Vector3 c, Vector3 r, Vector3 u, Vector3 f, Vector3 s, int col, int row)
                {
                    Vector3 hx = r * (s.x * 0.5f), hy = u * (s.y * 0.5f), hz = f * (s.z * 0.5f);
                    void Face(Vector3 nn, Vector3 ax, Vector3 ay)
                    {
                        Vector3 o = c + nn;
                        Vector3 p0 = o - ax - ay, p1 = o - ax + ay, p2 = o + ax + ay, p3 = o + ax - ay;
                        if (Vector3.Dot(Vector3.Cross(p1 - p0, p3 - p0), nn) < 0f) Quad(p0, p3, p2, p1, col, row);
                        else Quad(p0, p1, p2, p3, col, row);
                    }
                    Face(hz, -hx, hy); Face(-hz, hx, hy);
                    Face(hx, hz, hy); Face(-hx, -hz, hy);
                    Face(hy, hx, hz); Face(-hy, -hx, hz);
                }

                // Origin at wall face base-center; +Z projects outward ~0.64m, X spans [-1.02..+1.02]
                const float halfW = 1.02f, proj = 0.64f, yBack = 0.34f, yFront = 0.04f;
                // Rear timber wall ledger beam
                BoxM(new Vector3(0f, yBack - 0.02f, 0.04f), Vector3.right, Vector3.up, Vector3.forward, new Vector3(halfW * 2f + 0.08f, 0.11f, 0.08f), 1, 0);
                // Front timber drip bar
                BoxM(new Vector3(0f, yFront, proj - 0.03f), Vector3.right, Vector3.up, Vector3.forward, new Vector3(halfW * 2f + 0.04f, 0.065f, 0.065f), 1, 0);

                // Left & right timber/iron wall brackets
                foreach (float sx in new[] { -1f, 1f })
                {
                    float bx = sx * (halfW - 0.12f);
                    BoxM(new Vector3(bx, yBack * 0.42f - 0.06f, 0.035f), Vector3.right, Vector3.up, Vector3.forward, new Vector3(0.075f, 0.44f, 0.07f), 1, 0);
                    Vector3 b0 = new Vector3(bx, -0.06f, 0.05f), b1 = new Vector3(bx, yFront + 0.01f, proj - 0.08f);
                    Vector3 bd = (b1 - b0).normalized;
                    Vector3 bu = Vector3.Cross(bd, Vector3.right).normalized;
                    BoxM((b0 + b1) * 0.5f, Vector3.right, bu, bd, new Vector3(0.065f, 0.065f, (b1 - b0).magnitude), cloth ? 1 : 0, cloth ? 1 : 0);
                }

                if (cloth)
                {
                    // 7 alternating warm terracotta & cream-linen canvas stripes + scalloped front valance flaps
                    const int stripes = 7;
                    float sw = (halfW * 2f) / stripes;
                    for (int i = 0; i < stripes; i++)
                    {
                        float x0 = -halfW + i * sw, x1 = x0 + sw;
                        int col = (i % 2 == 0) ? 0 : 2;
                        int row = (i % 2 == 0) ? 2 : 1;
                        Vector3 bL = new Vector3(x0, yBack + 0.03f, 0.03f), bR = new Vector3(x1, yBack + 0.03f, 0.03f);
                        Vector3 mL = new Vector3(x0, (yBack + yFront) * 0.5f - 0.025f, proj * 0.52f), mR = new Vector3(x1, (yBack + yFront) * 0.5f - 0.025f, proj * 0.52f);
                        Vector3 fL = new Vector3(x0, yFront + 0.025f, proj), fR = new Vector3(x1, yFront + 0.025f, proj);
                        // Top & underside of cambered cloth slope
                        Quad(bL, mL, mR, bR, col, row);
                        Quad(mL, fL, fR, mR, col, row);
                        Quad(bR, mR, mL, bL, col, row);
                        Quad(mR, fR, fL, mL, col, row);
                        // Front hanging valance tab
                        float drop = (i % 2 == 0) ? 0.13f : 0.105f;
                        Vector3 vL = new Vector3(x0 + 0.01f, yFront + 0.02f - drop, proj), vR = new Vector3(x1 - 0.01f, yFront + 0.02f - drop, proj);
                        Quad(fL, vL, vR, fR, col, row);
                        Quad(fR, vR, vL, fL, col, row);
                    }
                }
                else
                {
                    // Sloped overlapping weathered timber planks + side rafters
                    Vector3 slopeDir = new Vector3(0f, yFront - yBack, proj - 0.04f).normalized;
                    Vector3 slopeUp = Vector3.Cross(slopeDir, Vector3.right).normalized;
                    for (int k = 0; k < 4; k++)
                    {
                        float t01 = (k + 0.5f) / 4f;
                        float zc = Mathf.Lerp(0.06f, proj - 0.02f, t01);
                        float yc = Mathf.Lerp(yBack + 0.03f, yFront + 0.04f, t01) + (3 - k) * 0.008f;
                        BoxM(new Vector3(0f, yc, zc), Vector3.right, slopeUp, slopeDir, new Vector3(halfW * 2f + 0.08f, 0.038f, (proj / 4f) + 0.04f), (k % 2 == 0) ? 0 : 3, (k % 2 == 0) ? 0 : 2);
                    }
                    foreach (float sx in new[] { -1f, 0f, 1f })
                    {
                        Vector3 rc = new Vector3(sx * (halfW - 0.12f), (yBack + yFront) * 0.5f, proj * 0.5f);
                        BoxM(rc, Vector3.right, slopeUp, slopeDir, new Vector3(0.07f, 0.07f, proj - 0.04f), 1, 0);
                    }
                }

                var mesh = new Mesh { name = name };
                mesh.SetVertices(v);
                mesh.SetNormals(n);
                mesh.SetUVs(0, uv);
                mesh.SetTriangles(t, 0);
                mesh.RecalculateBounds();
                return mesh;
            }

            void ExtrasImmediate(System.Random rnd, List<Transform> houseList)
            {
                var centre = Vector2.zero;
                foreach (var tr in FindObjectsByType<Transform>(FindObjectsSortMode.None))
                    if (tr && (tr.name == "Plaza" || tr.name.Contains("广场"))) { centre = new Vector2(tr.position.x, tr.position.z); break; }

                int board = 0, well = 0, line = 0;
                Vector3 p;
                if (FreeSpot(rnd, centre, 14.2f, 18.5f, 1.4f, 0.35f, out p))
                {
                    var d = new Vector3(centre.x - p.x, 0f, centre.y - p.z).normalized;
                    if (Make("noticeboard", p, Quaternion.LookRotation(d, Vector3.up), Vector3.one * 1.1f) != null) board++;
                }
                bool hasAuthoredWell = GameObject.Find("11_石砌茅草水井") != null;
                if (!hasAuthoredWell && FreeSpot(rnd, centre, 18f, 30f, 2.0f, 0.4f, out p))
                {
                    if (Make("well", p, Quaternion.Euler(0f, (float)rnd.NextDouble() * 360f, 0f), Vector3.one * 1.1f) != null) well++;
                }
                for (int i = 0, n = 0; i < houseList.Count && n < 2; i++)
                {
                    var h = houseList[rnd.Next(houseList.Count)];
                    var hc = new Vector2(h.position.x, h.position.z);
                    if (FreeSpot(rnd, hc, 5f, 8f, 1.8f, 0.35f, out p))
                    {
                        if (Make("clothesline", p, Quaternion.Euler(0f, h.eulerAngles.y + (rnd.Next(2) == 0 ? 0f : 90f), 0f), Vector3.one) != null) { line++; n++; }
                    }
                }
                LayPlazaAndChapelCurbstones(centre, rnd);
                LayCartTrackWheelRuts(rnd);
                Debug.Log($"[TOWN] extras: {board} noticeboard, {well} well, {line} clotheslines, {curbs} curbstones, {ruts} cart-track ruts/gravel");
            }

            /// <summary>Free-standing village dressing: noticeboard, well, clotheslines, 3D stone curbstones along Central Plaza & Chapel Forecourt,
            /// and subtle gravel patches + wheel-rut decals along flat dirt cart-tracks (no noisy open-meadow shrub scatter).</summary>
            IEnumerator Extras(System.Random rnd, List<Transform> houseList)
            {
                yield return null;
                ExtrasImmediate(rnd, houseList);
            }

            void LayPlazaAndChapelCurbstones(Vector2 centre, System.Random rnd)
            {
                // 1. Central Fountain Plaza circular cobble border (radius ~ 13.2m), leaving 4 wide >=5.5m road openings at N, S, W, SE
                const float plazaR = 13.2f;
                int segs = Mathf.RoundToInt(2f * Mathf.PI * plazaR / 1.02f);
                // Opening centers in degrees (atan2(z, x)): N stair throat (~104 deg), S road (~-80 deg), W ramp (~-166 deg), SE bridge road (~-14 deg)
                float[] openDeg = { 104f, -80f, -166f, -14f };
                float[] halfSpanDeg = { 19f, 13.5f, 13.5f, 13.5f }; // >= 5.8m wide road throats!

                for (int i = 0; i < segs; i++)
                {
                    float ang = (i + 0.5f) / segs * Mathf.PI * 2f;
                    float deg = ang * Mathf.Rad2Deg;
                    bool inOpening = false;
                    for (int k = 0; k < openDeg.Length; k++)
                    {
                        if (Mathf.Abs(Mathf.DeltaAngle(deg, openDeg[k])) < halfSpanDeg[k]) { inOpening = true; break; }
                    }
                    if (inOpening) continue;

                    float jitterR = plazaR + ((float)rnd.NextDouble() - 0.5f) * 0.08f;
                    float cx = centre.x + Mathf.Cos(ang) * jitterR;
                    float cz = centre.y + Mathf.Sin(ang) * jitterR;
                    Vector3 outward = new Vector3(Mathf.Cos(ang), 0f, Mathf.Sin(ang));
                    PlaceCurbstone(cx, cz, outward, rnd);
                }

                // 2. Grand Chapel Stairs (S1) lower approach curb flanks (guiding from North Plaza throat into S1 bottom step)
                for (float z = 13.6f; z <= 16.9f; z += 1.02f)
                {
                    PlaceCurbstone(-9.65f, z, Vector3.left, rnd);
                    PlaceCurbstone(-1.15f, z, Vector3.right, rnd);
                }

                // 3. Chapel Forecourt cobble border (skipping S1 top landing [-9.8..-1.0] on South and West well-path [33.5..38.5])
                for (float x = -0.6f; x <= 7.2f; x += 1.02f)
                    PlaceCurbstone(x, 26.6f, Vector3.back, rnd);
                for (float z = 27.6f; z <= 46.4f; z += 1.02f)
                {
                    if (z < 33.2f || z > 38.8f)
                        PlaceCurbstone(-9.15f, z, Vector3.left, rnd);
                    if (z <= 45.4f)
                        PlaceCurbstone(7.35f, z, Vector3.right, rnd);
                }
            }

            void PlaceCurbstone(float x, float z, Vector3 outward, System.Random rnd)
            {
                float y = EchoTerrain.Height(x, z);
                if (y < EchoTerrain.WaterY + 0.2f) return;
                Vector3 along = Vector3.Cross(Vector3.up, outward).normalized;
                float yA = EchoTerrain.Height(x + along.x * 0.45f, z + along.z * 0.45f);
                float yB = EchoTerrain.Height(x - along.x * 0.45f, z - along.z * 0.45f);
                if (Mathf.Abs(yA - yB) > 0.18f || Mathf.Abs(EchoTerrain.Height(x + outward.x * 0.35f, z + outward.z * 0.35f) - y) > 0.22f) return;
                if (Physics.CheckSphere(new Vector3(x, y + 0.45f, z), 0.32f, ~(1 << EchoTerrain.WalkLayer), QueryTriggerInteraction.Ignore)) return;

                float yawJitter = ((float)rnd.NextDouble() - 0.5f) * 3.5f;
                float sy = Mathf.Lerp(0.52f, 0.62f, (float)rnd.NextDouble()); // 0.28m * 0.57 = 0.16m total -> -0.04m sunk, ~0.12m proud!
                var go = Make("curbstone_1m", new Vector3(x, Mathf.Min(y, Mathf.Min(yA, yB)) - 0.04f, z),
                    Quaternion.LookRotation(outward, Vector3.up) * Quaternion.Euler(0f, yawJitter, 0f),
                    new Vector3(1.03f, sy, 1.02f));
                if (go != null)
                {
                    var mr = go.GetComponent<MeshRenderer>();
                    if (mr) mr.shadowCastingMode = ShadowCastingMode.On;
                    curbs++;
                }
            }

            void LayCartTrackWheelRuts(System.Random rnd)
            {
                void TryRut(float x, float z, Vector3 tangent, bool withGravel)
                {
                    if (EchoTerraceScene.ShouldClearGrass(x, z) || x * x + z * z < 14.5f * 14.5f) return;
                    float y = EchoTerrain.Height(x, z);
                    if (y < EchoTerrain.WaterY + 0.3f) return;
                    // Strict flatness check (< 0.08m across 1.2m) so flat decals never hover over slopes
                    float yF = EchoTerrain.Height(x + tangent.x * 1.15f, z + tangent.z * 1.15f);
                    float yB = EchoTerrain.Height(x - tangent.x * 1.15f, z - tangent.z * 1.15f);
                    Vector3 side = Vector3.Cross(Vector3.up, tangent).normalized;
                    float yL = EchoTerrain.Height(x - side.x * 0.6f, z - side.z * 0.6f);
                    float yR = EchoTerrain.Height(x + side.x * 0.6f, z + side.z * 0.6f);
                    float maxDiff = Mathf.Max(Mathf.Max(Mathf.Abs(yF - y), Mathf.Abs(yB - y)), Mathf.Max(Mathf.Abs(yL - y), Mathf.Abs(yR - y)));
                    if (maxDiff >= 0.08f) return;
                    if (Physics.CheckSphere(new Vector3(x, y + 0.55f, z), 0.75f, ~(1 << EchoTerrain.WalkLayer), QueryTriggerInteraction.Ignore)) return;

                    Vector3 upN = new Vector3(yL - yR, 1.2f, yB - yF).normalized;
                    Vector3 fwd = Vector3.ProjectOnPlane(tangent, upN).normalized;
                    if (fwd.sqrMagnitude < 0.01f) fwd = tangent;

                    var rut = Make("wheel_rut_decal", new Vector3(x, y + 0.022f, z), Quaternion.LookRotation(fwd, upN), new Vector3(1.05f, 1f, 1.12f));
                    if (rut != null)
                    {
                        var mr = rut.GetComponent<MeshRenderer>();
                        if (mr) { mr.shadowCastingMode = ShadowCastingMode.Off; mr.receiveShadows = true; }
                        ruts++;
                    }
                    if (withGravel)
                    {
                        Vector3 gp = new Vector3(x + side.x * (((float)rnd.NextDouble() - 0.5f) * 1.1f), y - 0.015f, z + side.z * (((float)rnd.NextDouble() - 0.5f) * 1.1f));
                        var gr = Make("gravel_patch", gp, Quaternion.Euler(0f, (float)rnd.NextDouble() * 360f, 0f), Vector3.one * Mathf.Lerp(1.15f, 1.55f, (float)rnd.NextDouble()));
                        if (gr != null) ruts++;
                    }
                }

                // 1. West Village Road: z = -4.9 + sin(x * 0.10)
                for (float x = -48f; x <= -21f; x += 5.2f)
                {
                    float z = -4.9f + Mathf.Sin(x * 0.10f);
                    Vector3 tan = new Vector3(1f, 0f, 0.10f * Mathf.Cos(x * 0.10f)).normalized;
                    TryRut(x, z, tan, rnd.NextDouble() < 0.55);
                }
                // 2. West Terrace North-South Lane: x = -20.3 + 1.6 * sin(z * 0.09)
                for (float z = -30f; z <= 22f; z += 5.6f)
                {
                    float x = -20.3f + 1.6f * Mathf.Sin(z * 0.09f);
                    Vector3 tan = new Vector3(1.6f * 0.09f * Mathf.Cos(z * 0.09f), 0f, 1f).normalized;
                    TryRut(x, z, tan, rnd.NextDouble() < 0.50);
                }
                // 3. Windmill Cart Track: x = -56.0 + 3.0 * cos(z * 0.09)
                for (float z = -56f; z <= -18f; z += 5.8f)
                {
                    float x = -56.0f + 3.0f * Mathf.Cos(z * 0.09f);
                    Vector3 tan = new Vector3(-3.0f * 0.09f * Mathf.Sin(z * 0.09f), 0f, 1f).normalized;
                    TryRut(x, z, tan, rnd.NextDouble() < 0.55);
                }
                // 4. South Plaza Approach Road
                for (float z = -42f; z <= -18f; z += 5.5f)
                {
                    float x = 3.2f - (z + 18f) * 0.10f;
                    TryRut(x, z, new Vector3(-0.10f, 0f, 1f).normalized, rnd.NextDouble() < 0.50);
                }
            }

            bool FreeSpot(System.Random rnd, Vector2 c, float r0, float r1, float clear, float slope, out Vector3 p)
            {
                for (int i = 0; i < 60; i++)
                {
                    float r = Mathf.Lerp(r0, r1, (float)rnd.NextDouble()), a = (float)rnd.NextDouble() * 6.2832f;
                    if (FreeSpotAt(new Vector2(c.x + Mathf.Cos(a) * r, c.y + Mathf.Sin(a) * r), clear, slope, out p)) return true;
                }
                p = default;
                return false;
            }

            static bool FreeSpotAt(Vector2 c, float clear, float slope, out Vector3 p)
            {
                float y = EchoTerrain.Height(c.x, c.y);
                p = new Vector3(c.x, y, c.y);
                if (y < EchoTerrain.WaterY + 0.2f) return false;
                if (EchoTerraceScene.ShouldClearGrass(c.x, c.y)) return false;
                if (Mathf.Abs(EchoTerrain.Height(c.x + clear, c.y) - y) > slope || Mathf.Abs(EchoTerrain.Height(c.x, c.y + clear) - y) > slope) return false;
                return !Physics.CheckSphere(new Vector3(c.x, y + clear + 0.3f, c.y), clear, ~(1 << EchoTerrain.WalkLayer), QueryTriggerInteraction.Ignore);
            }

            static bool IsHouse(Transform t)
            {
                string n = t.name;
                if (n.StartsWith("Village") || n.Contains("群") || n.StartsWith("Kit_") || n.StartsWith("Skirt_") || n.StartsWith("ContactShadow")) return false;
                foreach (var h in HouseNames) if (n.Contains(h)) return true;
                return false;
            }

            static bool ContainsAny(string n, string[] keys)
            {
                foreach (var k in keys) if (n.Contains(k)) return true;
                return false;
            }

            static bool Wide(Transform t)
            {
                var r = t.GetComponentsInChildren<MeshRenderer>();
                if (r.Length == 0) return false;
                var b = r[0].bounds;
                foreach (var x in r) b.Encapsulate(x.bounds);
                return Mathf.Max(b.size.x, b.size.z) < 30f;
            }

            void Dress(Transform tr, System.Random rnd)
            {
                var pts = new List<Vector3>();
                float s = tr.lossyScale.x;
                if (s < 0.01f) return;
                foreach (var mf in tr.GetComponentsInChildren<MeshFilter>())
                {
                    if (mf.name.StartsWith("Kit_") || mf.name == "House details" || mf.name == "Window boxes") continue;
                    var m = mf.sharedMesh;
                    if (!m) continue;
                    if (!m.isReadable) { unreadable++; continue; }
                    var vs = m.vertices;
                    var l2w = mf.transform.localToWorldMatrix;
                    foreach (var v in vs) pts.Add(tr.InverseTransformPoint(l2w.MultiplyPoint3x4(v)) * s);
                }
                if (pts.Count < 50) return;

                float floor = float.MaxValue, roofMax = float.MinValue;
                foreach (var p in pts) { floor = Mathf.Min(floor, p.y); roofMax = Mathf.Max(roofMax, p.y); }
                float roofH = roofMax - floor;
                float x0 = 1e9f, x1 = -1e9f, z0 = 1e9f, z1 = -1e9f;
                foreach (var p in pts)
                {
                    if (p.y - floor < 1.2f)
                    {
                        x0 = Mathf.Min(x0, p.x); x1 = Mathf.Max(x1, p.x);
                        z0 = Mathf.Min(z0, p.z); z1 = Mathf.Max(z1, p.z);
                    }
                }

                string hName = tr.name;
                bool wantAwning = ContainsAny(hName, AwningHouses);
                bool preferClothAwning = hName.Contains("面包房") || hName.Contains("药剂师") || hName.Contains("旅舍") || hName.Contains("石砌灰泥小屋");
                bool wantChimney = roofH > 3.2f && roofH < 9.5f && ContainsAny(hName, ChimneyHouses) && !hName.Contains("石砌灰泥小屋") && !hName.Contains("面包房");

                var sides = new WallSide[4];
                int awningsOnHouse = 0;

                // 1. Detect all 4 wall planes, lay straight plinths, doorway steps, porch lintels & projecting shop awnings
                for (int side = 0; side < 4; side++)
                {
                    bool alongX = side < 2;
                    float sign = (side % 2 == 0) ? -1f : 1f;
                    float ext = alongX ? (sign < 0 ? z0 : z1) : (sign < 0 ? x0 : x1);
                    var bins = new Dictionary<int, int>();
                    var band = new List<Vector3>();
                    foreach (var p in pts)
                    {
                        float h = p.y - floor;
                        if (h < 0.3f || h > 2.0f) continue;
                        float c = alongX ? p.z : p.x;
                        if (Mathf.Abs(c - ext) > 1.0f) continue;
                        band.Add(p);
                        int k = Mathf.RoundToInt(c / 0.05f);
                        bins[k] = bins.TryGetValue(k, out int n) ? n + 1 : 1;
                    }
                    if (band.Count < 30) continue;
                    int best = 0, bc = 0;
                    foreach (var kv in bins) if (kv.Value > bc) { bc = kv.Value; best = kv.Key; }
                    float plane = best * 0.05f;
                    float lo = 1e9f, hi = -1e9f, dLo = 1e9f, dHi = -1e9f;
                    int prot = 0;
                    foreach (var p in band)
                    {
                        float c = alongX ? p.z : p.x, a = alongX ? p.x : p.z;
                        if (Mathf.Abs(c - plane) < 0.12f) { lo = Mathf.Min(lo, a); hi = Mathf.Max(hi, a); }
                        else if ((c - plane) * sign > 0.12f) { prot++; dLo = Mathf.Min(dLo, a); dHi = Mathf.Max(dHi, a); }
                    }
                    if (hi - lo < 1.5f) continue;

                    bool door = prot > 12 && dHi - dLo < 3.6f && dHi - dLo > 0.4f;
                    float gapLo = door ? dLo - 0.35f : 0f, gapHi = door ? dHi + 0.35f : 0f;
                    Vector3 outward = tr.TransformDirection(alongX ? new Vector3(0, 0, sign) : new Vector3(sign, 0, 0)).normalized;
                    Vector3 axisW = tr.TransformDirection(alongX ? Vector3.right : Vector3.forward).normalized;

                    sides[side] = new WallSide
                    {
                        valid = true, alongX = alongX, sign = sign, plane = plane,
                        lo = lo, hi = hi, door = door, dLo = dLo, dHi = dHi,
                        gapLo = gapLo, gapHi = gapHi, outward = outward, axisW = axisW
                    };

                    Vector3 PosH(float a, float off, float hAboveFloor)
                    {
                        var lp = alongX ? new Vector3(a, 0f, plane + sign * off) : new Vector3(plane + sign * off, 0f, a);
                        lp = new Vector3(lp.x, floor + hAboveFloor, lp.z) / s;
                        return tr.TransformPoint(lp);
                    }

                    // Inset straight plinth runs slightly from ends so plinth_stone_corner wraps the 4 corners cleanly
                    float runLo = lo + 0.25f, runHi = hi - 0.25f;
                    if (runHi > runLo + 0.2f)
                    {
                        Run(runLo, door ? Mathf.Max(runLo, gapLo) : runHi, door ? 1 : 0, (a, len) => Plinth(PosH(a, -0.04f, 0f), outward, len));
                        if (door && runHi > gapHi + 0.1f)
                            Run(gapHi, runHi, 1, (a, len) => Plinth(PosH(a, -0.04f, 0f), outward, len));
                    }

                    if (door)
                    {
                        float dMid = (dLo + dHi) * 0.5f;
                        Step(PosH(dMid, 0.75f, 0f), outward);
                        Ground("gravel_patch", PosH(dMid, 1.85f, 0f), rnd, 1.25f, 1.70f, false);

                        // Porch lintel mounted over doorway (~floor + 2.35m)
                        var lintelGo = Make("porch_lintel_2m", PosH(dMid, 0.06f, 2.28f), Quaternion.LookRotation(outward, Vector3.up), new Vector3(Mathf.Clamp((dHi - dLo + 0.45f) / 2.0f, 0.85f, 1.35f), 0.92f, 1.05f));
                        if (lintelGo != null)
                        {
                            lintelGo.GetComponent<MeshRenderer>().shadowCastingMode = ShadowCastingMode.On;
                            porches++;
                        }

                        // Projecting cloth or wood shop awning casting deep porch shadows
                        if (wantAwning)
                        {
                            string awnPart = (preferClothAwning || rnd.NextDouble() < 0.55) ? "awning_cloth_2m" : "awning_wood_2m";
                            var awnGo = Make(awnPart, PosH(dMid, 0.05f, 2.46f), Quaternion.LookRotation(outward, Vector3.up), new Vector3(Mathf.Clamp((dHi - dLo + 0.55f) / 2.0f, 0.95f, 1.32f), 1.0f, 1.0f));
                            if (awnGo != null)
                            {
                                awnGo.GetComponent<MeshRenderer>().shadowCastingMode = ShadowCastingMode.On;
                                awnings++;
                                awningsOnHouse++;
                            }
                        }
                    }
                    else if (wantAwning && awningsOnHouse == 0 && side == 1 && hi - lo >= 3.4f)
                    {
                        // Secondary ground-floor window awning if door was not on this street-facing wall
                        string awnPart = preferClothAwning ? "awning_cloth_2m" : "awning_wood_2m";
                        var awnGo = Make(awnPart, PosH((lo + hi) * 0.5f, 0.05f, 2.42f), Quaternion.LookRotation(outward, Vector3.up), Vector3.one);
                        if (awnGo != null)
                        {
                            awnGo.GetComponent<MeshRenderer>().shadowCastingMode = ShadowCastingMode.On;
                            awnings++;
                            awningsOnHouse++;
                        }
                    }
                }

                // 2. Plinth Stone Corners at the 4 corners of the house wall footprint
                float zNeg = sides[0].valid ? sides[0].plane : z0;
                float zPos = sides[1].valid ? sides[1].plane : z1;
                float xNeg = sides[2].valid ? sides[2].plane : x0;
                float xPos = sides[3].valid ? sides[3].plane : x1;
                if (xPos - xNeg > 1.6f && zPos - zNeg > 1.6f)
                {
                    (float cx, float cz, float sxSign, float szSign)[] cSpecs =
                    {
                        (xNeg, zNeg, -1f, -1f),
                        (xPos, zNeg,  1f, -1f),
                        (xNeg, zPos, -1f,  1f),
                        (xPos, zPos,  1f,  1f),
                    };
                    foreach (var cs in cSpecs)
                    {
                        // Skip corner if a doorway sits right on the corner
                        bool hitDoor = false;
                        for (int si = 0; si < 4; si++)
                        {
                            if (!sides[si].valid || !sides[si].door) continue;
                            float ca = sides[si].alongX ? cs.cx : cs.cz;
                            if (ca > sides[si].gapLo - 0.35f && ca < sides[si].gapHi + 0.35f &&
                                ((sides[si].alongX && Mathf.Sign(cs.szSign) == Mathf.Sign(sides[si].sign)) ||
                                 (!sides[si].alongX && Mathf.Sign(cs.sxSign) == Mathf.Sign(sides[si].sign))))
                            { hitDoor = true; break; }
                        }
                        if (hitDoor) continue;

                        Vector3 wp = tr.TransformPoint(new Vector3(cs.cx - cs.sxSign * 0.14f, floor, cs.cz - cs.szSign * 0.14f) / s);
                        Vector3 worldBis = tr.TransformDirection(new Vector3(cs.sxSign, 0f, cs.szSign)).normalized;
                        PlacePlinthCorner(wp, worldBis);
                    }
                }

                // 3. Cottage / Village Brick or Stone Chimney nestled into side gable / roof shoulder (ShadowCastingMode.On)
                if (wantChimney && xPos - xNeg > 2.2f && zPos - zNeg > 2.2f)
                {
                    bool spanXLonger = (xPos - xNeg) >= (zPos - zNeg);
                    int gableSide = spanXLonger ? (sides[2].door ? 3 : 2) : (sides[0].door ? 1 : 0);
                    if (sides[gableSide].valid && !sides[gableSide].door)
                    {
                        var gs = sides[gableSide];
                        float offAlong = (gs.lo + gs.hi) * 0.5f + ((float)rnd.NextDouble() - 0.5f) * Mathf.Min(0.8f, (gs.hi - gs.lo) * 0.2f);
                        // Inset 0.72m into roof/gable shoulder so chimney sits deeply embedded inside roof slope with zero gable overhang
                        Vector3 localChim = gs.alongX
                            ? new Vector3(offAlong, floor + roofH * 0.44f, gs.plane - gs.sign * 0.72f)
                            : new Vector3(gs.plane - gs.sign * 0.72f, floor + roofH * 0.44f, offAlong);
                        Vector3 worldChim = tr.TransformPoint(localChim / s);
                        string chimPart = (hName.Contains("药剂师") || hName.Contains("农庄") || rnd.NextDouble() < 0.45) ? "chimney_brick" : "chimney_stone";
                        float chimSy = Mathf.Clamp((roofH * 0.56f) / 2.2f, 0.95f, 1.32f);
                        var chGo = Make(chimPart, worldChim, Quaternion.LookRotation(gs.outward, Vector3.up), new Vector3(1.02f, chimSy, 1.02f));
                        if (chGo != null)
                        {
                            chGo.GetComponent<MeshRenderer>().shadowCastingMode = ShadowCastingMode.On;
                            chimneys++;
                        }
                    }
                }

                // 4. Curated 3-Tier Lived-In Micro-Vignettes (2-3 clusters per house, strictly 0.45m-1.35m from walls, clear of doors & stairs)
                PlaceHouseMicroClusters(tr, s, floor, sides, hName, rnd);
            }

            void PlacePlinthCorner(Vector3 wp, Vector3 worldBisector)
            {
                float loG = float.MaxValue, hiG = float.MinValue;
                for (int dx = -1; dx <= 1; dx += 2)
                    for (int dz = -1; dz <= 1; dz += 2)
                    {
                        float g = EchoTerrain.Height(wp.x + dx * 0.35f, wp.z + dz * 0.35f);
                        loG = Mathf.Min(loG, g); hiG = Mathf.Max(hiG, g);
                    }
                float baseY = loG - 0.10f, topY = hiG + 0.25f;
                float sy = Mathf.Clamp((topY - baseY) / 0.48f, 0.55f, 5.5f);
                Quaternion rot = Quaternion.LookRotation(worldBisector, Vector3.up) * Quaternion.Inverse(Quaternion.LookRotation(cornerLocalBisector, Vector3.up));
                if (Make("plinth_stone_corner", new Vector3(wp.x, baseY, wp.z), rot, new Vector3(1.02f, sy, 1.02f)) != null)
                    corners++;
            }

            void PlaceHouseMicroClusters(Transform tr, float s, float floor, WallSide[] sides, string hName, System.Random rnd)
            {
                // Pick 2-3 valid wall segments away from doorways and place coherent Primary -> Secondary -> Tertiary vignettes
                var slots = new List<(int sideIdx, float centerA, float spanAvail)>();
                for (int i = 0; i < 4; i++)
                {
                    var ws = sides[i];
                    if (!ws.valid || ws.hi - ws.lo < 2.2f) continue;
                    if (ws.door)
                    {
                        if (ws.gapLo - ws.lo >= 2.0f) slots.Add((i, Mathf.Lerp(ws.lo + 0.75f, ws.gapLo - 0.85f, 0.5f), ws.gapLo - ws.lo));
                        if (ws.hi - ws.gapHi >= 2.0f) slots.Add((i, Mathf.Lerp(ws.gapHi + 0.85f, ws.hi - 0.75f, 0.5f), ws.hi - ws.gapHi));
                    }
                    else
                    {
                        float t = 0.28f + (float)rnd.NextDouble() * 0.44f;
                        slots.Add((i, Mathf.Lerp(ws.lo + 0.85f, ws.hi - 0.85f, t), ws.hi - ws.lo));
                    }
                }
                if (slots.Count == 0) return;

                // Shuffle slots deterministically
                for (int i = slots.Count - 1; i > 0; i--)
                {
                    int j = rnd.Next(i + 1);
                    (slots[i], slots[j]) = (slots[j], slots[i]);
                }

                int targetClusters = Mathf.Min(slots.Count, hName.Contains("礼拜堂") || hName.Contains("瞭望塔") ? 2 : 3);
                bool isCommercial = hName.Contains("面包房") || hName.Contains("旅舍") || hName.Contains("公会");
                bool isHerbal = hName.Contains("药剂师");

                int placedOnHouse = 0;
                for (int idx = 0; idx < slots.Count && placedOnHouse < targetClusters; idx++)
                {
                    var sl = slots[idx];
                    var ws = sides[sl.sideIdx];
                    Vector3 Anchor(float da, float offOut)
                    {
                        float a = Mathf.Clamp(sl.centerA + da, ws.lo + 0.35f, ws.hi - 0.35f);
                        var lp = ws.alongX ? new Vector3(a, floor, ws.plane + ws.sign * offOut) : new Vector3(ws.plane + ws.sign * offOut, floor, a);
                        return tr.TransformPoint(lp / s);
                    }

                    Vector3 cTest = Anchor(0f, 0.75f);
                    if (EchoTerraceScene.ShouldClearGrass(cTest.x, cTest.z)) continue;
                    float gy = EchoTerrain.Height(cTest.x, cTest.z);
                    if (gy < EchoTerrain.WaterY + 0.25f) continue;
                    if (Mathf.Abs(EchoTerrain.Height(cTest.x + ws.outward.x * 0.6f, cTest.z + ws.outward.z * 0.6f) - gy) > 0.32f) continue;

                    // Archetype: 0 = Merchant/Bakery Corner, 1 = Homestead Side Wall, 2 = Garden Porch Corner
                    int arch;
                    if (placedOnHouse == 0) arch = isCommercial ? 0 : (isHerbal ? 2 : 1);
                    else if (placedOnHouse == 1) arch = isCommercial ? 2 : (isHerbal ? 1 : 2);
                    else arch = (hName.Contains("农庄") || hName.Contains("谷仓")) ? 0 : (rnd.Next(3));

                    if (SpawnClusterArchetype(arch, Anchor, ws.outward, ws.axisW, rnd))
                    {
                        placedOnHouse++;
                        clusters++;
                    }
                }
            }

            bool SpawnClusterArchetype(int arch, System.Func<float, float, Vector3> anchor, Vector3 outward, Vector3 along, System.Random rnd)
            {
                int before = props + greens;
                if (arch == 0)
                {
                    // Merchant / Bakery Corner: gravel_patch + Primary handcart + Secondary 2x sack_pile + Tertiary bucket_wood
                    Ground("gravel_patch", anchor(0f, 0.95f), rnd, 1.25f, 1.55f, false);
                    PropCustom("handcart", anchor(-0.35f, 1.05f), Quaternion.LookRotation(along, Vector3.up) * Quaternion.Euler(0f, 16f, 0f), 0.98f, 0.55f);
                    PropCustom("sack_pile", anchor(0.68f, 0.58f), Quaternion.LookRotation(outward, Vector3.up) * Quaternion.Euler(0f, -12f, 0f), 1.08f, 0.38f);
                    PropCustom("sack_pile", anchor(0.98f, 0.86f), Quaternion.LookRotation(outward, Vector3.up) * Quaternion.Euler(0f, 28f, 0f), 0.92f, 0.35f);
                    PropCustom("bucket_wood", anchor(0.28f, 0.62f), Quaternion.Euler(0f, (float)rnd.NextDouble() * 360f, 0f), 0.96f, 0.28f);
                }
                else if (arch == 1)
                {
                    // Homestead Side Wall: Primary firewood_stack + Secondary washbasin_wood & leaning broom/hoe + Tertiary corner shrub_a
                    PropCustom("firewood_stack", anchor(-0.25f, 0.50f), Quaternion.LookRotation(outward, Vector3.up), 1.06f, 0.42f);
                    PropCustom("washbasin_wood", anchor(0.88f, 0.68f), Quaternion.Euler(0f, (float)rnd.NextDouble() * 360f, 0f), 1.02f, 0.32f);
                    string tool = rnd.Next(2) == 0 ? "broom" : "hoe";
                    PropCustom(tool, anchor(0.52f, 0.45f), Quaternion.LookRotation(outward, Vector3.up) * Quaternion.Euler(-9f, 12f, 0f), 1.0f, 0.22f);
                    Ground("shrub_a", anchor(-1.05f, 0.82f), rnd, 0.82f, 1.08f, true);
                }
                else
                {
                    // Garden Porch Corner: Primary flowerbox + Secondary 2-3x flowerpot (0.85-1.25 scale) + Tertiary shrub_b & grass_flower_a
                    PropCustom("flowerbox", anchor(0f, 0.46f), Quaternion.LookRotation(outward, Vector3.up), 1.05f, 0.32f);
                    PropCustom("flowerpot", anchor(-0.68f, 0.56f), Quaternion.Euler(0f, (float)rnd.NextDouble() * 360f, 0f), Mathf.Lerp(0.95f, 1.25f, (float)rnd.NextDouble()), 0.24f);
                    PropCustom("flowerpot", anchor(-0.92f, 0.82f), Quaternion.Euler(0f, (float)rnd.NextDouble() * 360f, 0f), Mathf.Lerp(0.85f, 1.05f, (float)rnd.NextDouble()), 0.22f);
                    if (rnd.NextDouble() < 0.75)
                        PropCustom("flowerpot", anchor(0.70f, 0.62f), Quaternion.Euler(0f, (float)rnd.NextDouble() * 360f, 0f), Mathf.Lerp(0.85f, 1.18f, (float)rnd.NextDouble()), 0.22f);
                    Ground("shrub_b", anchor(0.98f, 0.88f), rnd, 0.78f, 1.04f, true);
                    Ground(rnd.Next(2) == 0 ? "grass_flower_a" : "grass_flower_b", anchor(-0.45f, 0.92f), rnd, 0.90f, 1.22f, false);
                }
                return (props + greens) > before;
            }

            /// <summary>Dresses House_Home yard & outer stone fence with lived-in vignettes while keeping the swinging gate corridor clear.</summary>
            void DressHomeYard(System.Random rnd)
            {
                var home = GameObject.Find("House_Home");
                if (!home) return;
                Transform htr = home.transform;
                Vector3 fwd = htr.forward.normalized;   // +Z towards street / front picket gate (local z ~ 2.78, x in [-1.0..1.1])
                Vector3 right = htr.right.normalized;
                Vector3 WorldLocal(float lx, float lz) => htr.TransformPoint(new Vector3(lx, 0f, lz));

                // 1. Outside front stone fence to the right of the gate (local x ~ 2.5..3.6, z ~ 3.45): handcart + sacks + bucket + gravel
                Ground("gravel_patch", WorldLocal(2.85f, 3.65f), rnd, 1.35f, 1.60f, false);
                PropCustom("handcart", WorldLocal(3.05f, 3.65f), Quaternion.LookRotation(right, Vector3.up) * Quaternion.Euler(0f, -18f, 0f), 1.0f, 0.45f);
                PropCustom("sack_pile", WorldLocal(2.05f, 3.35f), Quaternion.LookRotation(fwd, Vector3.up) * Quaternion.Euler(0f, 15f, 0f), 1.02f, 0.32f);
                PropCustom("bucket_wood", WorldLocal(1.65f, 3.30f), Quaternion.Euler(0f, 42f, 0f), 0.95f, 0.25f);

                // 2. Welcoming flowerpot & flowerbox cluster flanking left of the gate (local x ~ -1.85..-2.8, z ~ 3.25)
                PropCustom("flowerbox", WorldLocal(-2.35f, 3.22f), Quaternion.LookRotation(fwd, Vector3.up), 1.05f, 0.28f);
                PropCustom("flowerpot", WorldLocal(-1.62f, 3.24f), Quaternion.Euler(0f, 25f, 0f), 1.18f, 0.22f);
                PropCustom("flowerpot", WorldLocal(-1.88f, 3.52f), Quaternion.Euler(0f, 140f, 0f), 0.90f, 0.20f);
                Ground("grass_flower_a", WorldLocal(-2.95f, 3.45f), rnd, 0.95f, 1.20f, false);

                // 3. Homestead side wall cluster (firewood stack + washbasin + broom/hoe + corner shrub)
                PropCustom("firewood_stack", WorldLocal(-3.65f, -0.40f), Quaternion.LookRotation(-right, Vector3.up), 1.08f, 0.35f);
                PropCustom("washbasin_wood", WorldLocal(-3.75f, 0.85f), Quaternion.Euler(0f, 65f, 0f), 1.04f, 0.28f);
                PropCustom("broom", WorldLocal(-3.45f, 0.35f), Quaternion.LookRotation(-right, Vector3.up) * Quaternion.Euler(-8f, 0f, 0f), 1.0f, 0.20f);
                Ground("shrub_a", WorldLocal(-3.85f, 1.85f), rnd, 0.85f, 1.10f, true);
                clusters += 3;
            }

            delegate void Piece(float centre, float len);
            static void Run(float a, float b, int _, Piece place)
            {
                float pos = a;
                while (b - pos > 0.05f)
                {
                    float rest = b - pos, len = rest >= 4f ? 4f : rest >= 2f ? 2f : 1f;
                    place(rest < len ? b - len * 0.5f : pos + len * 0.5f, len);
                    pos += len;
                }
            }

            GameObject Make(string part, Vector3 pos, Quaternion rot, Vector3 scale)
            {
                if (!parts.TryGetValue(part, out var pm) || !pm.m) return null;
                var go = new GameObject("Kit_" + part);
                go.transform.SetParent(root, false);
                go.transform.SetPositionAndRotation(pos, rot);
                go.transform.localScale = scale;
                go.AddComponent<MeshFilter>().sharedMesh = pm.m;
                var kmr = go.AddComponent<MeshRenderer>();
                kmr.sharedMaterial = pm.mat;
                kmr.receiveShadows = true;
                if (part.StartsWith("plinth_") || part.StartsWith("doorstep") || part.StartsWith("gravel") || part.StartsWith("wheel_rut"))
                    kmr.shadowCastingMode = ShadowCastingMode.Off;
                else
                    kmr.shadowCastingMode = ShadowCastingMode.On;
                return go;
            }

            void Plinth(Vector3 centre, Vector3 outward, float len)
            {
                string part = len >= 4f ? "plinth_stone_4m" : len >= 2f ? "plinth_stone_2m" : "plinth_stone_1m";
                var along = Vector3.Cross(Vector3.up, outward).normalized;
                float lo = float.MaxValue, hi = float.MinValue;
                for (int k = -1; k <= 1; k++)
                {
                    var q = centre + along * (len * 0.5f * k);
                    float g = EchoTerrain.Height(q.x, q.z);
                    lo = Mathf.Min(lo, g); hi = Mathf.Max(hi, g);
                }
                float baseY = lo - 0.10f, topY = hi + 0.24f;
                float sy = Mathf.Clamp((topY - baseY) / 0.44f, 0.55f, 6f);
                if (Make(part, new Vector3(centre.x, baseY, centre.z), Quaternion.LookRotation(outward, Vector3.up), new Vector3(1f, sy, 1f)) != null)
                    plinths++;
            }

            void Step(Vector3 centre, Vector3 outward)
            {
                float y = EchoTerrain.Height(centre.x, centre.z);
                float drop = centre.y - y;
                if (drop > 0.42f && parts.ContainsKey("porch_steps_3"))
                {
                    var sg = Make("porch_steps_3", new Vector3(centre.x, y - 0.04f, centre.z), Quaternion.LookRotation(outward, Vector3.up), new Vector3(1.0f, Mathf.Clamp(drop / 0.72f, 0.65f, 1.35f), 1.0f));
                    if (sg != null) { sg.GetComponent<MeshRenderer>().shadowCastingMode = ShadowCastingMode.On; steps++; }
                    return;
                }
                if (Make("doorstep_stone", new Vector3(centre.x, y - 0.02f, centre.z), Quaternion.LookRotation(outward, Vector3.up), Vector3.one * 1.1f) != null)
                    steps++;
            }

            void Ground(string name, Vector3 pos, System.Random rnd, float s0, float s1, bool solidCheck)
            {
                if (EchoTerraceScene.ShouldClearGrass(pos.x, pos.z) && !name.StartsWith("gravel")) return;
                float y = EchoTerrain.Height(pos.x, pos.z);
                if (y < EchoTerrain.WaterY + 0.1f) return;
                if (Physics.CheckSphere(new Vector3(pos.x, y + 0.55f, pos.z), solidCheck ? 0.45f : 0.22f, ~(1 << EchoTerrain.WalkLayer), QueryTriggerInteraction.Ignore)) return;
                float sc = Mathf.Lerp(s0, s1, (float)rnd.NextDouble());
                if (Make(name, new Vector3(pos.x, y - 0.02f, pos.z), Quaternion.Euler(0f, (float)rnd.NextDouble() * 360f, 0f), Vector3.one * sc) != null)
                    greens++;
            }

            void PropCustom(string name, Vector3 pos, Quaternion rot, float scale, float checkRad)
            {
                if (EchoTerraceScene.ShouldClearGrass(pos.x, pos.z)) return;
                float y = EchoTerrain.Height(pos.x, pos.z);
                if (y < EchoTerrain.WaterY + 0.1f) return;
                if (Physics.CheckSphere(new Vector3(pos.x, y + 0.72f, pos.z), checkRad, ~(1 << EchoTerrain.WalkLayer), QueryTriggerInteraction.Ignore)) return;
                if (Make(name, new Vector3(pos.x, y - 0.01f, pos.z), rot, Vector3.one * scale) != null)
                    props++;
            }
        }
    }
}
