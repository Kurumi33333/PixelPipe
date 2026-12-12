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
        public static void RefreshActiveTerrain() { t = Terrain.activeTerrain; }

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
            if (!Active) return true;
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
