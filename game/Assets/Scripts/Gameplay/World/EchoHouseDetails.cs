using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace EchoDemo
{
    /// <summary>Small structure on plain house walls, every metre or two (§464): window sills, lintels, shutters, sculpted timber eave brackets,
    /// timber studs and braces on upper floors, iron wall ties, corner stones, door steps, warm glowing hanging eave/doorway lanterns,
    /// and projecting wrought-iron &amp; timber shop signboards.</summary>
    public partial class EchoTownMaterials
    {
        static readonly string[] HdLandmarkBuildings = { "旅舍", "公会", "面包房", "药剂师", "礼拜堂" };
        static readonly string[] HdCommercialBuildings = { "面包房", "药剂师", "旅舍", "公会" };
        readonly Dictionary<Mesh, Mesh> hdLanternByDetail = new();
        Material hdLanternGlowMat;
        bool hdLanternSyncRunning;
        class Part { public Vector3 n; public int cls; public readonly List<Vector3> tri = new(); }

        const float GridCell = 0.08f;
        const int Margin = 3;
        const byte FPlaster = 1, FPart = 2, FWood = 4, FGlass = 8, FOpening = 16, FDoor = 32, FPlaced = 64;

        class Span { public float x0, x1, y0, y1, front; public int cls; }

        class WallPlane
        {
            public Vector3 n, right; public float d0, lo, hi, bot, top; public int nx, ny; public byte[] g; public readonly List<Part> own = new(); public readonly List<Span> spans = new();
            public int I(float x) => Mathf.FloorToInt((x - lo) / GridCell) + Margin;
            public int J(float y) => Mathf.FloorToInt((y - bot) / GridCell) + Margin;
            public float X(int i) => lo + (i - Margin + 0.5f) * GridCell;
            public float Y(int j) => bot + (j - Margin + 0.5f) * GridCell;
            public byte At(int i, int j) => i < 0 || j < 0 || i >= nx || j >= ny ? (byte)0 : g[i + j * nx];
            public bool Free(int i, int j) => (At(i, j) & (FPlaster | FPart | FOpening | FPlaced)) == FPlaster;
            public bool FreeRect(float x0, float x1, float y0, float y1)
            {
                for (int j = J(y0); j <= J(y1); j++) for (int i = I(x0); i <= I(x1); i++) if (!Free(i, j)) return false;
                return true;
            }
            public void Mark(float x0, float x1, float y0, float y1, byte flag)
            {
                for (int j = Mathf.Max(0, J(y0)); j <= Mathf.Min(ny - 1, J(y1)); j++) for (int i = Mathf.Max(0, I(x0)); i <= Mathf.Min(nx - 1, I(x1)); i++) g[i + j * nx] |= flag;
            }
        }

        // Fills flag on every grid cell a triangle covers; grow keeps thin parts from slipping between cell centres.
        static void Rasterise(WallPlane w, Vector3 a3, Vector3 b3, Vector3 c3, float grow, byte flag)
        {
            var a = new Vector2(Vector3.Dot(a3, w.right), a3.y); var b = new Vector2(Vector3.Dot(b3, w.right), b3.y); var c = new Vector2(Vector3.Dot(c3, w.right), c3.y);
            float area = (b.x - a.x) * (c.y - a.y) - (b.y - a.y) * (c.x - a.x);
            if (Mathf.Abs(area) < 1e-5f) return;
            if (area < 0) { var q = b; b = c; c = q; }
            float Edge(Vector2 p, Vector2 e0, Vector2 e1) { var e = e1 - e0; return (e.x * (p.y - e0.y) - e.y * (p.x - e0.x)) / e.magnitude; }
            int i0 = Mathf.Max(0, w.I(Mathf.Min(a.x, b.x, c.x) - grow)), i1 = Mathf.Min(w.nx - 1, w.I(Mathf.Max(a.x, b.x, c.x) + grow));
            int j0 = Mathf.Max(0, w.J(Mathf.Min(a.y, b.y, c.y) - grow)), j1 = Mathf.Min(w.ny - 1, w.J(Mathf.Max(a.y, b.y, c.y) + grow));
            for (int j = j0; j <= j1; j++) for (int i = i0; i <= i1; i++)
            {
                var p = new Vector2(w.X(i), w.Y(j));
                if (Edge(p, a, b) >= -grow && Edge(p, b, c) >= -grow && Edge(p, c, a) >= -grow) w.g[i + j * w.nx] |= flag;
            }
        }

        // Connected cells carrying flag, cells up to gap apart counting as joined: returns their cell bounds.
        static List<RectInt> Components(WallPlane w, byte flag, int gap)
        {
            var result = new List<RectInt>(); var seen = new bool[w.g.Length]; var stack = new Stack<int>();
            for (int s = 0; s < w.g.Length; s++)
            {
                if (seen[s] || (w.g[s] & flag) == 0) continue;
                int i0 = int.MaxValue, i1 = -1, j0 = int.MaxValue, j1 = -1; seen[s] = true; stack.Push(s);
                while (stack.Count > 0)
                {
                    int cur = stack.Pop(); int ci = cur % w.nx, cj = cur / w.nx;
                    i0 = Mathf.Min(i0, ci); i1 = Mathf.Max(i1, ci); j0 = Mathf.Min(j0, cj); j1 = Mathf.Max(j1, cj);
                    for (int dj = -gap; dj <= gap; dj++) for (int di = -gap; di <= gap; di++)
                    {
                        int ni = ci + di, nj = cj + dj; if (ni < 0 || nj < 0 || ni >= w.nx || nj >= w.ny) continue;
                        int k = ni + nj * w.nx; if (seen[k] || (w.g[k] & flag) == 0) continue;
                        seen[k] = true; stack.Push(k);
                    }
                }
                result.Add(new RectInt(i0, j0, i1 - i0 + 1, j1 - j0 + 1));
            }
            return result;
        }

        static List<WallPlane> WallPlanes(List<Part> parts)
        {
            var planes = new List<WallPlane>();
            foreach (var p in parts)
            {
                if (p.cls != Plaster || Mathf.Abs(p.n.y) > 0.05f) continue;
                var n = new Vector3(p.n.x, 0, p.n.z).normalized; float d = Vector3.Dot(p.tri[0], n);
                WallPlane hit = null;
                foreach (var w in planes) if (Vector3.Dot(w.n, n) > 0.98f && Mathf.Abs(w.d0 - d) < 0.06f) { hit = w; break; }
                if (hit == null) { hit = new WallPlane { n = n, right = Vector3.Cross(Vector3.up, n).normalized, d0 = d, lo = 1e9f, hi = -1e9f, bot = 1e9f, top = -1e9f }; planes.Add(hit); }
                hit.own.Add(p);
                foreach (var q in p.tri) { float x = Vector3.Dot(q, hit.right); hit.lo = Mathf.Min(hit.lo, x); hit.hi = Mathf.Max(hit.hi, x); hit.bot = Mathf.Min(hit.bot, q.y); hit.top = Mathf.Max(hit.top, q.y); }
            }
            planes.RemoveAll(w => w.hi - w.lo < 1.6f || w.top - w.bot < 1.4f);   // tower facets and scraps
            foreach (var w in planes)
            {
                w.nx = Mathf.CeilToInt((w.hi - w.lo) / GridCell) + Margin * 2; w.ny = Mathf.CeilToInt((w.top - w.bot) / GridCell) + Margin * 2;
                w.g = new byte[w.nx * w.ny];
                foreach (var p in w.own) for (int i = 0; i < p.tri.Count; i += 3) Rasterise(w, p.tri[i], p.tri[i + 1], p.tri[i + 2], 0f, FPlaster);
                foreach (var p in parts)
                {
                    if (w.own.Contains(p) || Mathf.Abs(p.n.y) > 0.35f || Vector3.Dot(p.n, w.n) < 0.3f) continue;
                    var c = Vector3.zero; foreach (var q in p.tri) c += q; c /= p.tri.Count;
                    float depth = Vector3.Dot(c, w.n) - w.d0; if (depth < -0.6f || depth > 0.7f) continue;
                    var s = new Span { x0 = 1e9f, x1 = -1e9f, y0 = 1e9f, y1 = -1e9f, front = -1e9f, cls = p.cls };
                    foreach (var q in p.tri) { float x = Vector3.Dot(q, w.right); s.x0 = Mathf.Min(s.x0, x); s.x1 = Mathf.Max(s.x1, x); s.y0 = Mathf.Min(s.y0, q.y); s.y1 = Mathf.Max(s.y1, q.y); s.front = Mathf.Max(s.front, Vector3.Dot(q, w.n) - w.d0); }
                    if (s.x1 < w.lo - 0.3f || s.x0 > w.hi + 0.3f || s.y1 < w.bot - 0.3f || s.y0 > w.top + 0.3f) continue;
                    w.spans.Add(s);
                    byte flag = (byte)(FPart | (p.cls == WoodAny ? FWood : 0) | (p.cls == Glass ? FGlass : 0));
                    for (int i = 0; i < p.tri.Count; i += 3) Rasterise(w, p.tri[i], p.tri[i + 1], p.tri[i + 2], 0.04f, flag);
                }
            }
            return planes;
        }

        void HouseDetails(Built bt, List<Part> parts, Atlas atlas, float lift, string name)
        {
            var v = new List<Vector3>(); var nr = new List<Vector3>(); var uv = new List<Vector2>(); var t = new List<int>();
            var clock = System.Diagnostics.Stopwatch.StartNew();
            int hash = 17; foreach (char ch in name) hash = hash * 31 + ch;
            var rng = new System.Random(hash); bool Roll(double chance) => rng.NextDouble() < chance;
            Vector2 CellUv(int cell) => new Vector2((cell % atlas.grid + 0.5f) / atlas.grid, 1 - (cell / atlas.grid + 0.5f) / atlas.grid);
            Vector2 stone = CellUv(atlas.stoneCell), dark = CellUv(atlas.woodCell), panel = CellUv(atlas.shutterCell), iron = CellUv(atlas.ironCell);
            int sills = 0, lintels = 0, shutters = 0, corbels = 0, studs = 0, ties = 0, quoins = 0, steps = 0, baseStones = 0, lanterns = 0, signboards = 0;
            var tRidge = new List<int>();
            var lv = new List<Vector3>(); var ln = new List<Vector3>(); var luv = new List<Vector2>(); var lc = new List<Color32>(); var lt = new List<int>();
            var lanV = new List<Vector3>(); var lanN = new List<Vector3>(); var lanUv = new List<Vector2>(); var lanT = new List<int>();

            bool isLandmark = Any(name, HdLandmarkBuildings);
            bool isCommercial = Any(name, HdCommercialBuildings);
            var walls = WallPlanes(parts);
            WallPlane widestWall = null;
            foreach (var wp in walls) if (widestWall == null || (wp.hi - wp.lo) > (widestWall.hi - widestWall.lo)) widestWall = wp;
            int eaveLanternWalls = 0;

            foreach (var w in walls)
            {
                var wall = w;
                void B(float x, float y, float d, float sx, float sy, float sz, Vector2 cell) => Box(v, nr, uv, t, wall.right * x + Vector3.up * y + wall.n * (wall.d0 + d), wall.right, Vector3.up, wall.n, new Vector3(sx, sy, sz), cell);
                bool wallHasDoor = false;
                float maxEaveY = float.MinValue;

                // ---------- windows: sill below, lintel or keystone above, shutters at the sides
                foreach (var r in Components(w, FGlass, 3))
                {
                    float gx0 = w.X(r.xMin), gx1 = w.X(r.xMax - 1), gy0 = w.Y(r.yMin), gy1 = w.Y(r.yMax - 1), gw = gx1 - gx0, gh = gy1 - gy0;
                    if (gw < 0.4f || gw > 4f || gh < 0.4f || gy0 + lift < 0.5f) continue;
                    float ox0 = gx0, ox1 = gx1, oy0 = gy0, oy1 = gy1, front = 0f; bool stoneSill = false;
                    foreach (var s in w.spans)
                    {
                        if (s.x0 < gx0 - 0.35f || s.x1 > gx1 + 0.35f || s.y0 < gy0 - 0.35f || s.y1 > gy1 + 0.35f) continue;
                        ox0 = Mathf.Min(ox0, s.x0); ox1 = Mathf.Max(ox1, s.x1); oy0 = Mathf.Min(oy0, s.y0); oy1 = Mathf.Max(oy1, s.y1); front = Mathf.Max(front, s.front);
                        if (s.cls == Stone && s.y1 <= gy0 + 0.06f && s.x1 - s.x0 >= gw * 0.9f) stoneSill = true;
                    }
                    w.Mark(ox0 - 0.06f, ox1 + 0.06f, oy0 - 0.1f, oy1 + 0.1f, FOpening);
                    bool arched = true;                                 // a rectangular window has glass right up to its top corners
                    for (int j = r.yMax - 2; j < r.yMax; j++) for (int i = 0; i < 2; i++) if ((w.At(r.xMin + i, j) & FGlass) != 0 || (w.At(r.xMax - 1 - i, j) & FGlass) != 0) arched = false;
                    float cx = (ox0 + ox1) * 0.5f, ow = ox1 - ox0, oh = oy1 - oy0;
                    if (!stoneSill)
                    {
                        float depth = Mathf.Max(front, 0f) + 0.17f;
                        B(cx, oy0 - 0.04f, depth * 0.5f - 0.01f, ow + 0.24f, 0.09f, depth, stone);
                        foreach (float side in new[] { -1f, 1f }) B(cx + side * (ow * 0.5f - 0.04f), oy0 - 0.12f, depth * 0.3f, 0.09f, 0.1f, depth * 0.6f, stone);
                        sills++;
                    }
                    // Step 2 (§615): proud timber side jambs & deeper lintel give windows real recessed pocket shadow
                    float winD = Mathf.Max(front, 0f) + 0.11f;
                    if (w.FreeRect(ox0 - 0.11f, ox0 - 0.01f, oy0, oy1) && w.FreeRect(ox1 + 0.01f, ox1 + 0.11f, oy0, oy1))
                    {
                        foreach (float side in new[] { -1f, 1f })
                            B(cx + side * (ow * 0.5f + 0.045f), (oy0 + oy1) * 0.5f, winD * 0.5f, 0.085f, oh + 0.06f, winD, dark);
                    }
                    if (arched) { B(cx, oy1 - 0.05f, Mathf.Max(front, 0f) * 0.5f + 0.02f, 0.14f, 0.2f, Mathf.Max(front, 0f) + 0.05f, stone); lintels++; }
                    else if (w.FreeRect(ox0 - 0.08f, ox1 + 0.08f, oy1 + 0.1f, oy1 + 0.2f) || w.top - oy1 > 0.2f)
                    {
                        B(cx, oy1 + 0.07f, Mathf.Max(front, 0f) * 0.5f + 0.045f, ow + 0.30f, 0.14f, Mathf.Max(front, 0f) + 0.12f, gy0 + lift > 2.2f ? dark : stone);
                        lintels++;
                    }
                    float sw = Mathf.Clamp(ow * 0.42f, 0.3f, 0.55f), sh = arched ? oh * 0.68f : oh;
                    if (ow < 1.9f && Roll(0.8) && w.FreeRect(ox0 - sw - 0.11f, ox0 - 0.16f, oy0 + 0.06f, oy0 + sh - 0.06f) && w.FreeRect(ox1 + 0.16f, ox1 + sw + 0.11f, oy0 + 0.06f, oy0 + sh - 0.06f))
                    {
                        foreach (float side in new[] { -1f, 1f })
                        {
                            float sx = side < 0 ? ox0 - sw * 0.5f - 0.10f : ox1 + sw * 0.5f + 0.10f;
                            B(sx, oy0 + sh * 0.5f, 0.04f, sw, sh, 0.055f, panel);
                            foreach (float k in new[] { 0.2f, 0.8f }) B(sx - side * sw * 0.15f, oy0 + sh * k, 0.07f, sw * 0.7f, 0.04f, 0.015f, iron);
                        }
                        w.Mark(ox0 - sw - 0.14f, ox1 + sw + 0.14f, oy0, oy0 + sh, FPlaced);
                        shutters++;
                    }
                }

                // ---------- doors: deep recessed jambs/lintel + flanking hanging lanterns + shop signboard + stone step
                foreach (var s in w.spans) if (s.cls == WoodAny && s.y0 + lift < 0.5f && s.y1 - s.y0 > 1.2f && s.x1 - s.x0 > 0.25f) w.Mark(s.x0, s.x1, s.y0, s.y1, FDoor);
                foreach (var r in Components(w, FDoor, 1))
                {
                    float dx0 = w.X(r.xMin), dx1 = w.X(r.xMax - 1), dy0 = w.Y(r.yMin), dy1 = w.Y(r.yMax - 1), dw = dx1 - dx0, dh = dy1 - dy0;
                    if (dw < 0.5f || dw > 2.8f) continue;
                    wallHasDoor = true;
                    w.Mark(dx0 - 0.12f, dx1 + 0.12f, dy0, dy1 + 0.18f, FOpening);
                    float dcx = (dx0 + dx1) * 0.5f;
                    // Deep projecting door surround frame (creates genuine recessed doorway shadow pocket)
                    if (dh >= 1.1f)
                    {
                        foreach (float side in new[] { -1f, 1f })
                            B(dcx + side * (dw * 0.5f + 0.06f), (dy0 + dy1) * 0.5f, 0.075f, 0.12f, dh + 0.08f, 0.15f, dark);
                        B(dcx, dy1 + 0.07f, 0.085f, dw + 0.30f, 0.16f, 0.18f, dark);
                        foreach (float k in new[] { 0.28f, 0.72f })
                            B(dcx - dw * 0.26f, dy0 + dh * k, 0.03f, dw * 0.38f, 0.055f, 0.025f, iron);
                    }

                    // 1. Warm glowing hanging doorway lanterns (1 or 2 flanking lanterns at dy1 + 0.15f, 0.38m out on iron scroll arm)
                    float lanY = Mathf.Min(dy1 + 0.15f, w.top - 0.15f);
                    float leftSpace = dx0 - w.lo, rightSpace = w.hi - dx1;
                    bool pair = isLandmark || dw >= 1.35f || (leftSpace > 0.45f && rightSpace > 0.45f && Roll(0.45));
                    if (pair)
                    {
                        if (leftSpace > 0.34f)
                        {
                            float lx = Mathf.Max(w.lo + 0.20f, dx0 - 0.26f);
                            AddWallLanternGeo(wall, lx, lanY, 0f, v, nr, uv, t, lanV, lanN, lanUv, lanT, iron);
                            w.Mark(lx - 0.16f, lx + 0.16f, lanY - 0.46f, lanY + 0.10f, FPlaced);
                            lanterns++;
                        }
                        if (rightSpace > 0.34f)
                        {
                            float lx = Mathf.Min(w.hi - 0.20f, dx1 + 0.26f);
                            AddWallLanternGeo(wall, lx, lanY, 0f, v, nr, uv, t, lanV, lanN, lanUv, lanT, iron);
                            w.Mark(lx - 0.16f, lx + 0.16f, lanY - 0.46f, lanY + 0.10f, FPlaced);
                            lanterns++;
                        }
                    }
                    else
                    {
                        float sgn = rightSpace >= leftSpace ? 1f : -1f;
                        float lx = Mathf.Clamp(dcx + sgn * (dw * 0.5f + 0.26f), w.lo + 0.20f, w.hi - 0.20f);
                        AddWallLanternGeo(wall, lx, lanY, 0f, v, nr, uv, t, lanV, lanN, lanUv, lanT, iron);
                        w.Mark(lx - 0.16f, lx + 0.16f, lanY - 0.46f, lanY + 0.10f, FPlaced);
                        lanterns++;
                    }

                    // 2. Hanging Timber & Wrought-Iron Shop Signboard on commercial buildings (0.78m crossbar at y ~ 2.75m, 0.65m off door)
                    if (isCommercial && signboards < 2)
                    {
                        float sgn = rightSpace >= leftSpace ? 1f : -1f;
                        float signX = dcx + sgn * (dw * 0.5f + 0.65f);
                        if (signX < w.lo + 0.28f || signX > w.hi - 0.28f)
                            signX = Mathf.Clamp(dcx - sgn * (dw * 0.5f + 0.55f), w.lo + 0.28f, w.hi - 0.28f);
                        float signY = Mathf.Clamp(dy0 + 2.75f, lanY + 0.42f, w.top - 0.18f);
                        AddShopSignboardGeo(wall, signX, signY, name, v, nr, uv, t, panel, dark, iron, stone);
                        w.Mark(signX - 0.12f, signX + 0.12f, signY - 0.58f, signY + 0.14f, FPlaced);
                        signboards++;
                    }

                    bool stepped = false;
                    foreach (var s in w.spans) if (s.front > 0.1f && s.y1 - s.y0 < 0.5f && s.x1 > dx0 && s.x0 < dx1 && s.y0 < dy0 + 0.35f) stepped = true;
                    if (stepped) continue;
                    float topY = dy0 + 0.02f, botY = Mathf.Min(dy0, -lift) - 0.35f;
                    B(dcx, (topY + botY) * 0.5f, 0.28f, dw + 0.36f, topY - botY, 0.6f, stone);
                    B(dcx, (topY - 0.15f + botY) * 0.5f, 0.7f, dw + 0.6f, topY - 0.15f - botY, 0.3f, stone);
                    steps++;
                }

                // Fallback commercial signboard on primary wide facade if door was deeply recessed / stone-trimmed
                if (isCommercial && signboards == 0 && w == widestWall && w.hi - w.lo >= 2.8f)
                {
                    float signX = w.lo + (w.hi - w.lo) * 0.24f;
                    float signY = Mathf.Clamp(w.bot + 2.75f, w.bot + 1.9f, w.top - 0.22f);
                    AddShopSignboardGeo(wall, signX, signY, name, v, nr, uv, t, panel, dark, iron, stone);
                    signboards++;
                }

                // ---------- every wall top: sculpted timber eave brackets; below it a timber stud and brace on upper floors, an iron tie on lower ones
                var placements = new List<(int j, int a, int b)>();
                for (int j = w.ny - 2; j >= 4; j--)
                {
                    int a = -1;
                    for (int i = 0; i <= w.nx; i++)
                    {
                        bool ceil = i < w.nx && w.Free(i, j) && !w.Free(i, j + 1) && (w.At(i, j + 1) & FOpening) == 0 && w.Free(i, j - 1) && w.Free(i, j - 2) && w.Free(i, j - 3) && w.Free(i, j - 4);
                        if (ceil && a < 0) a = i;
                        if (!ceil && a >= 0) { if ((i - a) * GridCell >= 1.1f) placements.Add((j, a, i - 1)); a = -1; }
                    }
                }
                foreach (var (j, a, b) in placements)
                {
                    float x0 = w.X(a), x1 = w.X(b), len = x1 - x0, yTop = w.Y(j) + GridCell * 0.5f;
                    // the part of the run standing on one floor line
                    int runA = a;
                    for (int i = a; i <= b + 1; i++)
                    {
                        int foot(int col) { int q = j; while (q > 0 && w.Free(col, q - 1)) q--; return q; }
                        if (i <= b && Mathf.Abs(foot(i) - foot(runA)) <= 1) continue;
                        int bottom = foot(runA); float ra = w.X(runA), rb = w.X(i - 1), rw = rb - ra, yBot = w.Y(bottom) - GridCell * 0.5f, rh = yTop - yBot;
                        bool floorBelow = bottom > 0 && (w.At((runA + i - 1) / 2, bottom - 1) & FPart) != 0;
                        if (rw >= 1.2f && rh >= 1.3f && yBot + lift > 1.7f && floorBelow)
                        {
                            int count = rw >= 2.8f ? 2 : 1;
                            for (int k = 0; k < count; k++)
                            {
                                float sx = ra + rw * (k + 1f) / (count + 1f);
                                B(sx, (yTop + yBot) * 0.5f, 0.03f, 0.25f, rh, 0.08f, dark);
                                w.Mark(sx - 0.14f, sx + 0.14f, yBot, yTop, FPlaced);
                                studs++;
                            }
                            if (count == 1 && rw >= 1.5f && Roll(0.85))
                            {
                                float sx = ra + rw * 0.5f, side = Roll(0.5) ? -1f : 1f, fromX = sx + side * rw * 0.42f;
                                var a2 = new Vector2(fromX, yBot + 0.04f); var b2 = new Vector2(sx, yTop - 0.04f); var dir = (b2 - a2).normalized;
                                var mid = (a2 + b2) * 0.5f; var rr = (w.right * dir.x + Vector3.up * dir.y).normalized;
                                Box(v, nr, uv, t, w.right * mid.x + Vector3.up * mid.y + w.n * (w.d0 + 0.015f), rr, Vector3.Cross(w.n, rr), w.n, new Vector3((b2 - a2).magnitude, 0.2f, 0.06f), dark);
                            }
                        }
                        else if (rw >= 1f && rh >= 1f && Roll(0.65))
                        {
                            float tx = ra + rw * 0.5f, ty = yTop - Mathf.Min(0.55f, rh * 0.35f);
                            if (w.FreeRect(tx - 0.14f, tx + 0.14f, ty - 0.14f, ty + 0.14f))
                            {
                                foreach (float ang in new[] { 45f, -45f })
                                {
                                    var rr = Quaternion.AngleAxis(ang, w.n) * w.right;
                                    Box(v, nr, uv, t, w.right * tx + Vector3.up * ty + w.n * (w.d0 + 0.012f), rr, Vector3.Cross(w.n, rr), w.n, new Vector3(0.34f, 0.04f, 0.022f), iron);
                                }
                                B(tx, ty, 0.03f, 0.08f, 0.08f, 0.04f, iron);
                                w.Mark(tx - 0.2f, tx + 0.2f, ty - 0.2f, ty + 0.2f, FPlaced);
                                ties++;
                            }
                        }
                        runA = i;
                    }
                    // Sculpted timber eave brackets (console + wall post + mortised diagonal knee-brace)
                    bool eave = true;
                    foreach (var (j2, a2, b2) in placements) if (j2 > j && a2 <= b && b2 >= a) { eave = false; break; }
                    if (!eave) continue;
                    maxEaveY = Mathf.Max(maxEaveY, yTop);
                    int cn = Mathf.Max(1, Mathf.RoundToInt(len / 1.25f));
                    for (int k = 0; k < cn; k++)
                    {
                        float cx = x0 + len * (k + 0.5f) / cn;
                        B(cx, yTop - 0.03f, 0.22f, 0.19f, 0.15f, 0.46f, dark);
                        B(cx, yTop - 0.22f, 0.055f, 0.18f, 0.42f, 0.11f, dark);
                        Vector3 pFoot = wall.right * cx + Vector3.up * (yTop - 0.38f) + wall.n * (wall.d0 + 0.08f);
                        Vector3 pTip = wall.right * cx + Vector3.up * (yTop - 0.07f) + wall.n * (wall.d0 + 0.38f);
                        Vector3 bDir = (pTip - pFoot).normalized;
                        Vector3 bUp = Vector3.Cross(bDir, wall.right).normalized;
                        Box(v, nr, uv, t, (pFoot + pTip) * 0.5f, wall.right, bUp, bDir, new Vector3(0.14f, 0.11f, (pTip - pFoot).magnitude), dark);
                        corbels++;
                    }
                }

                // Front eave corner hanging lanterns on multi-story / landmark buildings
                if (isLandmark && eaveLanternWalls < 2 && (wallHasDoor || w == widestWall) && w.hi - w.lo >= 3.0f)
                {
                    float ey = (maxEaveY > float.MinValue ? maxEaveY : w.top) - 0.18f;
                    if (ey + lift >= 2.65f)
                    {
                        foreach (float ex in new[] { w.lo + 0.34f, w.hi - 0.34f })
                        {
                            AddWallLanternGeo(wall, ex, ey, 0.02f, v, nr, uv, t, lanV, lanN, lanUv, lanT, iron);
                            lanterns++;
                        }
                        eaveLanternWalls++;
                    }
                }

                // ---------- plaster corners with no post: stones in alternating lengths
                foreach (int side in new[] { -1, 1 })
                {
                    int edge = side < 0 ? Margin : w.nx - Margin - 1;
                    int run = 0, clear = 0;
                    for (int j = 0; j <= w.ny; j++)
                    {
                        bool free = j < w.ny && w.Free(edge, j);
                        if (free) { run++; for (int k = 1; k <= Margin; k++) if ((w.At(edge + side * k, j) & FPart) != 0) { clear++; break; } continue; }
                        if (run * GridCell >= 1f && clear <= run * 0.15f)
                        {
                            float y0 = w.Y(j - run), y1 = w.Y(j - 1), ex = side < 0 ? w.lo : w.hi;
                            int k0 = Mathf.CeilToInt((y0 + lift) / 0.3f);
                            for (int k = k0; (k + 1) * 0.3f - lift <= y1 + 0.02f; k++)
                            {
                                float len = (k + (side < 0 ? 0 : 1)) % 2 == 0 ? 0.44f : 0.3f;
                                B(ex - side * (len * 0.5f - 0.05f), k * 0.3f - lift + 0.15f, 0.025f, len, 0.27f, 0.05f, stone);
                                quoins++;
                            }
                        }
                        run = 0; clear = 0;
                    }
                }

                // ---------- Phase 4 (§612): organic foundation curb stones & wall-foot moss/fern clusters along exterior base (skip doors)
                if (w.bot + lift < 0.85f && w.hi - w.lo >= 1.2f)
                {
                    float fy = w.bot + 0.02f;
                    for (float sx = w.lo + 0.18f + (float)rng.NextDouble() * 0.25f; sx <= w.hi - 0.18f;)
                    {
                        float stepX = 0.42f + (float)rng.NextDouble() * 0.48f;
                        int ci = w.I(sx);
                        bool nearDoor = false;
                        for (int di = -4; di <= 4 && !nearDoor; di++)
                            if ((w.At(ci + di, w.J(fy + 0.25f)) & FDoor) != 0 || (w.At(ci + di, w.J(fy + 0.45f)) & FOpening) != 0) nearDoor = true;
                        if (!nearDoor && Roll(0.72))
                        {
                            float sw = 0.28f + (float)rng.NextDouble() * 0.34f;
                            float sh = 0.13f + (float)rng.NextDouble() * 0.16f;
                            float sd = 0.14f + (float)rng.NextDouble() * 0.12f;
                            float yaw = ((float)rng.NextDouble() - 0.5f) * 16f;
                            var rRot = Quaternion.AngleAxis(yaw, Vector3.up);
                            var targetTris = Roll(0.32) ? tRidge : t;
                            Box(v, nr, uv, targetTris, w.right * sx + Vector3.up * (fy + sh * 0.35f) + w.n * (w.d0 + sd * 0.32f),
                                rRot * w.right, Vector3.up, rRot * w.n, new Vector3(sw, sh, sd), stone);
                            baseStones++;
                            if (Roll(0.78))
                            {
                                int tufts = 2 + rng.Next(3);
                                for (int k = 0; k < tufts; k++)
                                {
                                    var tp = w.right * (sx + ((float)rng.NextDouble() - 0.5f) * 0.36f)
                                           + Vector3.up * (fy + 0.06f + (float)rng.NextDouble() * 0.16f)
                                           + w.n * (w.d0 + sd * 0.55f + (float)rng.NextDouble() * 0.22f);
                                    Card(lv, ln, luv, lc, lt, tp, 0.22f + (float)rng.NextDouble() * 0.18f, w.n, (float)rng.NextDouble() * 6.28f, 0.48f + (float)rng.NextDouble() * 0.28f, rng);
                                }
                            }
                        }
                        sx += stepX;
                    }
                }
            }

            int ridges = 0, pots = 0, rafters = 0, finials = 0;
            RoofDetails(v, nr, uv, t, tRidge, parts, stone, dark, iron, rng, isLandmark, name, ref ridges, ref pots, ref rafters, ref finials);

            Debug.Log($"[TownMaterials] {name} details: {sills} sills, {lintels} lintels, {shutters} shutter pairs, {corbels} brackets, {studs} studs, {ties} ties, {quoins} corner stones, {steps} steps, {baseStones} base stones, {lanterns} lanterns, {signboards} signboards, {ridges} ridge tiles, {finials} ridge finials, {pots} chimney pots, {rafters} rafters, {(t.Count + tRidge.Count) / 3} triangles, {clock.ElapsedMilliseconds} ms");
            if (lt.Count > 0) bt.baseLeaves = PlainMesh("Wall foot leaves", lv, ln, luv, lc, lt);
            if (t.Count == 0 && tRidge.Count == 0) return;
            var m = new Mesh { name = "House details", indexFormat = IndexFormat.UInt32 };
            m.SetVertices(v); m.SetNormals(nr); m.SetUVs(0, uv);
            if (tRidge.Count > 0)
            {
                m.subMeshCount = 2;
                m.SetTriangles(t, 0);
                m.SetTriangles(tRidge, 1);
            }
            else m.SetTriangles(t, 0);
            m.RecalculateBounds();
            bt.details = Faces(m, Matrix4x4.identity, s => atlas.grid, (s, cell, nn, y) => s == 1 ? Stone : atlas.classify(cell, nn), 0f, null);
            EchoWorldState.SafeDestroy(m);

            if (lanT.Count > 0 && bt.details)
            {
                var lanMesh = new Mesh { name = "House lantern cores", indexFormat = IndexFormat.UInt32 };
                lanMesh.SetVertices(lanV); lanMesh.SetNormals(lanN); lanMesh.SetUVs(0, lanUv); lanMesh.SetTriangles(lanT, 0);
                lanMesh.RecalculateBounds();
                ours.Add(lanMesh);
                hdLanternByDetail[bt.details] = lanMesh;
                if (Application.isPlaying && !hdLanternSyncRunning) { hdLanternSyncRunning = true; StartCoroutine(SyncHdLanterns()); }
            }
        }

        // Wrought-iron scroll bracket (0.36m arm + 0.14m chain + octagonal iron lantern cap & base) + warm glowing amber lantern core at 0.38m out
        static void AddWallLanternGeo(WallPlane wall, float lx, float ly, float frontOff,
            List<Vector3> v, List<Vector3> nr, List<Vector2> uv, List<int> t,
            List<Vector3> lanV, List<Vector3> lanN, List<Vector2> lanUv, List<int> lanT, Vector2 iron)
        {
            Vector3 P(float x, float y, float d) => wall.right * x + Vector3.up * y + wall.n * (wall.d0 + frontOff + d);
            // Wall mounting backplate & horizontal 0.36m iron arm
            Box(v, nr, uv, t, P(lx, ly - 0.045f, 0.018f), wall.right, Vector3.up, wall.n, new Vector3(0.068f, 0.24f, 0.032f), iron);
            Box(v, nr, uv, t, P(lx, ly, 0.20f), wall.right, Vector3.up, wall.n, new Vector3(0.042f, 0.042f, 0.36f), iron);
            Box(v, nr, uv, t, P(lx, ly + 0.032f, 0.355f), wall.right, Vector3.up, wall.n, new Vector3(0.045f, 0.055f, 0.045f), iron);
            // Diagonal wrought-iron scroll brace
            Vector3 s0 = P(lx, ly - 0.145f, 0.03f), s1 = P(lx, ly - 0.01f, 0.25f);
            Vector3 sd = (s1 - s0).normalized, su = Vector3.Cross(sd, wall.right).normalized;
            Box(v, nr, uv, t, (s0 + s1) * 0.5f, wall.right, su, sd, new Vector3(0.032f, 0.032f, (s1 - s0).magnitude), iron);
            // 0.14m suspension chain at d = 0.38m
            const float outD = 0.38f;
            Box(v, nr, uv, t, P(lx, ly - 0.09f, outD), wall.right, Vector3.up, wall.n, new Vector3(0.028f, 0.14f, 0.028f), iron);
            // Octagonal iron lantern hood, finial & base (crossed 0 deg & 45 deg rotated boxes)
            Vector3 r45 = Quaternion.AngleAxis(45f, Vector3.up) * wall.right;
            Vector3 n45 = Quaternion.AngleAxis(45f, Vector3.up) * wall.n;
            Box(v, nr, uv, t, P(lx, ly - 0.15f, outD), wall.right, Vector3.up, wall.n, new Vector3(0.11f, 0.04f, 0.11f), iron);
            Box(v, nr, uv, t, P(lx, ly - 0.185f, outD), wall.right, Vector3.up, wall.n, new Vector3(0.22f, 0.045f, 0.22f), iron);
            Box(v, nr, uv, t, P(lx, ly - 0.185f, outD), r45, Vector3.up, n45, new Vector3(0.22f, 0.043f, 0.22f), iron);
            Box(v, nr, uv, t, P(lx, ly - 0.425f, outD), wall.right, Vector3.up, wall.n, new Vector3(0.185f, 0.036f, 0.185f), iron);
            Box(v, nr, uv, t, P(lx, ly - 0.425f, outD), r45, Vector3.up, n45, new Vector3(0.185f, 0.034f, 0.185f), iron);
            foreach (float sx in new[] { -0.072f, 0.072f })
                foreach (float sz in new[] { -0.072f, 0.072f })
                    Box(v, nr, uv, t, P(lx + sx, ly - 0.305f, outD + sz), wall.right, Vector3.up, wall.n, new Vector3(0.020f, 0.21f, 0.020f), iron);

            // Warm glowing amber lantern core (crossed octagonal prism emitted into separate unlit HDR child renderer)
            Vector3 coreC = P(lx, ly - 0.305f, outD);
            Box(lanV, lanN, lanUv, lanT, coreC, -wall.right, Vector3.up, wall.n, new Vector3(0.135f, 0.20f, 0.135f), Vector2.zero);
            Box(lanV, lanN, lanUv, lanT, coreC, -r45, Vector3.up, n45, new Vector3(0.135f, 0.196f, 0.135f), Vector2.zero);
        }

        // Projecting wrought-iron crossbar (0.78m out) + hanging framed wooden signboard (0.56m x 0.44m x 0.05m) perpendicular to facade
        static void AddShopSignboardGeo(WallPlane wall, float sx, float sy, string houseName,
            List<Vector3> v, List<Vector3> nr, List<Vector2> uv, List<int> t,
            Vector2 panel, Vector2 dark, Vector2 iron, Vector2 stone)
        {
            Vector3 P(float x, float y, float d) => wall.right * x + Vector3.up * y + wall.n * (wall.d0 + d);
            // Wall bracket plate + 0.78m horizontal iron crossbar + spear finial + angled iron braces
            Box(v, nr, uv, t, P(sx, sy - 0.04f, 0.02f), wall.right, Vector3.up, wall.n, new Vector3(0.085f, 0.42f, 0.035f), iron);
            Box(v, nr, uv, t, P(sx, sy, 0.39f), wall.right, Vector3.up, wall.n, new Vector3(0.048f, 0.048f, 0.78f), iron);
            Box(v, nr, uv, t, P(sx, sy + 0.015f, 0.795f), wall.right, Vector3.up, wall.n, new Vector3(0.07f, 0.085f, 0.07f), iron);

            Vector3 b0 = P(sx, sy - 0.21f, 0.03f), b1 = P(sx, sy - 0.01f, 0.42f);
            Vector3 bd = (b1 - b0).normalized, bu = Vector3.Cross(bd, wall.right).normalized;
            Box(v, nr, uv, t, (b0 + b1) * 0.5f, wall.right, bu, bd, new Vector3(0.034f, 0.034f, (b1 - b0).magnitude), iron);

            Vector3 u0 = P(sx, sy + 0.14f, 0.03f), u1 = P(sx, sy + 0.015f, 0.54f);
            Vector3 ud = (u1 - u0).normalized, uu = Vector3.Cross(ud, wall.right).normalized;
            Box(v, nr, uv, t, (u0 + u1) * 0.5f, wall.right, uu, ud, new Vector3(0.026f, 0.026f, (u1 - u0).magnitude), iron);

            // Twin wrought-iron hanging rings
            foreach (float rd in new[] { 0.25f, 0.65f })
                Box(v, nr, uv, t, P(sx, sy - 0.055f, rd), wall.right, Vector3.up, wall.n, new Vector3(0.036f, 0.095f, 0.052f), iron);

            // Framed wooden signboard (0.56m wide along wall.n x 0.44m tall x 0.05m thick) with subtle 2.5 deg breeze sway
            Quaternion sway = Quaternion.AngleAxis(2.5f, wall.n);
            Vector3 sRight = sway * wall.right, sUp = sway * Vector3.up;
            Vector3 boardC = P(sx, sy - 0.31f, 0.45f);
            Box(v, nr, uv, t, boardC, sRight, sUp, wall.n, new Vector3(0.044f, 0.36f, 0.48f), panel);
            // Proud dark-oak frame rails (top, bottom, inner, outer -> 0.56m x 0.44m silhouette)
            Box(v, nr, uv, t, boardC + sUp * 0.195f, sRight, sUp, wall.n, new Vector3(0.062f, 0.052f, 0.56f), dark);
            Box(v, nr, uv, t, boardC - sUp * 0.195f, sRight, sUp, wall.n, new Vector3(0.062f, 0.052f, 0.56f), dark);
            Box(v, nr, uv, t, boardC - wall.n * 0.255f, sRight, sUp, wall.n, new Vector3(0.062f, 0.44f, 0.052f), dark);
            Box(v, nr, uv, t, boardC + wall.n * 0.255f, sRight, sUp, wall.n, new Vector3(0.062f, 0.44f, 0.052f), dark);
            // Corner iron straps + raised carved shop emblem in center
            foreach (float cy in new[] { -0.19f, 0.19f })
                foreach (float cz in new[] { -0.25f, 0.25f })
                    Box(v, nr, uv, t, boardC + sUp * cy + wall.n * cz, sRight, sUp, wall.n, new Vector3(0.068f, 0.06f, 0.06f), iron);

            if (houseName.Contains("药剂师"))
            {
                Box(v, nr, uv, t, boardC, sRight, sUp, wall.n, new Vector3(0.058f, 0.20f, 0.07f), stone);
                Box(v, nr, uv, t, boardC, sRight, sUp, wall.n, new Vector3(0.058f, 0.07f, 0.20f), stone);
            }
            else if (houseName.Contains("面包房"))
            {
                Vector3 dUp = Quaternion.AngleAxis(35f, sRight) * sUp, dN = Quaternion.AngleAxis(35f, sRight) * wall.n;
                Box(v, nr, uv, t, boardC, sRight, dUp, dN, new Vector3(0.058f, 0.13f, 0.24f), dark);
            }
            else
            {
                Box(v, nr, uv, t, boardC, sRight, sUp, wall.n, new Vector3(0.058f, 0.20f, 0.16f), dark);
                Box(v, nr, uv, t, boardC + sUp * 0.06f, sRight, sUp, wall.n, new Vector3(0.062f, 0.04f, 0.19f), iron);
            }
        }

        void EnsureHdLanternGlowMat()
        {
            if (hdLanternGlowMat) return;
            var sh = Shader.Find("Universal Render Pipeline/Unlit");
            if (!sh) sh = Shader.Find("Unlit/Color");
            hdLanternGlowMat = new Material(sh) { name = "HouseLanternGlow" };
            var warmHdr = new Color(1.85f, 0.58f, 0.18f, 1f);
            if (hdLanternGlowMat.HasProperty("_BaseColor")) hdLanternGlowMat.SetColor("_BaseColor", warmHdr);
            if (hdLanternGlowMat.HasProperty("_Color")) hdLanternGlowMat.SetColor("_Color", warmHdr);
            ourMats.Add(hdLanternGlowMat);
        }

        public void AttachHdLanternsImmediate()
        {
            if (hdLanternByDetail.Count == 0) return;
            EnsureHdLanternGlowMat();
            foreach (var mf in FindObjectsByType<MeshFilter>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                if (!mf || !mf.sharedMesh || mf.name != "House details") continue;
                if (!hdLanternByDetail.TryGetValue(mf.sharedMesh, out var lm) || !lm) continue;
                if (mf.transform.Find("House lanterns")) continue;
                var lgo = new GameObject("House lanterns");
                lgo.transform.SetParent(mf.transform, false);
                lgo.layer = mf.gameObject.layer;
                lgo.AddComponent<MeshFilter>().sharedMesh = lm;
                var lmr = lgo.AddComponent<MeshRenderer>();
                lmr.sharedMaterial = hdLanternGlowMat;
                lmr.shadowCastingMode = ShadowCastingMode.Off;
                lmr.receiveShadows = false;
            }
        }

        IEnumerator SyncHdLanterns()
        {
            EnsureHdLanternGlowMat();
            yield return null;
            AttachHdLanternsImmediate();
            yield return null;
            AttachHdLanternsImmediate();
            float elapsed = 0f;
            while (elapsed < 40f)
            {
                yield return new WaitForSecondsRealtime(0.5f);
                elapsed += 0.5f;
                AttachHdLanternsImmediate();
            }
            hdLanternSyncRunning = false;
        }

        // Sculpted pitched saddle ridge tile with interlocking overlap collar & crisp flat-shaded bevel normals
        static void AddRidgeTile(List<Vector3> v, List<Vector3> nr, List<Vector2> uv, List<int> t,
            Vector3 c, Vector3 dir, Vector3 up, Vector3 side, float len, float w, float h, Vector2 cell, bool withCollar = true)
        {
            void Quad(Vector3 p0, Vector3 p1, Vector3 p2, Vector3 p3)
            {
                int i = v.Count;
                var n = Vector3.Cross(p1 - p0, p2 - p0).normalized;
                v.Add(p0); v.Add(p1); v.Add(p2); v.Add(p3);
                for (int k = 0; k < 4; k++) { nr.Add(n); uv.Add(cell); }
                t.Add(i); t.Add(i + 1); t.Add(i + 2); t.Add(i); t.Add(i + 2); t.Add(i + 3);
            }
            void Tri(Vector3 p0, Vector3 p1, Vector3 p2)
            {
                int i = v.Count;
                var n = Vector3.Cross(p1 - p0, p2 - p0).normalized;
                v.Add(p0); v.Add(p1); v.Add(p2);
                for (int k = 0; k < 3; k++) { nr.Add(n); uv.Add(cell); }
                t.Add(i); t.Add(i + 1); t.Add(i + 2);
            }

            float hl = len * 0.5f, hw = w * 0.5f, sw = w * 0.18f;
            float yBot = -h * 0.35f, ySh = h * 0.38f, yTop = h * 0.65f;
            Vector3 f0 = c - dir * hl, f1 = c + dir * hl;
            // Cross-section points (L wing -> L shoulder -> Apex -> R shoulder -> R wing)
            Vector3 l0 = f0 - side * hw + up * yBot, l1 = f1 - side * hw + up * yBot;
            Vector3 ls0 = f0 - side * sw + up * ySh, ls1 = f1 - side * sw + up * ySh;
            Vector3 a0 = f0 + up * yTop, a1 = f1 + up * yTop;
            Vector3 rs0 = f0 + side * sw + up * ySh, rs1 = f1 + side * sw + up * ySh;
            Vector3 r0 = f0 + side * hw + up * yBot, r1 = f1 + side * hw + up * yBot;

            Quad(l0, l1, ls1, ls0);   // left slope flank
            Quad(ls0, ls1, a1, a0);   // left upper crest
            Quad(a0, a1, rs1, rs0);   // right upper crest
            Quad(rs0, rs1, r1, r0);   // right slope flank
            Quad(r0, r1, l1, l0);     // underside
            // Front & back end caps
            Tri(l0, ls0, r0); Tri(ls0, a0, rs0); Tri(ls0, rs0, r0);
            Tri(r1, ls1, l1); Tri(rs1, a1, ls1); Tri(r1, rs1, ls1);

            if (withCollar)
            {
                // Raised interlocking overlap lip at the -dir end
                float cw = len * 0.22f;
                AddRidgeTile(v, nr, uv, t, c - dir * (hl - cw * 0.5f) + up * 0.016f, dir, up, side, cw, w * 1.10f, h * 1.12f, cell, false);
            }
        }

        // Phase 2 (§610 v2 + Direction 3B Hero Landmarks): Refined dark-slate pitched ridge tiles, clean deduplicated hip/apex ridges,
        // sculpted OT2 gable-peak ridge finials on hero landmarks, rafter tails + bargeboards, beveled chimney cornice + octagonal chimney pots.
        static void RoofDetails(List<Vector3> v, List<Vector3> nr, List<Vector2> uv, List<int> t, List<int> tRidge, List<Part> parts,
            Vector2 stone, Vector2 dark, Vector2 iron, System.Random rng, bool isLandmark, string houseName,
            ref int ridgeCount, ref int potCount, ref int rafterCount, ref int finialCount)
        {
            float minY = 1e9f, maxY = -1e9f;
            foreach (var p in parts) foreach (var q in p.tri) { minY = Mathf.Min(minY, q.y); maxY = Mathf.Max(maxY, q.y); }
            if (maxY - minY < 2.2f) return;
            float roofFloorY = minY + (maxY - minY) * 0.52f;
            float apexFloorY = minY + (maxY - minY) * 0.72f;

            // 1. Collect major upward-sloped roof triangles (Shingle / Thatch) and existing structural trim
            var triN = new List<Vector3>(); var triC = new List<Vector3>();
            var triArea = new List<float>(); var triSpanY = new List<float>();
            var wpos = new List<Vector3>(); var ids = new Dictionary<Vector3Int, int>();
            var roofEdges = new Dictionary<long, List<int>>();
            var existingTrimVerts = new List<Vector3>();

            int WeldR(Vector3 q)
            {
                var k = new Vector3Int(Mathf.RoundToInt(q.x * 200f), Mathf.RoundToInt(q.y * 200f), Mathf.RoundToInt(q.z * 200f));
                if (!ids.TryGetValue(k, out int id)) { id = wpos.Count; ids[k] = id; wpos.Add(q); }
                return id;
            }

            foreach (var p in parts)
            {
                bool isRoof = p.cls == Shingle || p.cls == Thatch;
                if (!isRoof)
                {
                    if (p.cls == Stone || p.cls == WoodAny)
                        for (int i = 0; i < p.tri.Count; i += 3)
                        {
                            var c = (p.tri[i] + p.tri[i + 1] + p.tri[i + 2]) / 3f;
                            if (c.y > roofFloorY) existingTrimVerts.Add(c);
                        }
                    continue;
                }
                for (int i = 0; i < p.tri.Count; i += 3)
                {
                    Vector3 va = p.tri[i], vb = p.tri[i + 1], vc = p.tri[i + 2];
                    Vector3 cross = Vector3.Cross(vb - va, vc - va);
                    float area = cross.magnitude * 0.5f;
                    if (area < 1e-4f) continue;
                    Vector3 n = cross.normalized;
                    float cy = (va.y + vb.y + vc.y) / 3f;
                    if (n.y < 0.25f || n.y > 0.95f || cy <= roofFloorY) continue;
                    float spanY = Mathf.Max(va.y, Mathf.Max(vb.y, vc.y)) - Mathf.Min(va.y, Mathf.Min(vb.y, vc.y));
                    int ti = triN.Count; triN.Add(n); triC.Add((va + vb + vc) / 3f); triArea.Add(area); triSpanY.Add(spanY);
                    int ia = WeldR(va), ib = WeldR(vb), ic = WeldR(vc);
                    foreach (var e in new[] { (ia, ib), (ib, ic), (ic, ia) })
                    {
                        long ek = e.Item1 < e.Item2 ? ((long)e.Item1 << 32) | (uint)e.Item2 : ((long)e.Item2 << 32) | (uint)e.Item1;
                        if (!roofEdges.TryGetValue(ek, out var list)) roofEdges[ek] = list = new List<int>(2);
                        list.Add(ti);
                    }
                }
            }

            bool NearExistingTrim(Vector3 q, float rSq)
            {
                foreach (var c in existingTrimVerts) if ((c - q).sqrMagnitude < rSq) return true;
                return false;
            }

            // Track placed ridge segment centers to prevent overlapping/parallel duplicate ridge caps
            var placedRidgePos = new List<Vector3>();
            bool TooCloseToRidge(Vector3 q)
            {
                foreach (var p in placedRidgePos) if ((p - q).sqrMagnitude < 0.24f * 0.24f) return true;
                return false;
            }

            // 2. Clean opposing-slope convex ridges, bare apex ridges, eaves & gable verges
            foreach (var kv in roofEdges)
            {
                Vector3 pa = wpos[(int)(kv.Key >> 32)], pb = wpos[(int)(kv.Key & 0xffffffffL)];
                float len = Vector3.Distance(pa, pb);
                if (len < 0.55f) continue;
                Vector3 mid = (pa + pb) * 0.5f;

                if (kv.Value.Count == 2)
                {
                    int t1 = kv.Value[0], t2 = kv.Value[1];
                    Vector2 hz1 = new Vector2(triN[t1].x, triN[t1].z).normalized;
                    Vector2 hz2 = new Vector2(triN[t2].x, triN[t2].z).normalized;
                    // Strict ridge check: both triangles must be substantial slopes facing different horizontal directions
                    if (triN[t1].y >= 0.48f && triN[t2].y >= 0.48f &&
                        triArea[t1] >= 0.45f && triArea[t2] >= 0.45f &&
                        triSpanY[t1] >= 0.35f && triSpanY[t2] >= 0.35f &&
                        Vector2.Dot(hz1, hz2) < 0.25f &&
                        Vector3.Dot(triN[t1], triC[t2] - mid) < -0.04f &&
                        Vector3.Dot(triN[t2], triC[t1] - mid) < -0.04f &&
                        !NearExistingTrim(mid + Vector3.up * 0.06f, 0.28f * 0.28f))
                    {
                        Vector3 dir = (pb - pa).normalized;
                        if (dir.y < 0f) dir = -dir; // overlap collar sits on downhill-facing end
                        Vector3 up = (triN[t1] + triN[t2]).normalized;
                        Vector3 side = Vector3.Cross(up, dir).normalized;
                        up = Vector3.Cross(dir, side).normalized;
                        int segs = Mathf.Max(2, Mathf.RoundToInt(len / 0.34f));
                        float sl = len / segs;
                        for (int k = 0; k < segs; k++)
                        {
                            Vector3 pos = Vector3.Lerp(pa, pb, (k + 0.5f) / segs) + up * 0.035f;
                            if (TooCloseToRidge(pos)) continue;
                            placedRidgePos.Add(pos);
                            AddRidgeTile(v, nr, uv, tRidge, pos, dir, up, side, sl + 0.015f, 0.22f, 0.11f, stone);
                            ridgeCount++;
                        }
                    }
                }
                else if (kv.Value.Count == 1)
                {
                    int t1 = kv.Value[0];
                    if (triArea[t1] < 0.4f || triSpanY[t1] < 0.35f) continue;
                    bool flatHoriz = Mathf.Abs(pa.y - pb.y) < 0.08f;
                    bool isTopApex = mid.y > triC[t1].y + 0.08f && mid.y > apexFloorY;
                    bool isBotEave = mid.y < triC[t1].y - 0.08f;

                    if (flatHoriz && isTopApex && len >= 1.8f && !NearExistingTrim(mid + Vector3.up * 0.06f, 0.32f * 0.32f))
                    {
                        Vector3 dir = (pb - pa).normalized;
                        Vector3 up = Vector3.up;
                        Vector3 side = Vector3.Cross(up, dir).normalized;
                        int segs = Mathf.Max(2, Mathf.RoundToInt(len / 0.34f));
                        float sl = len / segs;
                        for (int k = 0; k < segs; k++)
                        {
                            Vector3 pos = Vector3.Lerp(pa, pb, (k + 0.5f) / segs) + up * 0.04f;
                            if (TooCloseToRidge(pos)) continue;
                            placedRidgePos.Add(pos);
                            AddRidgeTile(v, nr, uv, tRidge, pos, dir, up, side, sl + 0.015f, 0.23f, 0.115f, stone);
                            ridgeCount++;
                        }
                    }
                    else if (flatHoriz && isBotEave && len >= 1.8f && !NearExistingTrim(mid, 0.22f * 0.22f))
                    {
                        Vector3 outDir = Vector3.ProjectOnPlane(mid - triC[t1], Vector3.up).normalized;
                        if (outDir.sqrMagnitude > 0.01f)
                        {
                            Vector3 dir = (pb - pa).normalized;
                            int rn = Mathf.Max(2, Mathf.RoundToInt(len / 0.62f));
                            for (int k = 0; k < rn; k++)
                            {
                                Vector3 pos = Vector3.Lerp(pa, pb, (k + 0.5f) / rn) - Vector3.up * 0.075f - outDir * 0.02f;
                                Box(v, nr, uv, t, pos, dir, Vector3.up, outDir, new Vector3(0.085f, 0.105f, 0.25f), dark);
                                rafterCount++;
                            }
                        }
                    }
                    else if (!flatHoriz && Mathf.Abs(pa.y - pb.y) >= 0.25f && len >= 1.6f && !NearExistingTrim(mid, 0.2f * 0.2f))
                    {
                        Vector3 dir = (pb - pa).normalized;
                        Vector3 up = triN[t1];
                        Vector3 side = Vector3.Cross(up, dir).normalized;
                        up = Vector3.Cross(dir, side).normalized;
                        Box(v, nr, uv, t, mid - up * 0.03f, dir, up, side, new Vector3(len, 0.12f, 0.065f), dark);
                        rafterCount++;
                    }
                }
            }

            // 2b. Hero Landmark Gable-Peak Finials / Ridge End-Horns (山花尖饰/鸱吻) at the two outer ends of the highest main apex ridge
            if (isLandmark && placedRidgePos.Count >= 3)
            {
                float topApexY = -1e9f;
                for (int i = 0; i < placedRidgePos.Count; i++) topApexY = Mathf.Max(topApexY, placedRidgePos[i].y);
                var topPts = new List<Vector3>();
                for (int i = 0; i < placedRidgePos.Count; i++)
                    if (topApexY - placedRidgePos[i].y < 0.14f) topPts.Add(placedRidgePos[i]);

                if (topPts.Count >= 2)
                {
                    Vector3 pMin = topPts[0], pMax = topPts[0];
                    float maxDistSq = 0f;
                    for (int i = 0; i < topPts.Count; i++)
                        for (int j = i + 1; j < topPts.Count; j++)
                        {
                            float d2 = (topPts[j] - topPts[i]).sqrMagnitude;
                            if (d2 > maxDistSq) { maxDistSq = d2; pMin = topPts[i]; pMax = topPts[j]; }
                        }

                    if (maxDistSq >= 2.2f * 2.2f)
                    {
                        Vector3 rAxis = (pMax - pMin); rAxis.y = 0f; rAxis.Normalize();
                        Vector3 sAxis = Vector3.Cross(Vector3.up, rAxis).normalized;
                        bool isChapel = houseName != null && houseName.Contains("礼拜堂");
                        float finScale = isChapel ? 1.25f : 1.0f;

                        foreach (var (endPt, outSign) in new[] { (pMin, -1f), (pMax, 1f) })
                        {
                            Vector3 fp = endPt + rAxis * (outSign * 0.14f);
                            if (NearExistingTrim(fp + Vector3.up * 0.20f, 0.30f * 0.30f)) continue;
                            // Stepped dark-slate ridge pedestal
                            Box(v, nr, uv, tRidge, fp + Vector3.up * 0.07f, sAxis, Vector3.up, rAxis, new Vector3(0.28f * finScale, 0.16f * finScale, 0.30f * finScale), stone);
                            Box(v, nr, uv, tRidge, fp + Vector3.up * (0.18f * finScale), sAxis, Vector3.up, rAxis, new Vector3(0.20f * finScale, 0.12f * finScale, 0.22f * finScale), stone);
                            // Forged iron spire shaft + upturned ridge horn scroll
                            Box(v, nr, uv, t, fp + Vector3.up * (0.44f * finScale), sAxis, Vector3.up, rAxis, new Vector3(0.06f * finScale, 0.48f * finScale, 0.06f * finScale), iron);
                            Box(v, nr, uv, t, fp + Vector3.up * (0.34f * finScale), sAxis, Vector3.up, rAxis, new Vector3(0.14f * finScale, 0.10f * finScale, 0.14f * finScale), iron);
                            if (isChapel)
                                Box(v, nr, uv, t, fp + Vector3.up * (0.54f * finScale), sAxis, Vector3.up, rAxis, new Vector3(0.34f * finScale, 0.055f * finScale, 0.055f * finScale), iron);
                            else
                            {
                                Vector3 hDir = (rAxis * (outSign * 0.55f) + Vector3.up * 0.84f).normalized;
                                Vector3 hUp = Vector3.Cross(hDir, sAxis).normalized;
                                Box(v, nr, uv, tRidge, fp + rAxis * (outSign * 0.10f) + Vector3.up * 0.30f, sAxis, hUp, hDir, new Vector3(0.10f, 0.12f, 0.34f), stone);
                            }
                            finialCount++;
                        }
                    }
                }
            }

            // 3. Refined Chimney crowns (2-step plinth + octagonal-chamfered flues + iron rain collars) & snug flashing apron
            var sBoxes = new List<Bounds>();
            foreach (var p in parts)
            {
                if (p.cls != Stone || Mathf.Abs(p.n.y) > 0.3f) continue;
                for (int i = 0; i < p.tri.Count; i += 3)
                {
                    float cy = (p.tri[i].y + p.tri[i + 1].y + p.tri[i + 2].y) / 3f;
                    if (cy <= roofFloorY) continue;
                    var tb = new Bounds(p.tri[i], Vector3.zero);
                    tb.Encapsulate(p.tri[i + 1]); tb.Encapsulate(p.tri[i + 2]);
                    if (tb.size.x < 1.8f && tb.size.z < 1.8f) sBoxes.Add(tb);
                }
            }
            var shafts = new List<Bounds>();
            foreach (var sb2 in sBoxes)
            {
                int hit = -1;
                for (int k = 0; k < shafts.Count; k++)
                {
                    var m2 = shafts[k];
                    if (sb2.max.x >= m2.min.x - 0.35f && sb2.min.x <= m2.max.x + 0.35f &&
                        sb2.max.z >= m2.min.z - 0.35f && sb2.min.z <= m2.max.z + 0.35f &&
                        sb2.max.y >= m2.min.y - 0.5f && sb2.min.y <= m2.max.y + 0.5f) { hit = k; break; }
                }
                if (hit >= 0) { var mm = shafts[hit]; mm.Encapsulate(sb2); shafts[hit] = mm; }
                else shafts.Add(sb2);
            }
            bool chg = true;
            while (chg)
            {
                chg = false;
                for (int i = 0; i < shafts.Count; i++) for (int j = i + 1; j < shafts.Count; j++)
                {
                    var a = shafts[i]; var b2 = shafts[j];
                    if (a.max.x >= b2.min.x - 0.35f && a.min.x <= b2.max.x + 0.35f &&
                        a.max.z >= b2.min.z - 0.35f && a.min.z <= b2.max.z + 0.35f &&
                        a.max.y >= b2.min.y - 0.5f && a.min.y <= b2.max.y + 0.5f)
                    { a.Encapsulate(b2); shafts[i] = a; shafts.RemoveAt(j); chg = true; break; }
                }
            }

            foreach (var ch in shafts)
            {
                if (ch.size.x < 0.7f || ch.size.x > 1.8f || ch.size.z < 0.7f || ch.size.z > 1.8f || ch.size.y < 1.2f || Mathf.Abs(ch.size.x - ch.size.z) > 0.6f)
                    continue;
                Vector3 cTop = new Vector3(ch.center.x, ch.max.y, ch.center.z);
                float baseW = Mathf.Min(ch.size.x, ch.size.z);
                // Two-step stone flue base pad
                Box(v, nr, uv, t, cTop + Vector3.up * 0.03f, Vector3.right, Vector3.up, Vector3.forward, new Vector3(baseW * 0.68f, 0.06f, baseW * 0.68f), stone);
                Box(v, nr, uv, t, cTop + Vector3.up * 0.075f, Vector3.right, Vector3.up, Vector3.forward, new Vector3(baseW * 0.56f, 0.04f, baseW * 0.56f), stone);

                bool twin = baseW >= 1.12f;
                int nPots = twin ? 2 : 1;
                bool alongZ = ch.size.z >= ch.size.x;
                for (int k = 0; k < nPots; k++)
                {
                    float off = twin ? (k == 0 ? -0.17f : 0.17f) : 0f;
                    Vector3 pBase = cTop + Vector3.up * 0.095f + (alongZ ? Vector3.forward * off : Vector3.right * off);
                    // Crossed 45° rotated twin prisms approximate a chamfered octagonal chimney pot cleanly
                    Box(v, nr, uv, tRidge, pBase + Vector3.up * 0.15f, Vector3.right, Vector3.up, Vector3.forward, new Vector3(0.20f, 0.30f, 0.20f), stone);
                    Vector3 r45 = Quaternion.Euler(0f, 45f, 0f) * Vector3.right, f45 = Quaternion.Euler(0f, 45f, 0f) * Vector3.forward;
                    Box(v, nr, uv, tRidge, pBase + Vector3.up * 0.15f, r45, Vector3.up, f45, new Vector3(0.20f, 0.295f, 0.20f), stone);
                    // Forged iron rim + rain cap + recessed dark flue throat
                    Box(v, nr, uv, t, pBase + Vector3.up * 0.30f, Vector3.right, Vector3.up, Vector3.forward, new Vector3(0.23f, 0.045f, 0.23f), iron);
                    Box(v, nr, uv, t, pBase + Vector3.up * 0.38f, Vector3.right, Vector3.up, Vector3.forward, new Vector3(0.26f, 0.03f, 0.26f), iron);
                    potCount++;
                }

                // Snug two-step sloped iron flashing collar hugging chimney intersection
                if (triC.Count > 0)
                {
                    int bestT = -1; float bestD = 1e9f;
                    for (int ti = 0; ti < triC.Count; ti++)
                    {
                        float dx = triC[ti].x - ch.center.x, dz = triC[ti].z - ch.center.z;
                        float d2 = dx * dx + dz * dz;
                        if (d2 < bestD) { bestD = d2; bestT = ti; }
                    }
                    if (bestT >= 0 && bestD < 9.0f)
                    {
                        Vector3 rn = triN[bestT];
                        Vector3 rc = triC[bestT];
                        float roofY = rc.y - (rn.x * (ch.center.x - rc.x) + rn.z * (ch.center.z - rc.z)) / Mathf.Max(0.2f, rn.y);
                        if (roofY > ch.min.y - 0.4f && roofY < ch.max.y - 0.5f)
                        {
                            Vector3 fR = Vector3.ProjectOnPlane(Vector3.right, rn).normalized;
                            Vector3 fF = Vector3.Cross(fR, rn).normalized;
                            float span = baseW * 0.78f;
                            Box(v, nr, uv, t, new Vector3(ch.center.x, roofY + 0.035f, ch.center.z), fR, rn, fF, new Vector3(span * 1.12f, 0.06f, span * 1.12f), iron);
                            Box(v, nr, uv, t, new Vector3(ch.center.x, roofY + 0.08f, ch.center.z), fR, rn, fF, new Vector3(span * 0.96f, 0.07f, span * 0.96f), iron);
                        }
                    }
                }
            }
        }
    }
}
