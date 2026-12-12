using System;
using System.Collections.Generic;
using UnityEngine;

namespace EchoDemo.Editor.WorldPcg
{
    /// <summary>2D spatial data masks (height, slope, biome, road/river distance, exclusion, density)
    /// guiding hierarchical placement and P(x,z) = B * D * S * E * N evaluation.</summary>
    public class PcgMasks
    {
        public readonly int resolution;
        public readonly float mapSize;
        public readonly float halfSize;
        public readonly float cellSize;

        public readonly float[,] height;
        public readonly float[,] slopeDeg;
        public readonly float[,] roadDist;
        public readonly float[,] riverDist;
        public readonly float[,] exclusion; // 1 = open, 0 = forbidden
        public readonly float[,] density;
        public readonly string[,] biome;

        public PcgMasks(float mapSize, int resolution = 256)
        {
            this.mapSize = mapSize;
            this.halfSize = mapSize * 0.5f;
            this.resolution = resolution;
            this.cellSize = mapSize / (resolution - 1);

            height = new float[resolution, resolution];
            slopeDeg = new float[resolution, resolution];
            roadDist = new float[resolution, resolution];
            riverDist = new float[resolution, resolution];
            exclusion = new float[resolution, resolution];
            density = new float[resolution, resolution];
            biome = new string[resolution, resolution];

            for (int z = 0; z < resolution; z++)
            for (int x = 0; x < resolution; x++)
            {
                roadDist[z, x] = 999f;
                riverDist[z, x] = 999f;
                exclusion[z, x] = 1f;
                density[z, x] = 0.8f;
                biome[z, x] = "forest";
            }
        }

        public Vector2 GridToWorld(int gx, int gz)
        {
            return new Vector2(-halfSize + gx * cellSize, -halfSize + gz * cellSize);
        }

        public void WorldToGrid(float wx, float wz, out int gx, out int gz)
        {
            float u = Mathf.Clamp01((wx + halfSize) / mapSize);
            float v = Mathf.Clamp01((wz + halfSize) / mapSize);
            gx = Mathf.Clamp(Mathf.RoundToInt(u * (resolution - 1)), 0, resolution - 1);
            gz = Mathf.Clamp(Mathf.RoundToInt(v * (resolution - 1)), 0, resolution - 1);
        }

        public float SampleBilinear(float[,] grid, float wx, float wz)
        {
            float fx = Mathf.Clamp((wx + halfSize) / cellSize, 0f, resolution - 1.001f);
            float fz = Mathf.Clamp((wz + halfSize) / cellSize, 0f, resolution - 1.001f);
            int x0 = (int)fx;
            int z0 = (int)fz;
            int x1 = Mathf.Min(x0 + 1, resolution - 1);
            int z1 = Mathf.Min(z0 + 1, resolution - 1);
            float tx = fx - x0;
            float tz = fz - z0;

            float a = Mathf.Lerp(grid[z0, x0], grid[z0, x1], tx);
            float b = Mathf.Lerp(grid[z1, x0], grid[z1, x1], tx);
            return Mathf.Lerp(a, b, tz);
        }

        public float SampleHeight(float wx, float wz) => SampleBilinear(height, wx, wz);
        public float SampleSlope(float wx, float wz) => SampleBilinear(slopeDeg, wx, wz);
        public float SampleRoadDist(float wx, float wz) => SampleBilinear(roadDist, wx, wz);
        public float SampleRiverDist(float wx, float wz) => SampleBilinear(riverDist, wx, wz);

        public float SampleExclusion(float wx, float wz)
        {
            WorldToGrid(wx, wz, out int gx, out int gz);
            return exclusion[gz, gx];
        }

        public string SampleBiome(float wx, float wz)
        {
            WorldToGrid(wx, wz, out int gx, out int gz);
            return biome[gz, gx] ?? "forest";
        }

        public void MarkCircleExclusion(float cx, float cz, float innerRadius, float fadeRadius)
        {
            int rCells = Mathf.CeilToInt(fadeRadius / cellSize) + 1;
            WorldToGrid(cx, cz, out int cgx, out int cgz);

            int xMin = Mathf.Max(0, cgx - rCells);
            int xMax = Mathf.Min(resolution - 1, cgx + rCells);
            int zMin = Mathf.Max(0, cgz - rCells);
            int zMax = Mathf.Min(resolution - 1, cgz + rCells);

            for (int gz = zMin; gz <= zMax; gz++)
            for (int gx = xMin; gx <= xMax; gx++)
            {
                Vector2 wp = GridToWorld(gx, gz);
                float d = Vector2.Distance(wp, new Vector2(cx, cz));
                if (d <= innerRadius)
                {
                    exclusion[gz, gx] = 0f;
                }
                else if (d < fadeRadius)
                {
                    float t = Mathf.InverseLerp(innerRadius, fadeRadius, d);
                    exclusion[gz, gx] = Mathf.Min(exclusion[gz, gx], t);
                }
            }
        }

