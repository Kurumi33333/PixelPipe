using System.Collections.Generic;
using UnityEngine;

namespace EchoDemo
{
    public sealed partial class EchoTerraceCliff
    {
        // Keep the authored cap. Each bed has a broad face
        // and a short transition, with joints staggered along the closed perimeter.
        Vector3[][] BuildRings(List<Vector2> loop, List<float> weights, Vector2[] outward)
        {
            int n = loop.Count;
            var rings = new Vector3[verticalRings + 1][];
            for (int r = 0; r <= verticalRings; r++) rings[r] = new Vector3[n];
            var arc = new float[n + 1];
            for (int i = 0; i < n; i++)
                arc[i + 1] = arc[i] + Vector2.Distance(loop[i], loop[(i + 1) % n]);

            float seedOff = (seed % 997) * 1.73f;
            int beds = Mathf.Clamp(Mathf.RoundToInt(totalHeight * strataFrequency / 2.7f), 2, verticalRings / 3);
            float height = totalHeight / beds;
            int blocks = Mathf.Max(3, Mathf.RoundToInt(arc[n] / Mathf.Clamp(height * 2.4f, 1.1f, 2.4f)));
            float ringStep = totalHeight / verticalRings;
            for (int i = 0; i < n; i++)
            {
                Vector2 p = loop[i];
                float rim = weights[i];
                float scale = Mathf.Lerp(.18f, 1f, rim);
                float u = arc[i] / Mathf.Max(.001f, arc[n]);
                float warp = Mathf.PerlinNoise(p.x * .39f + seedOff, p.y * .39f) - .5f;
                float exposure = profileMode == EchoCliffProfileMode.GentleSlope ? 0f : rim;
                float skirt = Mathf.InverseLerp(.4f, .85f, baseFlareWidth / totalHeight) * exposure;
                float large = BlockValue(u, Mathf.Max(2, blocks / 2), 0, warp);
                if (profileMode == EchoCliffProfileMode.Composite)
                {
                    BuildRockColumn(rings, i, p, outward[i], rim, u, blocks, large, warp, height, seedOff, arc[n]);
                    continue;
                }
                // Low rim weights mark junctions with walkable ground. Fade the
                // whole cross-section there, including the underside and tread.
                float reveal = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(.84f, .99f, exposure))
                    * Mathf.Clamp01(strataRidgeAmp / (.15f * height));
                float joint = BlockValue(u, blocks, 0, warp);
                float lip = Mathf.Min(.54f, height * .86f, strataRidgeAmp * 3f)
                    * Mathf.Clamp(.84f + .36f * joint + .24f * large + .3f * warp, .32f, 1.28f)
                    * (1f - .52f * skirt);
                float shelf = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(.25f, .76f,
                    Mathf.PerlinNoise(p.x * .45f, p.y * .45f + seedOff)));
                for (int r = 0; r <= verticalRings; r++)
                {
                    float t = r / (float)verticalRings;
                    float radial = EvaluateContinuousProfile(p, t, seedOff);
                    // Wide talus feet should spread near the ground, not halfway up a stair.
                    float taper = 1f - skirt * (1f - t * t) * .86f;
                    float y = totalHeight * (1f - t);
                    if (r == 0) y -= (1f - rim) * .04f;
                    else if (r < verticalRings)
                    {
                        float band = t * beds;
                        int bed = Mathf.FloorToInt(band);
                        float phase = band - bed;
                        float edge = Mathf.Min(phase, 1f - phase);
                        float shoulder = Mathf.Clamp01(edge * verticalRings / beds);
                        float envelope = Mathf.Min(1f, Mathf.Min(r, verticalRings - r) * .8f);
                        float block = BlockValue(u, blocks, bed, warp);
                        float ridge = strataRidgeAmp * (shoulder - .48f + .56f * large);
                        float cut = erosionNotchAmp * (.72f * block + .18f * warp);
                        float step = (bed + .5f) / beds;
                        float face = EvaluateContinuousProfile(p, step, seedOff);
                        float blend = Mathf.Clamp01(strataRidgeAmp / height * 2f) * shoulder;
                        float offset = Mathf.Lerp(radial, face, blend) - radial + ridge + cut;
                        radial += exposure * envelope * Mathf.Clamp(offset, -.53f * height, .53f * height);
                        y += ringStep * exposure * (.44f * warp + .13f * large);
                    }
                    float distance = Mathf.Max(0f, radial) * scale * taper;
                    if (reveal > 0 && r > 0 && r < verticalRings)
                    {
                        float target = distance;
                        if (r == 1)
                        {
                            y = Mathf.Lerp(y, rings[0][i].y - ringStep * .22f, reveal);
                            target = lip;
                        }
                        else if (r == 2) target = lip * .94f;
                        else if (r == 3) target = -.34f * lip;
                        else if (r == 4) target = -.21f * lip;
                        else if (verticalRings >= 12)
                        {
                            // A second, interrupted bench with independently offset joints.
                            int row = r - Mathf.RoundToInt(verticalRings * .48f);
                            float reach = row switch { -1 => .22f, 0 => .70f, 1 => .63f, 2 => -.12f, _ => 0f };
                            target += lip * shelf * reach;
                        }
                        distance = Mathf.Lerp(distance, target, reveal);
                    }
                    var q = p + outward[i] * distance;
                    rings[r][i] = new Vector3(q.x, y, q.y);
                }
            }
            // Adjacent outward normals can converge at a concave corner. Retain
            // edge order even on the widest ring so a wall cannot fold back there.
            for (int r = 1; r <= verticalRings; r++) PreserveEdgeOrder(loop, rings[r]);
            return rings;
        }

        // Forest cliffs are load-bearing columns. Hold each joint down the wall,
        // then step out at different heights so there is no continuous waist.
        void BuildRockColumn(Vector3[][] rings, int i, Vector2 p, Vector2 normal, float rim,
            float u, int blocks, float large, float warp, float bedHeight, float seedOff, float perimeter)
        {
            // Shift each boundary independently on a closed loop. A shared boundary
            // defines both the change in face relief and the groove between faces.
            int count = blocks * 2;
            float x = u * count;
            int cell = Mathf.FloorToInt(x + .5f);
            float boundary = cell + .36f * BlockValue((cell + .5f) / count, count, 4, 0);
            float across = (x - boundary) * perimeter / count;
            float joint = BlockValue((cell + (across < 0 ? -.5f : .5f)) / count, count, 1, 0);
            float drift = BlockValue((cell + .5f) / count, count, 5, 0);
            float width = .17f + .045f * drift;
            float cut = Mathf.Min(.22f, erosionNotchAmp) * rim;
            float split = BlockValue(u, blocks, 2, warp);
            float foot = EvaluateContinuousProfile(p, 1f, seedOff) * Mathf.Lerp(.18f, 1f, rim);
            float support = Mathf.Clamp01(.42f + .42f * large + .57f * joint + .22f * warp);
            float face = Mathf.Min(foot * .65f, bedHeight * .58f) * support;
            float step = Mathf.Lerp(.24f, .65f, .5f + .5f * large);
            float ledge = Mathf.Min(foot * .74f, bedHeight * .85f) * Mathf.Clamp01(.64f + split * .83f);
            ledge = Mathf.Min(ledge, foot - face);
            float lip = Mathf.Min(.18f, strataRidgeAmp, bedHeight * .28f)
                * Mathf.SmoothStep(0, 1, Mathf.InverseLerp(-.28f, .7f, split + warp)) * rim;
            for (int r = 0; r <= verticalRings; r++)
            {
                float t = r / (float)verticalRings;
                float bench = Mathf.SmoothStep(0, 1, Mathf.InverseLerp(step - .026f, step + .026f, t));
                float talus = Mathf.SmoothStep(0, 1, Mathf.InverseLerp(.60f + .10f * split, 1f, t));
                float bevel = r == 0 ? 0 : r == 1 ? .88f : 1f;
                float radius = Mathf.Lerp(face * bevel + ledge * bench, foot, talus);
                // A short sod edge sits directly on stone. Recess the actual
                // fracture only, without cutting a groove around the entire rock.
                if (r > 0)
                {
                    float belowCrest = (r - 1) * totalHeight / verticalRings;
                    radius += lip * Mathf.Clamp01(1f - belowCrest / Mathf.Min(.55f, totalHeight * .49f));
                }
                float fracture = Mathf.Clamp01(1f - Mathf.Abs(t - step) * verticalRings);
                radius -= Mathf.Min(radius * .42f, erosionNotchAmp * .38f) * fracture * rim;
                float seam = 1f - Mathf.SmoothStep(0f, 1f, Mathf.Abs(across + drift * (t - .38f) * .13f) / width);
                float end = Mathf.InverseLerp(.54f + drift * .22f, 1f, t);
                float depth = Mathf.Clamp01(r * .7f) * (1f - Mathf.SmoothStep(0f, 1f, end));
                radius -= cut * seam * depth;
                float y = totalHeight * (1f - t);
                if (r == 0) y -= (1f - rim) * .04f;
                else if (r < verticalRings)
                {
                    float lift = r == 1 ? .52f : .28f * warp + .14f * large;
                    y += totalHeight / verticalRings * rim * lift;
                }
                var q = p + normal * radius;
                rings[r][i] = new Vector3(q.x, y, q.y);
            }
        }

        static void PreserveEdgeOrder(List<Vector2> loop, Vector3[] ring)
        {
            for (int pass = 0; pass < 4; pass++)
            {
                bool changed = false;
                for (int i = 0; i < ring.Length; i++)
                {
                    int j = (i + 1) % ring.Length;
                    var edge = loop[j] - loop[i];
                    float length = edge.magnitude;
                    if (length < .0001f) continue;
                    var axis = new Vector3(edge.x, 0, edge.y) / length;
                    float deficit = length * .52f - Vector3.Dot(ring[j] - ring[i], axis);
                    var cross = new Vector3(-axis.z, 0, axis.x);
                    float shear = Vector3.Dot(ring[j] - ring[i], cross);
                    float limit = length * .62f;
                    var correction = axis * Mathf.Max(0, deficit)
                        + cross * (Mathf.Clamp(shear, -limit, limit) - shear);
                    if (correction.sqrMagnitude < 1e-8f) continue;
                    ring[i] -= correction * .5f;
                    ring[j] += correction * .5f;
                    changed = true;
                }
                if (!changed) break;
            }
        }

        // Accumulate by ring and column before UV duplication. The two
        // diagonals account for both triangles of each non-planar quad.
        static Vector3[,] BuildWallNormals(Vector3[][] rings, Vector2[] outward)
        {
            int n = outward.Length;
            var normals = new Vector3[rings.Length, n];
            for (int i = 0; i < n; i++) normals[0, i] = Vector3.up * 2f;
            for (int r = 0; r + 1 < rings.Length; r++)
            for (int i = 0; i < n; i++)
            {
                int j = (i + 1) % n;
                Vector3 normal = Vector3.Cross(rings[r+1][j] - rings[r][i],
                    rings[r+1][i] - rings[r][j]).normalized;
                normals[r, i] += normal;
                normals[r, j] += normal;
                normals[r+1, i] += normal;
                normals[r+1, j] += normal;
            }
            for (int r = 0; r < rings.Length; r++)
            for (int i = 0; i < n; i++)
            {
                var sum = normals[r, i];
                normals[r, i] = sum.sqrMagnitude > 1e-6f ? sum.normalized
                    : new Vector3(outward[i].x, 0, outward[i].y);
            }
            return normals;
        }

        // Measure the horizon above each wall vertex, plus the two neighbours
        // facing into a vertical joint. Calculate before UV seams split vertices.
        static float[,] BuildRecessMask(Vector3[][] rings, Vector2[] outward)
        {
            int count = outward.Length;
            var mask = new float[rings.Length, count];
            for (int r = 1; r < rings.Length; r++)
            for (int i = 0; i < count; i++)
            {
                Vector3 p = rings[r][i];
                Vector3 axis = new Vector3(outward[i].x, 0, outward[i].y);
                float cover = 0f;
                for (int j = r - 1; j >= 0; j--)
                {
                    Vector3 delta = rings[j][i] - p;
                    if (delta.y > 1.2f) break;
                    float reach = Vector3.Dot(delta, axis);
                    if (reach <= 0f) continue;
                    float angle = reach / Mathf.Sqrt(reach * reach + delta.y * delta.y + .0036f);
                    cover = Mathf.Max(cover, angle * (1f - delta.y / 1.2f));
                }

                Vector3 left = rings[r][(i + count - 1) % count] - p;
                Vector3 right = rings[r][(i + 1) % count] - p;
                float fold = Vector3.Dot(left.normalized + right.normalized, axis);
                float joint = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(.12f, .92f, fold));
                mask[r, i] = Mathf.Clamp01(cover + (1f - cover) * joint * .56f);
            }
            return mask;
        }

        // Vertex B carries the turf edge across UV islands. Measure the drop in metres.
        float[,] BuildTurfMask(Vector3[][] rings, List<float> weights)
        {
            var turf = new float[rings.Length, weights.Count];
            float offset = (seed % 997) * .41f;
            for (int i = 0; i < weights.Count; i++)
            {
                Vector3 p = rings[0][i];
                float broad = Mathf.PerlinNoise(p.x * .51f + offset, p.z * .51f);
                float tuft = Mathf.PerlinNoise(p.x * 1.76f, p.z * 1.76f + offset);
                float cover = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(.24f, .56f, broad * .72f + tuft * .28f));
                float edge = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(.83f, .99f, weights[i]));
                if (profileMode == EchoCliffProfileMode.Composite)
                {
                    float hang = Mathf.Min(totalHeight * .38f, .07f + cover * (.10f + .44f * tuft));
                    turf[0, i] = edge * Mathf.Min(1f, cover + .26f);
                    for (int r = 1; r < rings.Length; r++)
                    {
                        float below = rings[1][i].y - rings[r][i].y;
                        if (below > hang + .12f) break;
                        turf[r, i] = edge * cover * Mathf.Clamp01(.5f + (hang - below) / .23f);
                    }
                    continue;
                }
                float depth = rings[1][i].y - rings[2][i].y;
                float drop = Mathf.Lerp(.045f, .28f, tuft) * cover;
                turf[0, i] = edge * Mathf.Min(1f, cover + .23f);
                turf[1, i] = edge * cover;
                turf[2, i] = edge * Mathf.Clamp01(.5f + (drop - depth) * 3.8f) * cover;
            }
            return turf;
        }

        Vector2 GrassUV(Vector3[][] rings, Vector2[] outward, int r, int i)
        {
            var v = rings[r][i];
            if (r < 2 || (r > 2 && profileMode != EchoCliffProfileMode.Composite)) return new Vector2(v.x, v.z) * uvScaleTop;
            // Unroll the near-vertical lip from the crest. A flat XZ projection
            // would smear a single texture row down the full height of the sod.
            var crest = rings[1][i];
            return (new Vector2(crest.x, crest.z) + outward[i] * Vector3.Distance(crest, v)) * uvScaleTop;
        }

        float BlockValue(float u, int count, int bed, float warp)
        {
            // Integer period keeps the last and first edges in the same joint field.
            int cell = Mathf.FloorToInt(Mathf.Repeat(u * count + bed * .47f + warp * .52f, count));
            uint key = unchecked((uint)(cell * 73856093 ^ bed * 19349663 ^ seed * 83492791));
            key = unchecked((key ^ (key >> 16)) * 0x7feb352du);
            key = unchecked((key ^ (key >> 15)) * 0x846ca68bu);
            return ((key ^ (key >> 16)) & 65535u) / 32767.5f - 1f;
        }
    }
}
