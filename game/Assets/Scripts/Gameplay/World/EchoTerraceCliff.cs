using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Splines;

namespace EchoDemo
{
    public enum EchoCliffProfileMode
    {
        Composite,      // Blends steep cliff, stepped ledge, and flared talus foot around the perimeter
        VerticalCliff,  // Steep craggy drop with slight undercut notches
        SteppedLedge,   // 1-2 natural rock shelves + continuous slope
        FlaredTalus,    // Steep upper rock flaring into wide gentle base
        GentleSlope     // Smooth organic hillside
    }

    /// <summary>
    /// Continuous-Body Procedural Cliff &amp; Terrace Generator:
    /// 1) Resamples base contour with curvature-adaptive subdivision at sharp corners.
    /// 2) Builds a continuous mountain body via heightwise cross-section profiles.
    /// 3) Splits high-curvature corners into centered UV islands; each ring computes independent
    ///    3D arc-length U and each vertex column computes independent 3D slope-distance V.
    /// 4) Assigns Top Grass (Submesh 0) by slope normal (ny &gt;= grassSlopeThreshold).
    /// </summary>
    [ExecuteAlways]
    [RequireComponent(typeof(MeshFilter))]
    [RequireComponent(typeof(MeshRenderer))]
    [RequireComponent(typeof(MeshCollider))]
    public sealed partial class EchoTerraceCliff : MonoBehaviour
    {
        [Header("1. Base Contour (Spline or Polygon)")]
        public bool preferSplineContainer = true;
        [Range(24, 128)] public int contourSamples = 64;
        [Range(10f, 65f)] public float cornerSplitAngleDeg = 28f;
        [Range(1, 4)] public int cornerSubdivisions = 2;
        public List<Vector2> polygonPoints = new List<Vector2>
        {
            new Vector2(-4.2f, -2.8f),
            new Vector2( 3.8f, -2.4f),
            new Vector2( 5.0f,  0.6f),
            new Vector2( 3.2f,  3.6f),
            new Vector2(-3.5f,  3.8f),
            new Vector2(-5.2f,  0.4f),
        };

        [Header("2. Continuous Mountain Body Profile")]
        public EchoCliffProfileMode profileMode = EchoCliffProfileMode.Composite;
        [Range(8, 28)] public int verticalRings = 16;
        [Min(0.8f)] public float totalHeight = 4.2f;
        [Min(0.2f)] public float baseFlareWidth = 2.6f;

        [Header("3. Surface Erosion & Strata Detail")]
        public int seed = 3072;
        [Min(0f)] public float macroNoiseAmp = 1.05f;
        [Min(0.05f)] public float macroNoiseFreq = 0.24f;
        [Min(0f)] public float strataRidgeAmp = 0.22f;
        [Range(2f, 10f)] public float strataFrequency = 4.5f;
        [Min(0f)] public float erosionNotchAmp = 0.35f;

        [Header("4. Slope-Based Grass, Rim & UV")]
        [Range(0.3f, 0.98f)] public float grassSlopeThreshold = 0.90f;
        [Min(0.1f)] public float rimRockWidth = 1.35f;
        [Range(0f, 0.8f)] public float rimNoiseAmp = 0.48f;
        [Tooltip("Optional per-vertex rim exposure weight matching polygonPoints (0 = seamless grass merge, 1 = full cliff rock rim). Empty = 1 everywhere.")]
        public List<float> polygonRimWeights = new List<float>();
        [Min(0.05f)] public float uvScaleTop = 0.24f;
        [Min(0.2f)] public float textureWorldSize = 4.5f;
        public bool autoRebuildInEditor = true;

        Mesh generatedMesh;

        void OnEnable()
        {
            if (autoRebuildInEditor) Rebuild();
        }

        void OnValidate()
        {
            if (autoRebuildInEditor) Rebuild();
        }

        [ContextMenu("Rebuild Terrace Mesh")]
        public void Rebuild()
        {
            List<Vector2> baseLoop = SampleBaseLoop(out List<float> rimWeights);
            if (baseLoop.Count < 3) return;

            EnsureCounterClockwise(baseLoop, rimWeights);
            ApplyMacroNoise(baseLoop, rimWeights);
            SubdivideHighCurvatureCorners(baseLoop, rimWeights);

            Vector2[] normals2D = ComputeOutwardNormals2D(baseLoop);
            var ringPos = BuildRings(baseLoop, rimWeights, normals2D);
            Mesh mesh = AssembleContinuousMesh(baseLoop, rimWeights, normals2D, ringPos);

            var mf = GetComponent<MeshFilter>();
            if (mf) mf.sharedMesh = mesh;

            var mc = GetComponent<MeshCollider>();
            if (mc) mc.sharedMesh = mesh;
        }

