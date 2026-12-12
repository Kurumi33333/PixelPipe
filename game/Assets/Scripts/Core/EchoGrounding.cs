using System.Collections.Generic;
using UnityEngine;

namespace EchoDemo
{
    /// <summary>Shared contact measurement for ground-standing mesh models. The lowest mesh band, rather than the
    /// transform pivot or the full canopy/roof bounds, defines the footprint. Only positive air gaps are removed:
    /// foundations and root skirts that already extend below ground are never lifted.</summary>
    public static class EchoGrounding
    {
        public const float DefaultTolerance = 0.04f;
        const float ContactEmbed = 0.015f;

        struct MeshBase
        {
            public Bounds bounds;
        }

        static readonly Dictionary<Mesh, MeshBase> Cache = new Dictionary<Mesh, MeshBase>();

        static MeshBase MeasureMesh(Mesh mesh)
        {
            if (Cache.TryGetValue(mesh, out var cached)) return cached;

            Bounds bottom = mesh.bounds;
            if (mesh.isReadable)
            {
                var vertices = mesh.vertices;
                if (vertices.Length > 0)
                {
                    float minY = float.MaxValue, maxY = float.MinValue;
                    for (int i = 0; i < vertices.Length; i++)
                    {
                        minY = Mathf.Min(minY, vertices[i].y);
                        maxY = Mathf.Max(maxY, vertices[i].y);
                    }

                    // Eaves and crowns do not enlarge the support footprint. Include the wall/base band instead.
                    float cut = minY + Mathf.Clamp((maxY - minY) * 0.12f, 0.08f, 0.65f);
                    bool any = false;
                    for (int i = 0; i < vertices.Length; i++)
                    {
                        if (vertices[i].y > cut) continue;
                        if (!any) { bottom = new Bounds(vertices[i], Vector3.zero); any = true; }
                        else bottom.Encapsulate(vertices[i]);
                    }
                }
            }

            cached = new MeshBase { bounds = bottom };
            Cache[mesh] = cached;
            return cached;
        }

        static void EncapsulatePoint(ref Bounds bounds, ref bool any, Vector3 point)
        {
            if (!any) { bounds = new Bounds(point, Vector3.zero); any = true; }
            else bounds.Encapsulate(point);
        }

        /// <summary>Returns the base footprint in the candidate's local space.</summary>
        public static bool TryGetBaseBounds(Transform root, out Bounds baseBounds)
        {
            baseBounds = default;
            bool any = false;
            if (!root || !root.gameObject.activeInHierarchy) return false;

            var filters = root.GetComponentsInChildren<MeshFilter>(true);
            for (int f = 0; f < filters.Length; f++)
            {
                var filter = filters[f];
                if (!filter || !filter.gameObject.activeInHierarchy || !filter.GetComponent<MeshRenderer>()) continue;
                var mesh = filter.sharedMesh;
                if (!mesh) continue;

                var b = MeasureMesh(mesh).bounds;
                for (int i = 0; i < 8; i++)
                {
                    var corner = b.center + Vector3.Scale(b.extents, new Vector3(
                        (i & 1) == 0 ? -1f : 1f,
                        (i & 2) == 0 ? -1f : 1f,
                        (i & 4) == 0 ? -1f : 1f));
                    var point = root.InverseTransformPoint(filter.transform.TransformPoint(corner));
                    EncapsulatePoint(ref baseBounds, ref any, point);
                }
            }
            return any;
        }

        /// <summary>Measures the worst air gap at the centre, corners and side midpoints of the real base.</summary>
        public static bool TryGetAirGap(Transform root, out float gap)
        {
            gap = 0f;
            if (!TryGetBaseBounds(root, out var b)) return false;

            for (int iz = 0; iz < 3; iz++)
                for (int ix = 0; ix < 3; ix++)
                {
                    float x = ix == 0 ? b.min.x : ix == 2 ? b.max.x : b.center.x;
                    float z = iz == 0 ? b.min.z : iz == 2 ? b.max.z : b.center.z;
                    var bottom = root.TransformPoint(new Vector3(x, b.min.y, z));
                    gap = Mathf.Max(gap, bottom.y - EchoTerrain.Height(bottom.x, bottom.z));
                }
            return true;
        }

        /// <summary>Lowers a complete model hierarchy by its worst measured air gap. Returns the downward correction.</summary>
        public static float GroundIfFloating(Transform root, float tolerance = DefaultTolerance)
        {
            if (!TryGetAirGap(root, out float gap) || gap <= tolerance) return 0f;
            float drop = gap + ContactEmbed;
            root.position += Vector3.down * drop;
            return drop;
        }
    }
}
