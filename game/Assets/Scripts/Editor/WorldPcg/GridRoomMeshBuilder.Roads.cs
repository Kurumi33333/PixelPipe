using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace EchoDemo.Editor.WorldPcg
{
    public static partial class GridRoomMeshBuilder
    {
        struct RoadSample
        {
            public Vector2 pos;
            public Vector2 fwd;
            public float arcLen;
            public float halfWidth;
        }

        // Control points are world X, Z and half width. The fork shares a single
        // junction with the main trail; the two portal approaches stay fixed.
        static readonly Vector3 Junction = new Vector3(-1.55f, 10.65f, 1.72f);
        static readonly List<RoadSample> Trail = BuildRoadPolyline(new[]
        {
            new Vector3(-10.2f, -2f, 1.25f),
            new Vector3(-10f,  .8f, 1.32f),
            new Vector3(-7.4f, 2.7f, 1.45f),
            new Vector3(-2.4f, 4.1f, 1.63f),
            new Vector3(-.6f,  6.3f, 1.55f),
            new Vector3(-1.35f, 8.8f, 1.40f),
            Junction,
            new Vector3(1.4f, 12.45f, 1.32f),
            new Vector3(4.1f, 12.35f, 1.14f),
            new Vector3(7.6f, 10.08f, 1.21f),
            new Vector3(10.4f, 10.35f, 1.32f),
            new Vector3(12f, 12.6f, 1.52f),
            new Vector3(12f, 15.2f, 1.45f),
            new Vector3(10.1f, 18.1f, 1.31f),
            new Vector3(6.2f, 19.8f, 1.20f),
            new Vector3(1.2f, 21.5f, 1.18f),
            new Vector3(-1.6f, 25.6f, 1.10f),
            new Vector3(-2f, 32f, 1.18f),
            new Vector3(-2f, 38f, 1.18f)
        });
        static readonly List<RoadSample> Yard = BuildRoadPolyline(new[]
        {
            new Vector3(-12.5f, 10.6f, 1.14f),
            new Vector3(-9f, 10.2f, 1.10f),
            new Vector3(-6.5f, 9.25f, 1.02f),
            new Vector3(-4.1f, 8.68f, .95f),
            new Vector3(Junction.x, Junction.y, 1.05f)
        });

        static readonly float YardOffset = Trail.Find(p => p.pos == new Vector2(Junction.x, Junction.y)).arcLen
            - Yard[Yard.Count - 1].arcLen;

        // Signed metres along the main trail from the shared fork.
        internal static Vector2 Room01TrailPoint(float fromFork)
        {
            float arc = YardOffset + Yard[Yard.Count - 1].arcLen + fromFork;
            for (int i = 1; i < Trail.Count; i++)
            {
                var a = Trail[i-1];
                var b = Trail[i];
                if (arc <= b.arcLen)
                    return Vector2.Lerp(a.pos, b.pos, Mathf.InverseLerp(a.arcLen, b.arcLen, arc));
            }
            return Trail[Trail.Count - 1].pos;
        }

        static float VistaRoadArc(float start, float z) => start + (z - 36f) * 1.04f;

        public static bool TrySampleRoom01RoadSpline(Vector2 wpXZ, out float signedDist, out float arcLen, out float effHalfW)
        {
            SampleRoutes(wpXZ, out signedDist, out arcLen, out _, out effHalfW);
            return true;
        }

        static void SampleRoutes(Vector2 point, out float dist, out float arc, out Vector2 fwd, out float width)
        {
            SampleRoadPolyline(Trail, point, out dist, out arc, out fwd, out width);
            SampleRoadPolyline(Yard, point, out float d, out float s, out Vector2 dir, out float w);
            if (Mathf.Abs(d) / w < Mathf.Abs(dist) / width)
            {
                dist = d;
                arc = s + YardOffset;
                fwd = dir;
                width = w;
            }
        }

        static void SampleRoom01Road(Vector2 point, ref Vector2 weights, Vector2 detail,
            out Vector2 roadUV, out Vector2 fwd)
        {
            SampleRoutes(point, out var dist, out var arc, out fwd, out var width);
            float jitter = Mathf.Sin(point.x*.48f + point.y*.37f)*.27f + Mathf.Cos(point.x*.92f - point.y*.71f)*.17f;
            float dirt = 1f - SmoothStep01(width*.24f, width*1.85f, Mathf.Abs(dist+jitter));
            float stair = Mathf.Clamp01(Mathf.Max(0f, -detail.x)*1.25f);
            weights.y = dirt * (1f - weights.x*.72f) * (1f - stair*.85f);
            roadUV = new Vector2(dist, arc);
        }

        [MenuItem("Echo/Lighting/GridRoom/Rebake Room 01 Paths")]
        public static void BakeRoom01Paths()
        {
            var plan = GridRoomPlan.LoadOrCreateRoom01();
            var root = GameObject.Find("[GridRoom_" + plan.roomId + "]");
            if (Application.isPlaying || !root || root.scene.path != GridRoomBuilder.Room01ScenePath)
                throw new System.InvalidOperationException("Open Room01 in Edit Mode before baking paths.");
            var geometry = root.transform.Find("00_GridGeometry");
            var mesh = geometry.Find("GridStageMesh").GetComponent<MeshFilter>().sharedMesh;
            var vista = AssetDatabase.LoadAssetAtPath<Mesh>(VistaMeshPath);
            if (!vista) throw new System.InvalidOperationException("Room01 vista mesh missing.");
            var vertices = mesh.vertices;
            var uv = mesh.uv;
            var weights = mesh.uv2;
            var detail = mesh.uv3;
            var directions = mesh.uv4;
            int count = (plan.width * Subdiv + 1) * (plan.depth * Subdiv + 1);
            for (int i = 0; i < count; i++)
            {
                var p = vertices[i];
                SampleRoom01Road(new Vector2(p.x,p.z), ref weights[i], detail[i], out uv[i], out directions[i]);
            }
            mesh.uv = uv;
            mesh.uv2 = weights;
            mesh.uv4 = directions;
            mesh.RecalculateTangents();
            EditorUtility.SetDirty(mesh);
            AssetDatabase.SaveAssetIfDirty(mesh);
            TrySampleRoom01RoadSpline(new Vector2(-2f, 36f), out _, out float start, out _);
            var background = vista.vertices;
            var vistaUV = vista.uv;
            for (int i = 0; i < background.Length; i++)
                vistaUV[i].y = VistaRoadArc(start, background[i].z);
            vista.uv = vistaUV;
            vista.RecalculateTangents();
            EditorUtility.SetDirty(vista);
            AssetDatabase.SaveAssetIfDirty(vista);
            Physics.SyncTransforms();
            GridRoomFoliageBuilder.BuildSwayingFoliage(plan, root.transform.Find("04_MidPropsAndClusters"), geometry, true);
            GridRoomBuilder.BakeRoom01LightingField();
        }

        static List<RoadSample> BuildRoadPolyline(Vector3[] ctrl)
        {
            const int subSteps = 12;
            var pts = new List<Vector2>(ctrl.Length * subSteps);
            var hws = new List<float>(ctrl.Length * subSteps);

            for (int seg = 0; seg < ctrl.Length - 1; seg++)
            {
                Vector3 p0 = ctrl[Mathf.Max(0, seg - 1)];
                Vector3 p1 = ctrl[seg];
                Vector3 p2 = ctrl[seg + 1];
                Vector3 p3 = ctrl[Mathf.Min(ctrl.Length - 1, seg + 2)];

                int startS = seg == 0 ? 0 : 1;
                for (int s = startS; s <= subSteps; s++)
                {
                    float t = s / (float)subSteps;
                    float t2 = t * t;
                    float t3 = t2 * t;
                    Vector3 q = 0.5f * (
                        (2f * p1) +
                        (-p0 + p2) * t +
                        (2f * p0 - 5f * p1 + 4f * p2 - p3) * t2 +
                        (-p0 + 3f * p1 - 3f * p2 + p3) * t3
                    );
                    pts.Add(new Vector2(q.x, q.y));
                    hws.Add(q.z);
                }
            }

            var poly = new List<RoadSample>(pts.Count);
            float acc = 0f;
            for (int i = 0; i < pts.Count; i++)
            {
                if (i > 0) acc += Vector2.Distance(pts[i - 1], pts[i]);
                Vector2 dir = i == 0
                    ? (pts[1] - pts[0])
                    : (i == pts.Count - 1 ? (pts[i] - pts[i - 1]) : (pts[i + 1] - pts[i - 1]));
                if (dir.sqrMagnitude < 1e-6f) dir = Vector2.up;
                dir.Normalize();
                poly.Add(new RoadSample { pos = pts[i], fwd = dir, arcLen = acc, halfWidth = hws[i] });
            }
            return poly;
        }

        static void SampleRoadPolyline(List<RoadSample> poly, Vector2 wpXZ, out float signedDist, out float arcLen, out Vector2 fwd, out float halfWidth)
        {
            float bestDistSq = float.MaxValue;
            signedDist = 0f;
            arcLen = 0f;
            fwd = Vector2.up;
            halfWidth = 1.3f;

            for (int i = 0; i < poly.Count - 1; i++)
            {
                RoadSample a = poly[i];
                RoadSample b = poly[i + 1];
                Vector2 ab = b.pos - a.pos;
                float abLenSq = Vector2.Dot(ab, ab);
                if (abLenSq < 1e-6f) continue;

                float t = Mathf.Clamp01(Vector2.Dot(wpXZ - a.pos, ab) / abLenSq);
                Vector2 proj = a.pos + ab * t;
                Vector2 delta = wpXZ - proj;
                float dSq = Vector2.Dot(delta, delta);
                if (dSq < bestDistSq)
                {
                    bestDistSq = dSq;
                    Vector2 tan = Vector2.Lerp(a.fwd, b.fwd, t);
                    if (tan.sqrMagnitude < 1e-6f) tan = ab;
                    tan.Normalize();
                    Vector2 right = new Vector2(tan.y, -tan.x);
                    // A finite branch must end in a rounded cap, not an infinite strip.
                    signedDist = Mathf.Sign(Vector2.Dot(delta, right)) * Mathf.Sqrt(dSq);
                    arcLen = Mathf.Lerp(a.arcLen, b.arcLen, t);
                    fwd = tan;
                    halfWidth = Mathf.Lerp(a.halfWidth, b.halfWidth, t);
                }
            }
        }

    }
}