        float EvaluateContinuousProfile(Vector2 p, float t, float seedOff)
        {
            switch (profileMode)
            {
                case EchoCliffProfileMode.VerticalCliff:
                    return Mathf.Pow(t, 1.8f) * (baseFlareWidth * 0.45f);
                case EchoCliffProfileMode.SteppedLedge:
                {
                    float stepped = t + 0.12f * Mathf.Sin(t * Mathf.PI * 3.0f);
                    return Mathf.Clamp01(stepped) * baseFlareWidth;
                }
                case EchoCliffProfileMode.FlaredTalus:
                    return Mathf.Pow(t, 1.55f) * baseFlareWidth;
                case EchoCliffProfileMode.GentleSlope:
                    return Mathf.SmoothStep(0f, 1f, t) * (baseFlareWidth * 1.35f);
                default:
                {
                    float blend = Mathf.PerlinNoise(p.x * 0.16f + seedOff, p.y * 0.16f + seedOff);
                    float steep = Mathf.Pow(t, 2.2f) * (baseFlareWidth * 0.42f);
                    float flared = Mathf.Pow(t, 1.45f) * (baseFlareWidth * 1.15f);
                    float shelf = (t + 0.10f * Mathf.Sin(t * Mathf.PI * 3.0f)) * baseFlareWidth;
                    return blend < 0.5f
                        ? Mathf.Lerp(steep, shelf, blend * 2f)
                        : Mathf.Lerp(shelf, flared, (blend - 0.5f) * 2f);
                }
            }
        }

