using UnityEngine;

namespace EchoDemo
{
    /// <summary>Walkable ground of the valley, shared by the scene builder (prop heights) and the runtime (player / creature
    /// height, no wading into the river, no climbing cliffs). Ground is the active Unity Terrain; colliders on WalkLayer
    /// (bridge decks, piers) lie on top of it. Flat y = 0 when the scene has no terrain.</summary>
    public static class EchoTerrain
    {
        public const int WalkLayer = 9;
        public const float WaterY = -0.55f;   // river surface
        public const float MaxSlope = 1.2f;   // tan 50 degrees: the steepest ground a walker climbs
        static Terrain t;
        public static Terrain T
        {
            get
            {
                if (!t || !t.gameObject.scene.IsValid()) t = Terrain.activeTerrain;
                return t;
            }
        }
        public static bool Active => T;
        public static void RefreshActiveTerrain() { t = Terrain.activeTerrain; cachedGridGround = null; }

        static Collider cachedGridGround;
        static readonly Collider[] overlapHits = new Collider[16];
        static Collider GridGround
        {
            get
            {
                if (!cachedGridGround || !cachedGridGround.gameObject.scene.IsValid())
                {
                    var go = GameObject.Find("GridStageMesh");
                    cachedGridGround = go ? go.GetComponent<Collider>() : null;
                }
                return cachedGridGround;
            }
        }

        static bool IsGroundOrActorCollider(Collider c)
        {
            if (!c || c.isTrigger) return true;
            if (c == GridGround || c.gameObject.layer == WalkLayer) return true;
            string n = c.gameObject.name;
            if (n.Contains("GridStageMesh") || n.Contains("Terrace")) return true;
            var root = c.transform.root;
            if (root && (n.Contains("protagonist") || n.Contains("EchoPet"))) return true;
            return false;
        }

        static float SampleGridHeight(float x, float z)
        {
            var g = GridGround;
            if (g && g.Raycast(new Ray(new Vector3(x, 24f, z), Vector3.down), out var gh, 32f))
                return gh.point.y;
            float best = 0f;
            bool found = false;
            var hits = Physics.RaycastAll(new Vector3(x, 24f, z), Vector3.down, 32f, ~0, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < hits.Length; i++)
            {
                var h = hits[i];
                if (!h.collider || h.normal.y <= 0.55f || h.point.y >= 6f) continue;
                string n = h.collider.gameObject.name;
                if (!n.Contains("GridStageMesh") && !n.Contains("Terrace")) continue;
                if (!found || h.point.y > best) { best = h.point.y; found = true; }
            }
            return found ? best : 0f;
        }

        /// <summary>Terrain height only.</summary>
        public static float Ground(float x, float z)
        {
            if (InBattleStage(x)) return BattleStageY;
            return T ? T.SampleHeight(new Vector3(x, 0, z)) + T.transform.position.y : 0f;
        }

        /// <summary>Walkable height: the terrain, or a bridge deck / pier above it.</summary>
        /// <summary>Interior stage (EchoInterior): while it is on, everything at x >= StageMinX is a flat room at StageY.</summary>
        public static bool StageOn; public static float StageY, StageMinX = 1500f;
        public static bool InStage(float x) => StageOn && x >= StageMinX;

        /// <summary>Dedicated Battle Stage (EchoBattleStage): clean unobstructed arena around x = -750.</summary>
        public static bool BattleStageOn; public static float BattleStageY = 0f, BattleStageMaxX = -600f;
        public static Vector3 BattleStageCenter = new Vector3(-750f, 0f, 0f);
        public static bool InBattleStage(float x) => BattleStageOn && x <= BattleStageMaxX;

        public static float Height(float x, float z)
        {
            if (InStage(x)) return StageY;
            if (InBattleStage(x))
            {
                if (Physics.Raycast(new Vector3(x, BattleStageY + 12f, z), Vector3.down, out var bhit, 16f, 1 << WalkLayer, QueryTriggerInteraction.Ignore))
                    return bhit.point.y;
                return BattleStageY;
            }
            if (!Active) return SampleGridHeight(x, z);
            float h = Ground(x, z);
            if (Physics.Raycast(new Vector3(x, h + 22f, z), Vector3.down, out var hit, 26f, 1 << WalkLayer, QueryTriggerInteraction.Ignore))
                h = Mathf.Max(h, hit.point.y);
            return h;
        }

        /// <summary>Can a walker step from a to b? Not up or down a cliff, not into the river, not into a house or tree.</summary>
        public static bool CanStep(Vector3 a, Vector3 b)
        {
            if (InStage(b.x)) return !Physics.CheckSphere(new Vector3(b.x, StageY + 1.2f, b.z), 0.6f, ~(1 << WalkLayer), QueryTriggerInteraction.Ignore);
            if (InBattleStage(b.x)) return Mathf.Abs(b.x - BattleStageCenter.x) < 14f && b.z > BattleStageCenter.z - 8f && b.z < BattleStageCenter.z + 6.5f;
            if (!Active)
            {
                float gha = Height(a.x, a.z), ghb = Height(b.x, b.z);
                if (Mathf.Abs(ghb - gha) > 1.15f) return false;
                int n = Physics.OverlapSphereNonAlloc(new Vector3(b.x, ghb + 0.9f, b.z), 0.42f, overlapHits, ~0, QueryTriggerInteraction.Ignore);
                for (int i = 0; i < n; i++)
                    if (!IsGroundOrActorCollider(overlapHits[i])) return false;
                return true;
            }
            float ha = Height(a.x, a.z), hb = Height(b.x, b.z), run = new Vector2(b.x - a.x, b.z - a.z).magnitude;
            if (Mathf.Abs(hb - ha) > 0.3f + run * 1.2f) return false;   // a ledge taller than a curb (0.3 m) between two neighbouring samples
            if (hb < WaterY + 0.1f) return false;
            // slope limit measured over half a metre ahead, so a steep face cannot be climbed one tiny stride at a time
            var d = new Vector2(b.x - a.x, b.z - a.z); if (d.sqrMagnitude > 1e-8f)
            {
                d.Normalize(); float rise = Height(b.x + d.x * 0.5f, b.z + d.y * 0.5f) - hb;
                if (rise > 0.5f * MaxSlope || rise < -1.0f) return false;   // too steep up (about 50 degrees), or a drop-off
            }
            return !Physics.CheckSphere(new Vector3(b.x, hb + 1.2f, b.z), 0.6f, ~(1 << WalkLayer), QueryTriggerInteraction.Ignore);
        }
    }
}