        public void MarkCapsuleExclusion(Vector2 a, Vector2 b, float innerRadius, float fadeRadius)
        {
            float minX = Mathf.Min(a.x, b.x) - fadeRadius;
            float maxX = Mathf.Max(a.x, b.x) + fadeRadius;
            float minZ = Mathf.Min(a.y, b.y) - fadeRadius;
            float maxZ = Mathf.Max(a.y, b.y) + fadeRadius;

            WorldToGrid(minX, minZ, out int xMin, out int zMin);
            WorldToGrid(maxX, maxZ, out int xMax, out int zMax);

            for (int gz = zMin; gz <= zMax; gz++)
            for (int gx = xMin; gx <= xMax; gx++)
            {
                Vector2 wp = GridToWorld(gx, gz);
                float d = DistancePointToSegment(wp, a, b);
                if (d <= innerRadius)
                    exclusion[gz, gx] = 0f;
                else if (d < fadeRadius)
                    exclusion[gz, gx] = Mathf.Min(exclusion[gz, gx], Mathf.InverseLerp(innerRadius, fadeRadius, d));
            }
        }

        public void MarkObbExclusion(Vector2 center, Vector2 halfExtents, float yawDeg, float margin)
        {
            float maxR = halfExtents.magnitude + margin;
            WorldToGrid(center.x - maxR, center.y - maxR, out int xMin, out int zMin);
            WorldToGrid(center.x + maxR, center.y + maxR, out int xMax, out int zMax);

            float rad = -yawDeg * Mathf.Deg2Rad;
            float c = Mathf.Cos(rad);
            float s = Mathf.Sin(rad);

            for (int gz = zMin; gz <= zMax; gz++)
            for (int gx = xMin; gx <= xMax; gx++)
            {
                Vector2 rel = GridToWorld(gx, gz) - center;
                float lx = rel.x * c - rel.y * s;
                float lz = rel.x * s + rel.y * c;

                float dx = Mathf.Abs(lx) - halfExtents.x;
                float dz = Mathf.Abs(lz) - halfExtents.y;
                float outside = Mathf.Max(dx, dz);
                if (outside <= 0f)
                {
                    exclusion[gz, gx] = 0f;
                }
                else if (outside < margin)
                {
                    exclusion[gz, gx] = Mathf.Min(exclusion[gz, gx], outside / margin);
                }
            }
        }

        /// <summary>Evaluates P(x,z) = B * D * S * E * N normalized to [0, 1].</summary>
        public float EvaluatePlacementProbability(
            float wx,
            float wz,
            PcgAssetEntry asset,
            PcgScatterZoneSpec zone,
            int seed)
        {
            // Hard boundary margin inside map edges
            float edgeMargin = 4f;
            if (Mathf.Abs(wx) > halfSize - edgeMargin || Mathf.Abs(wz) > halfSize - edgeMargin)
                return 0f;

            string cellBiome = SampleBiome(wx, wz);
            if (!asset.SupportsBiome(cellBiome)) return 0f;
            if (asset.HasTag("lowpoly_egg") || asset.HasTag("toy_tree")) return 0f;
            if (cellBiome == "village")
            {
                if (asset.category == "tree" || asset.category == "rock" || asset.HasTag("bush"))
                    return 0f;
                // Keep village interior uncluttered: sparse flowers/grass only near margins
                if (asset.category == "foliage" && SampleRoadDist(wx, wz) < 5.5f)
                    return 0f;
            }
            float b = (zone.biome == "any" || string.Equals(zone.biome, cellBiome, StringComparison.OrdinalIgnoreCase)) ? 1f : 0.25f;

            float d = Mathf.Clamp01(SampleBilinear(density, wx, wz) * zone.density);

            float slope = SampleSlope(wx, wz);
            float maxSlope = Mathf.Min(asset.maxSlope, zone.maxSlope);
            if (slope > maxSlope) return 0f;
            float s = 1f - Mathf.Clamp01(slope / Mathf.Max(1f, maxSlope)) * 0.45f;

            float e = SampleExclusion(wx, wz);
            if (SampleRoadDist(wx, wz) < zone.minRoadDist) return 0f;
            if (SampleRiverDist(wx, wz) < zone.minRiverDist) return 0f;
            if (e <= 0.05f) return 0f;

            float n = Mathf.PerlinNoise((wx + 317.3f + seed * 0.13f) * 0.055f, (wz + 193.7f) * 0.055f);
            n = Mathf.Lerp(0.35f, 1.0f, n);

            return Mathf.Clamp01(b * d * s * e * n);
        }

        public static float DistancePointToSegment(Vector2 p, Vector2 a, Vector2 b)
        {
            Vector2 ab = b - a;
            float lenSq = ab.sqrMagnitude;
            if (lenSq < 1e-6f) return Vector2.Distance(p, a);
            float t = Mathf.Clamp01(Vector2.Dot(p - a, ab) / lenSq);
            return Vector2.Distance(p, a + ab * t);
        }
    }
}