        Mesh AssembleContinuousMesh(List<Vector2> topLoop, List<float> rimWeights, Vector2[] normals2D, Vector3[][] ringPos)
        {
            if (!generatedMesh)
                generatedMesh = new Mesh { name = $"{name}_TerraceMesh" };
            else
                generatedMesh.Clear();

            var verts = new List<Vector3>();
            var norms = new List<Vector3>();
            var uv0s = new List<Vector2>();
            var uv1s = new List<Vector2>();
            var colors = new List<Color>();
            var tris = new List<int>();

            int ringCount = ringPos.Length;
            int n = topLoop.Count;
            var recess = BuildRecessMask(ringPos, normals2D);
            var turf = BuildTurfMask(ringPos, rimWeights);
            Color Surface(int r, int i, float grass) => new Color(grass, recess[r, i], turf[r, i], 1f);
            float invTexSize = 1f / Mathf.Max(0.2f, textureWorldSize);
            float seedOff = (seed % 997) * 1.73f;

            // Build inset inner grass loop toward centroid (guaranteed non-self-intersecting)
            Vector2 centroid = Vector2.zero;
            for (int i = 0; i < n; i++) centroid += topLoop[i];
            centroid /= Mathf.Max(1, n);

            var innerLoop = new List<Vector2>(n);
            for (int i = 0; i < n; i++)
            {
                Vector2 p = topLoop[i];
                float rw = (rimWeights != null && i < rimWeights.Count) ? rimWeights[i] : 1f;
                float distToC = Vector2.Distance(p, centroid);
                float nVal = Mathf.PerlinNoise(p.x * 0.45f + seedOff, p.y * 0.45f + seedOff) * 2f - 1f;
                float inset = Mathf.Clamp(rimRockWidth * Mathf.Lerp(0.35f, 1f, rw) + nVal * (rimNoiseAmp * rw), 0.2f, distToC * 0.58f);
                float tIn = inset / Mathf.Max(0.01f, distToC);
                innerLoop.Add(Vector2.Lerp(p, centroid, tIn));
            }

            // Inner grass cap (grassWeight = 1.0)
            int topStart = verts.Count;
            for (int i = 0; i < n; i++)
            {
                Vector3 v = new Vector3(innerLoop[i].x, totalHeight, innerLoop[i].y);
                verts.Add(v);
                norms.Add(Vector3.up);
                uv0s.Add(new Vector2(v.x * invTexSize, v.z * invTexSize));
                uv1s.Add(new Vector2(v.x * uvScaleTop, v.z * uvScaleTop));
                colors.Add(new Color(1f, 0f, 0f, 1f));
            }
            TriangulateEarClipping(innerLoop, topStart, tris);

            // 1. Per-vertex V: each column i accumulates its own true 3D slope distance across rings
            var vCol = new float[ringCount, n];
            for (int i = 0; i < n; i++)
            {
                vCol[0, i] = 0f;
                for (int r = 1; r < ringCount; r++)
                    vCol[r, i] = vCol[r - 1, i] - Vector3.Distance(ringPos[r - 1][i], ringPos[r][i]) * invTexSize;
            }

            // The forest wall wraps once around the contour. Keep column normals
            // shared across the texture wrap, including where the grass cap joins.
            bool forest = profileMode == EchoCliffProfileMode.Composite;
            var wallNormals = forest ? BuildWallNormals(ringPos, normals2D) : null;
            var islands = forest ? new List<(int start, int count)> { (0, n) }
                : BuildCornerUvIslands(topLoop, cornerSplitAngleDeg);

            // 3. Top rim transition ring (outer lip = rock 0.0 -> inner rim = grass 1.0) + cliff side rings
            foreach (var island in islands)
            {
                var uRing = new float[ringCount, island.count + 1];
                var uInner = new float[island.count + 1];
                if (forest)
                {
                    // Use mean column width to distribute stretch between crest and foot.
                    // One integer repeat count closes the seam on every ring.
                    for (int k = 0; k < n; k++)
                    {
                        float width = 0f;
                        for (int r = 0; r < ringCount; r++)
                            width += Vector3.Distance(ringPos[r][k], ringPos[r][(k + 1) % n]);
                        uInner[k + 1] = uInner[k] + width / ringCount;
                    }
                    float scale = Mathf.Max(1, Mathf.RoundToInt(uInner[n] * invTexSize)) / Mathf.Max(.001f, uInner[n]);
                    for (int k = 0; k <= n; k++)
                    {
                        uInner[k] *= scale;
                        for (int r = 0; r < ringCount; r++) uRing[r, k] = uInner[k];
                    }
                }
                else
                {
                    float innerLen = 0f;
                    uInner[0] = 0f;
                    for (int k = 0; k < island.count; k++)
                    {
                        int i0 = (island.start + k) % n;
                        int i1 = (island.start + k + 1) % n;
                        innerLen += Vector2.Distance(innerLoop[i0], innerLoop[i1]);
                        uInner[k + 1] = innerLen * invTexSize;
                    }
                    float halfInner = (innerLen * invTexSize) * 0.5f;
                    for (int k = 0; k <= island.count; k++) uInner[k] -= halfInner;

                    for (int r = 0; r < ringCount; r++)
                    {
                        float totalLen = 0f;
                        uRing[r, 0] = 0f;
                        for (int k = 0; k < island.count; k++)
                        {
                            int i0 = (island.start + k) % n;
                            int i1 = (island.start + k + 1) % n;
                            totalLen += Vector3.Distance(ringPos[r][i0], ringPos[r][i1]);
                            uRing[r, k + 1] = totalLen * invTexSize;
                        }
                        float halfU = (totalLen * invTexSize) * 0.5f;
                        for (int k = 0; k <= island.count; k++)
                            uRing[r, k] -= halfU;
                    }
                }

                // Join the cap to the same turf mask used by the wall.
                for (int k = 0; k < island.count; k++)
                {
                    int i0 = (island.start + k) % n;
                    int i1 = (island.start + k + 1) % n;
                    Vector3 ia = new Vector3(innerLoop[i0].x, totalHeight, innerLoop[i0].y);
                    Vector3 ib = new Vector3(innerLoop[i1].x, totalHeight, innerLoop[i1].y);
                    Vector3 ob = ringPos[0][i1];
                    Vector3 oa = ringPos[0][i0];

                    float vIn0 = Vector3.Distance(ia, oa) * invTexSize;
                    float vIn1 = Vector3.Distance(ib, ob) * invTexSize;

                    int idx = verts.Count;
                    verts.Add(ia); verts.Add(ib); verts.Add(ob); verts.Add(oa);
                    norms.Add(Vector3.up); norms.Add(Vector3.up);
                    norms.Add(forest ? wallNormals[0, i1] : Vector3.up);
                    norms.Add(forest ? wallNormals[0, i0] : Vector3.up);

                    uv0s.Add(new Vector2(uInner[k], vIn0));
                    uv0s.Add(new Vector2(uInner[k + 1], vIn1));
                    uv0s.Add(new Vector2(uRing[0, k + 1], 0f));
                    uv0s.Add(new Vector2(uRing[0, k], 0f));

                    uv1s.Add(new Vector2(ia.x * uvScaleTop, ia.z * uvScaleTop));
                    uv1s.Add(new Vector2(ib.x * uvScaleTop, ib.z * uvScaleTop));
                    uv1s.Add(new Vector2(ob.x * uvScaleTop, ob.z * uvScaleTop));
                    uv1s.Add(new Vector2(oa.x * uvScaleTop, oa.z * uvScaleTop));

                    float rw0 = (rimWeights != null && i0 < rimWeights.Count) ? rimWeights[i0] : 1f;
                    float rw1 = (rimWeights != null && i1 < rimWeights.Count) ? rimWeights[i1] : 1f;
                    colors.Add(new Color(1f, 0f, 0f, 1f));
                    colors.Add(new Color(1f, 0f, 0f, 1f));
                    colors.Add(Surface(0, i1, 1f - rw1));
                    colors.Add(Surface(0, i0, 1f - rw0));

                    tris.Add(idx); tris.Add(idx + 1); tris.Add(idx + 2);
                    tris.Add(idx); tris.Add(idx + 2); tris.Add(idx + 3);
                }

                // Compute per-ring/per-column grass weights so EVERY flat shelf above a cliff drop gets a rocky outer rim
                var quadGw = new float[ringCount - 1, island.count];
                for (int r = 0; r < ringCount - 1; r++)
                {
                    for (int k = 0; k < island.count; k++)
                    {
                        int i0 = (island.start + k) % n;
                        int i1 = (island.start + k + 1) % n;
                        Vector3 fn = Vector3.Cross(ringPos[r][i1] - ringPos[r][i0], ringPos[r + 1][i0] - ringPos[r][i0]).normalized;
                        if (fn.sqrMagnitude < 0.0001f) fn = Vector3.forward;
                        float tSlope = Mathf.Clamp01((fn.y - (grassSlopeThreshold - 0.16f)) / 0.22f);
                        quadGw[r, k] = tSlope * tSlope * (3f - 2f * tSlope);
                    }
                }

                // Per-vertex grass weight: propagate a multi-ring (~1m) rocky rim inward above every steep cliff drop
                var vertGw = new float[ringCount, island.count + 1];
                for (int r = 0; r < ringCount; r++)
                {
                    for (int k = 0; k <= island.count; k++)
                    {
                        int kL = forest ? (k + n - 1) % n : Mathf.Max(0, k - 1);
                        int kR = forest ? k % n : Mathf.Min(island.count - 1, k);
                        float gAbove = r > 0 ? 0.5f * (quadGw[r - 1, kL] + quadGw[r - 1, kR]) : 0f;
                        float gBelow = r < ringCount - 1 ? 0.5f * (quadGw[r, kL] + quadGw[r, kR]) : gAbove;
                        int iVert = (island.start + k) % n;
                        float rw = (rimWeights != null && iVert < rimWeights.Count) ? rimWeights[iVert] : 1f;
                        vertGw[r, k] = r == 0 ? (1f - rw) : Mathf.Min(gAbove, gBelow);
                    }
                }

                // Multi-ring upward bleed from every steep cliff drop (quadGw < 0.45) onto gentler shelves above
                for (int k = 0; k <= island.count; k++)
                {
                    int kL = forest ? (k + n - 1) % n : Mathf.Max(0, k - 1);
                    int kR = forest ? k % n : Mathf.Min(island.count - 1, k);
                    for (int r = 1; r < ringCount - 1; r++)
                    {
                        float gBelow = 0.5f * (quadGw[r, kL] + quadGw[r, kR]);
                        if (gBelow < 0.45f)
                        {
                            vertGw[r, k] = Mathf.Min(vertGw[r, k], 0.0f);
                            if (r - 1 >= 1) vertGw[r - 1, k] = Mathf.Min(vertGw[r - 1, k], 0.18f);
                            if (r - 2 >= 1) vertGw[r - 2, k] = Mathf.Min(vertGw[r - 2, k], 0.52f);
                            if (r - 3 >= 1) vertGw[r - 3, k] = Mathf.Min(vertGw[r - 3, k], 0.84f);
                        }
                    }
                }

                // Side Cliff Rings with smooth per-vertex rim & slope-based grassWeight
                for (int r = 0; r < ringCount - 1; r++)
                {
                    for (int k = 0; k < island.count; k++)
                    {
                        int i0 = (island.start + k) % n;
                        int i1 = (island.start + k + 1) % n;
                        Vector3 a = ringPos[r][i0];
                        Vector3 b = ringPos[r][i1];
                        Vector3 c = ringPos[r + 1][i1];
                        Vector3 d = ringPos[r + 1][i0];

                        Vector3 faceNormal = Vector3.Cross(b - a, d - a).normalized;
                        if (faceNormal.sqrMagnitude < 0.0001f) faceNormal = Vector3.forward;

                        int idx = verts.Count;
                        verts.Add(a); verts.Add(b); verts.Add(c); verts.Add(d);
                        norms.Add(forest ? wallNormals[r, i0] : faceNormal);
                        norms.Add(forest ? wallNormals[r, i1] : faceNormal);
                        norms.Add(forest ? wallNormals[r + 1, i1] : faceNormal);
                        norms.Add(forest ? wallNormals[r + 1, i0] : faceNormal);

                        uv0s.Add(new Vector2(uRing[r, k], vCol[r, i0]));
                        uv0s.Add(new Vector2(uRing[r, k + 1], vCol[r, i1]));
                        uv0s.Add(new Vector2(uRing[r + 1, k + 1], vCol[r + 1, i1]));
                        uv0s.Add(new Vector2(uRing[r + 1, k], vCol[r + 1, i0]));

                        uv1s.Add(GrassUV(ringPos, normals2D, r, i0));
                        uv1s.Add(GrassUV(ringPos, normals2D, r, i1));
                        uv1s.Add(GrassUV(ringPos, normals2D, r + 1, i1));
                        uv1s.Add(GrassUV(ringPos, normals2D, r + 1, i0));

                        colors.Add(Surface(r, i0, vertGw[r, k]));
                        colors.Add(Surface(r, i1, vertGw[r, k + 1]));
                        colors.Add(Surface(r + 1, i1, vertGw[r + 1, k + 1]));
                        colors.Add(Surface(r + 1, i0, vertGw[r + 1, k]));

                        tris.Add(idx); tris.Add(idx + 1); tris.Add(idx + 2);
                        tris.Add(idx); tris.Add(idx + 2); tris.Add(idx + 3);
                    }
                }
            }

            if (verts.Count > 65535) generatedMesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
            generatedMesh.SetVertices(verts);
            generatedMesh.SetNormals(norms);
            generatedMesh.SetUVs(0, uv0s);
            generatedMesh.SetUVs(1, uv1s);
            generatedMesh.SetColors(colors);
            generatedMesh.subMeshCount = 1;
            generatedMesh.SetTriangles(tris, 0);
            generatedMesh.RecalculateBounds();
            return generatedMesh;
        }

