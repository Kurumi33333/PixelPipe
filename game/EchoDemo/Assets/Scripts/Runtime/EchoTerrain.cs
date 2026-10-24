using UnityEngine;

namespace EchoDemo
{
    /// <summary>Terrace layout of the 3D-scenery scene, shared by the scene builder (geometry, prop heights) and the runtime
    /// (player / creature ground height, climbing only on stairs). Inactive (flat ground) unless the scene contains an
    /// EchoTerrainActive component. Four levels: the canal walk in front (one storey down), the plaza level, the village
    /// terrace, and the castle terrace / upper town behind.</summary>
    public static class EchoTerrain
    {
        public static bool Active;

        // heights and stair cells follow the Quaternius kit: 1 m rise = 1.35 units, wall / stair modules 2 m = 2.7 units wide
        public const float Cell = 2.7f;
        public const float T1Z = 7.5f, T1H = 1.35f;                // village terrace: everything behind the plaza
        public const float T2Z = 17f, T2H = 2.7f, T2X = 8 * Cell;  // castle terrace, |x| <= T2X
        public const float T3Z = 23f, T3H = 4.05f;                 // upper town beside the castle, |x| > T2X
        public const float LowH = -1.35f;                          // canal walk below the plaza level
        public const float CanalZ0 = -18.2f, CanalZ1 = -14.6f, CanalH = -2.0f;   // the canal channel (water surface)
        public const int Steps = 4;

        // the plaza level's front edge (retaining wall down to the canal walk) jogs: x from, x to, edge z
        public static readonly (float x0, float x1, float z)[] Cut =
        {
            (-400f, -4 * Cell, -11.4f), (-4 * Cell, 2 * Cell, -12.5f), (2 * Cell, 400f, -11.0f),
        };

        public static float CutZ(float x)
        {
            foreach (var c in Cut) if (x >= c.x0 && x < c.x1) return c.z;
            return Cut[0].z;
        }

        // stair ramps: x0, x1, z0, z1, bottom height, top height (they protrude in front of the terrace edge)
        public static readonly (float x0, float x1, float z0, float z1, float h0, float h1)[] Stairs =
        {
            (-Cell, Cell, T1Z - Cell, T1Z, 0f, T1H), (7 * Cell, 8 * Cell, T1Z - Cell, T1Z, 0f, T1H), (-9 * Cell, -8 * Cell, T1Z - Cell, T1Z, 0f, T1H),
            (-Cell, Cell, T2Z - Cell, T2Z, T1H, T2H),
            (-3 * Cell, -2 * Cell, -12.5f - Cell, -12.5f, LowH, 0f),   // the south road down to the canal walk
        };

        /// <summary>Terrace height without stairs.</summary>
        public static float Plateau(float x, float z)
        {
            if (!Active) return 0f;
            if (z >= T3Z && Mathf.Abs(x) > T2X) return T3H;
            if (z >= T2Z && Mathf.Abs(x) <= T2X) return T2H;
            if (z >= T1Z) return T1H;
            if (z >= CutZ(x)) return 0f;
            return z > CanalZ0 && z < CanalZ1 ? CanalH : LowH;
        }

        /// <summary>Walkable ground height; stairs ramp smoothly for movement (their geometry is stepped).</summary>
        public static float Height(float x, float z)
        {
            if (!Active) return 0f;
            foreach (var s in Stairs)
                if (x >= s.x0 && x <= s.x1 && z >= s.z0 && z <= s.z1)
                    return Mathf.Lerp(s.h0, s.h1, (z - s.z0) / (s.z1 - s.z0));
            if (x >= BridgeX0 && x <= BridgeX1 && InCanal(x, z)) return LowH;   // footbridge deck
            return Plateau(x, z);
        }

        public const float BridgeX0 = 1.2f, BridgeX1 = 4.0f;

        public static bool OnStairs(float x, float z, float margin = 0f)
        {
            foreach (var s in Stairs)
                if (x >= s.x0 - margin && x <= s.x1 + margin && z >= s.z0 - margin && z <= s.z1 + margin) return true;
            return false;
        }

        public static bool InCanal(float x, float z, float pad = 0f) => Active && z > CanalZ0 - pad && z < CanalZ1 + pad;

        /// <summary>Can a walker step from a to b? No climbing terrace edges, no wading into the canal, no walking into
        /// buildings.</summary>
        public static bool CanStep(Vector3 a, Vector3 b)
        {
            if (!Active) return true;
            if (Mathf.Abs(Height(b.x, b.z) - Height(a.x, a.z)) > 0.4f) return false;
            // keep a step back from the foot of a retaining wall, or its ledge cuts through the upright sprite
            if (!OnStairs(b.x, b.z, 0.3f) && Plateau(b.x, b.z + 0.6f) - Height(b.x, b.z) > 0.4f) return false;
            return !Physics.CheckSphere(new Vector3(b.x, Height(b.x, b.z) + 1.2f, b.z), 0.85f, ~0, QueryTriggerInteraction.Ignore);
        }
    }
}
