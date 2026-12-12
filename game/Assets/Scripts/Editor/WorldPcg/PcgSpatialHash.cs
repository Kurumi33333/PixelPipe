using System.Collections.Generic;
using UnityEngine;

namespace EchoDemo.Editor.WorldPcg
{
    /// <summary>2D Spatial Hash with exact 2D OBB (SAT) overlap queries for collision-free asset placement.</summary>
    public class PcgSpatialHash
    {
        public struct Footprint
        {
            public string id;
            public string layer;
            public Vector2 center;
            public Vector2 halfExtents;
            public float yawDeg;
            public float radius;
            public bool isSolidStructure;
        }

        readonly float cellSize;
        readonly Dictionary<long, List<int>> cells = new Dictionary<long, List<int>>();
        readonly List<Footprint> items = new List<Footprint>();

        public IReadOnlyList<Footprint> Items => items;

        public PcgSpatialHash(float cellSize = 4f)
        {
            this.cellSize = Mathf.Max(1f, cellSize);
        }

        public void Insert(Footprint fp)
        {
            int idx = items.Count;
            if (fp.radius <= 0f)
                fp.radius = fp.halfExtents.magnitude;
            items.Add(fp);

            GetCellBounds(fp.center, fp.radius, out int x0, out int z0, out int x1, out int z1);
            for (int cz = z0; cz <= z1; cz++)
            for (int cx = x0; cx <= x1; cx++)
            {
                long key = Pack(cx, cz);
                if (!cells.TryGetValue(key, out var list))
                {
                    list = new List<int>(4);
                    cells[key] = list;
                }
                list.Add(idx);
            }
        }

        public bool OverlapsAny(Vector2 center, Vector2 halfExtents, float yawDeg, float extraMargin = 0f, string ignoreLayer = null)
        {
            var probe = new Footprint
            {
                center = center,
                halfExtents = halfExtents + new Vector2(extraMargin, extraMargin),
                yawDeg = yawDeg,
                radius = (halfExtents + new Vector2(extraMargin, extraMargin)).magnitude
            };

            GetCellBounds(probe.center, probe.radius, out int x0, out int z0, out int x1, out int z1);
            var visited = new HashSet<int>();

            for (int cz = z0; cz <= z1; cz++)
            for (int cx = x0; cx <= x1; cx++)
            {
                if (!cells.TryGetValue(Pack(cx, cz), out var list)) continue;
                for (int i = 0; i < list.Count; i++)
                {
                    int idx = list[i];
                    if (!visited.Add(idx)) continue;
                    var other = items[idx];
                    if (!string.IsNullOrEmpty(ignoreLayer) && other.layer == ignoreLayer) continue;

                    float sumR = probe.radius + other.radius;
                    if ((probe.center - other.center).sqrMagnitude > sumR * sumR) continue;
                    if (ObbOverlap2D(probe, other)) return true;
                }
            }
            return false;
        }

        public bool OverlapsStructures(Vector2 pointXZ, float radius)
        {
            GetCellBounds(pointXZ, radius + 1f, out int x0, out int z0, out int x1, out int z1);
            for (int cz = z0; cz <= z1; cz++)
            for (int cx = x0; cx <= x1; cx++)
            {
                if (!cells.TryGetValue(Pack(cx, cz), out var list)) continue;
                for (int i = 0; i < list.Count; i++)
                {
                    var other = items[list[i]];
                    if (!other.isSolidStructure) continue;
                    var probe = new Footprint
                    {
                        center = pointXZ,
                        halfExtents = new Vector2(radius, radius),
                        yawDeg = 0f,
                        radius = radius * 1.415f
                    };
                    if (ObbOverlap2D(probe, other)) return true;
                }
            }
            return false;
        }

        void GetCellBounds(Vector2 c, float r, out int x0, out int z0, out int x1, out int z1)
        {
            x0 = Mathf.FloorToInt((c.x - r) / cellSize);
            z0 = Mathf.FloorToInt((c.y - r) / cellSize);
            x1 = Mathf.FloorToInt((c.x + r) / cellSize);
            z1 = Mathf.FloorToInt((c.y + r) / cellSize);
        }

        static long Pack(int x, int z) => ((long)x << 32) ^ (uint)z;

        /// <summary>2D Separating Axis Theorem check for two oriented bounding boxes in XZ plane.</summary>
        public static bool ObbOverlap2D(in Footprint a, in Footprint b)
        {
            GetAxes(a.yawDeg, out Vector2 ax0, out Vector2 ax1);
            GetAxes(b.yawDeg, out Vector2 bx0, out Vector2 bx1);
            Vector2 d = b.center - a.center;

            return !SeparatedOnAxis(ax0, d, ax0, ax1, a.halfExtents, bx0, bx1, b.halfExtents)
                && !SeparatedOnAxis(ax1, d, ax0, ax1, a.halfExtents, bx0, bx1, b.halfExtents)
                && !SeparatedOnAxis(bx0, d, ax0, ax1, a.halfExtents, bx0, bx1, b.halfExtents)
                && !SeparatedOnAxis(bx1, d, ax0, ax1, a.halfExtents, bx0, bx1, b.halfExtents);
        }

        static void GetAxes(float yawDeg, out Vector2 right, out Vector2 forward)
        {
            float rad = -yawDeg * Mathf.Deg2Rad;
            float c = Mathf.Cos(rad);
            float s = Mathf.Sin(rad);
            right = new Vector2(c, s);
            forward = new Vector2(-s, c);
        }

        static bool SeparatedOnAxis(
            Vector2 axis,
            Vector2 d,
            Vector2 ax0, Vector2 ax1, Vector2 aHalf,
            Vector2 bx0, Vector2 bx1, Vector2 bHalf)
        {
            float dist = Mathf.Abs(Vector2.Dot(d, axis));
            float projA = Mathf.Abs(Vector2.Dot(ax0, axis)) * aHalf.x + Mathf.Abs(Vector2.Dot(ax1, axis)) * aHalf.y;
            float projB = Mathf.Abs(Vector2.Dot(bx0, axis)) * bHalf.x + Mathf.Abs(Vector2.Dot(bx1, axis)) * bHalf.y;
            return dist > projA + projB;
        }
    }
}