        List<(int start, int count)> BuildCornerUvIslands(List<Vector2> loop, float splitAngleDeg)
        {
            int n = loop.Count;
            var splitIndices = new List<int>();
            for (int i = 0; i < n; i++)
            {
                Vector2 prev = loop[(i - 1 + n) % n];
                Vector2 curr = loop[i];
                Vector2 next = loop[(i + 1) % n];
                Vector2 e1 = (curr - prev).normalized;
                Vector2 e2 = (next - curr).normalized;
                float angle = Vector2.Angle(e1, e2);
                if (angle >= splitAngleDeg)
                    splitIndices.Add(i);
            }

            var islands = new List<(int start, int count)>();
            if (splitIndices.Count == 0)
            {
                // Single closed island with duplicated seam endpoint
                islands.Add((0, n));
                return islands;
            }

            // Merge splits that are too close (< 3 segments) to avoid tiny sliver islands
            var filtered = new List<int> { splitIndices[0] };
            for (int s = 1; s < splitIndices.Count; s++)
            {
                if (splitIndices[s] - filtered[filtered.Count - 1] >= 3)
                    filtered.Add(splitIndices[s]);
            }
            if (filtered.Count > 1 && (n - filtered[filtered.Count - 1] + filtered[0]) < 3)
                filtered.RemoveAt(filtered.Count - 1);

            for (int s = 0; s < filtered.Count; s++)
            {
                int a = filtered[s];
                int b = filtered[(s + 1) % filtered.Count];
                int count = b > a ? (b - a) : (n - a + b);
                if (count > 0) islands.Add((a, count));
            }
            return islands;
        }

        void SubdivideHighCurvatureCorners(List<Vector2> loop, List<float> rimWeights)
        {
            if (cornerSubdivisions <= 0 || loop.Count < 4) return;
            var refined = new List<Vector2>(loop.Count + 16);
            var refinedRim = new List<float>(loop.Count + 16);
            int n = loop.Count;
            for (int i = 0; i < n; i++)
            {
                Vector2 prev = loop[(i - 1 + n) % n];
                Vector2 curr = loop[i];
                Vector2 next = loop[(i + 1) % n];
                Vector2 e1 = (curr - prev).normalized;
                Vector2 e2 = (next - curr).normalized;
                float angle = Vector2.Angle(e1, e2);

                float rCurr = (rimWeights != null && i < rimWeights.Count) ? rimWeights[i] : 1f;
                float rNext = (rimWeights != null && ((i + 1) % n) < rimWeights.Count) ? rimWeights[(i + 1) % n] : 1f;

                refined.Add(curr);
                refinedRim.Add(rCurr);
                int segments = angle >= cornerSplitAngleDeg * .85f ? Mathf.Min(3, cornerSubdivisions + 1) : 1;
                // Give exposed walls enough samples for narrow cracks without refining hidden joins.
                if (profileMode == EchoCliffProfileMode.Composite && Mathf.Max(rCurr, rNext) > .6f)
                    segments = Mathf.Max(segments, Mathf.Min(4, Mathf.RoundToInt(Vector2.Distance(curr, next) / .19f)));
                for (int k = 1; k < segments; k++)
                {
                    float fraction = segments == 3 ? k * .33f : k / (float)segments;
                    refined.Add(Vector2.Lerp(curr, next, fraction));
                    refinedRim.Add(Mathf.Lerp(rCurr, rNext, fraction));
                }
            }
            loop.Clear();
            loop.AddRange(refined);
            if (rimWeights != null)
            {
                rimWeights.Clear();
                rimWeights.AddRange(refinedRim);
            }
        }

        List<Vector2> SampleBaseLoop(out List<float> rimWeights)
        {
            var pts = new List<Vector2>(contourSamples);
            rimWeights = new List<float>(contourSamples);
            if (preferSplineContainer)
            {
                var sc = GetComponent<SplineContainer>();
                if (sc && sc.Spline != null && sc.Spline.Count >= 3)
                {
                    for (int i = 0; i < contourSamples; i++)
                    {
                        float t = i / (float)contourSamples;
                        Vector3 p = sc.Spline.EvaluatePosition(t);
                        pts.Add(new Vector2(p.x, p.z));
                        rimWeights.Add(1f);
                    }
                    return pts;
                }
            }

            if (polygonPoints == null || polygonPoints.Count < 3) return pts;
            int edgeCount = polygonPoints.Count;
            bool hasRim = polygonRimWeights != null && polygonRimWeights.Count == edgeCount;
            float totalLen = 0f;
            for (int i = 0; i < edgeCount; i++)
                totalLen += Vector2.Distance(polygonPoints[i], polygonPoints[(i + 1) % edgeCount]);

            float step = totalLen / Mathf.Max(8, contourSamples);
            for (int i = 0; i < edgeCount; i++)
            {
                Vector2 a = polygonPoints[i];
                Vector2 b = polygonPoints[(i + 1) % edgeCount];
                float rA = hasRim ? Mathf.Clamp01(polygonRimWeights[i]) : 1f;
                float rB = hasRim ? Mathf.Clamp01(polygonRimWeights[(i + 1) % edgeCount]) : 1f;
                float d = Vector2.Distance(a, b);
                int segs = Mathf.Max(1, Mathf.RoundToInt(d / Mathf.Max(0.05f, step)));
                for (int k = 0; k < segs; k++)
                {
                    float frac = k / (float)segs;
                    pts.Add(Vector2.Lerp(a, b, frac));
                    rimWeights.Add(Mathf.Lerp(rA, rB, frac));
                }
            }
            return pts;
        }

        void ApplyMacroNoise(List<Vector2> loop, List<float> rimWeights)
        {
            if (macroNoiseAmp <= 0.0001f) return;
            Vector2[] norms = ComputeOutwardNormals2D(loop);
            float seedOff = (seed % 1000) * 1.37f;
            for (int i = 0; i < loop.Count; i++)
            {
                Vector2 p = loop[i];
                float rw = (rimWeights != null && i < rimWeights.Count) ? rimWeights[i] : 1f;
                float n = Mathf.PerlinNoise(p.x * macroNoiseFreq + seedOff, p.y * macroNoiseFreq + seedOff) * 2f - 1f;
                loop[i] = p + norms[i] * (n * macroNoiseAmp * Mathf.Lerp(0.15f, 1f, rw));
            }
        }

        static void EnsureCounterClockwise(List<Vector2> pts, List<float> rimWeights)
        {
            float area2 = 0f;
            for (int i = 0; i < pts.Count; i++)
            {
                Vector2 a = pts[i];
                Vector2 b = pts[(i + 1) % pts.Count];
                area2 += (a.x * b.y - b.x * a.y);
            }
            if (area2 < 0f)
            {
                pts.Reverse();
                if (rimWeights != null && rimWeights.Count == pts.Count)
                    rimWeights.Reverse();
            }
        }

        static Vector2[] ComputeOutwardNormals2D(List<Vector2> pts)
        {
            int n = pts.Count;
            var res = new Vector2[n];
            for (int i = 0; i < n; i++)
            {
                Vector2 prev = pts[(i - 1 + n) % n];
                Vector2 curr = pts[i];
                Vector2 next = pts[(i + 1) % n];
                Vector2 e1 = (curr - prev).normalized;
                Vector2 e2 = (next - curr).normalized;
                Vector2 n1 = new Vector2(e1.y, -e1.x);
                Vector2 n2 = new Vector2(e2.y, -e2.x);
                Vector2 avg = n1 + n2;
                res[i] = avg.sqrMagnitude > 0.0001f ? avg.normalized : n1;
            }
            return res;
        }

        static void TriangulateEarClipping(List<Vector2> pts, int baseIdx, List<int> tris)
        {
            int n = pts.Count;
            if (n < 3) return;
            var idxList = new List<int>(n);
            for (int i = 0; i < n; i++) idxList.Add(i);

            int guard = n * n;
            int iCur = 0;
            while (idxList.Count > 2 && guard-- > 0)
            {
                int count = idxList.Count;
                int a = idxList[(iCur - 1 + count) % count];
                int b = idxList[iCur % count];
                int c = idxList[(iCur + 1) % count];

                Vector2 va = pts[a], vb = pts[b], vc = pts[c];
                float cross = (vb.x - va.x) * (vc.y - va.y) - (vb.y - va.y) * (vc.x - va.x);
                if (cross > 0.00001f)
                {
                    bool containsAny = false;
                    for (int k = 0; k < count; k++)
                    {
                        int pIdx = idxList[k];
                        if (pIdx == a || pIdx == b || pIdx == c) continue;
                        if (PointInTri(pts[pIdx], va, vb, vc)) { containsAny = true; break; }
                    }
                    if (!containsAny)
                    {
                        tris.Add(baseIdx + a);
                        tris.Add(baseIdx + c);
                        tris.Add(baseIdx + b);
                        idxList.RemoveAt(iCur % count);
                        iCur = 0;
                        continue;
                    }
                }
                iCur = (iCur + 1) % count;
            }
        }

        static bool PointInTri(Vector2 p, Vector2 a, Vector2 b, Vector2 c)
        {
            float c1 = (b.x - a.x) * (p.y - a.y) - (b.y - a.y) * (p.x - a.x);
            float c2 = (c.x - b.x) * (p.y - b.y) - (c.y - b.y) * (p.x - b.x);
            float c3 = (a.x - c.x) * (p.y - c.y) - (a.y - c.y) * (p.x - c.x);
            return c1 >= 0f && c2 >= 0f && c3 >= 0f;
        }
    }
}
