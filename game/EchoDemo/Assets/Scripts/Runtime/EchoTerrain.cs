using UnityEngine;

namespace EchoDemo
{
    /// <summary>Terrace layout of the 3D-scenery scene, shared by the scene builder (geometry, prop heights) and the runtime
    /// (player / creature ground height, climbing only on stairs). Inactive (flat ground) unless the scene contains an
    /// EchoTerrainActive component.</summary>
    public static class EchoTerrain
    {
        public static bool Active;

        // heights and stair cells follow the Quaternius kit: 1 m rise = 1.35 units, wall / stair modules 2 m = 2.7 units wide
        public const float Cell = 2.7f;
        public const float T1Z = 7.5f, T1H = 1.35f;                // village terrace: everything behind the plaza
        public const float T2Z = 17f, T2H = 2.7f, T2X = 8 * Cell;  // castle terrace, |x| <= T2X
        public const int Steps = 4;

        // stair ramps: x0, x1, z0, z1, bottom height, top height (they protrude in front of the terrace edge)
        public static readonly (float x0, float x1, float z0, float z1, float h0, float h1)[] Stairs =
        {
            (-Cell, Cell, T1Z - Cell, T1Z, 0f, T1H), (7 * Cell, 8 * Cell, T1Z - Cell, T1Z, 0f, T1H), (-9 * Cell, -8 * Cell, T1Z - Cell, T1Z, 0f, T1H),
            (-Cell, Cell, T2Z - Cell, T2Z, T1H, T2H),
        };

        /// <summary>Terrace height without stairs.</summary>
        public static float Plateau(float x, float z)
        {
            if (!Active) return 0f;
            if (z >= T2Z && Mathf.Abs(x) <= T2X) return T2H;
            return z >= T1Z ? T1H : 0f;
        }

        /// <summary>Walkable ground height; stairs ramp smoothly for movement (their geometry is stepped).</summary>
        public static float Height(float x, float z)
        {
            if (!Active) return 0f;
            foreach (var s in Stairs)
                if (x >= s.x0 && x <= s.x1 && z >= s.z0 && z <= s.z1)
                    return Mathf.Lerp(s.h0, s.h1, (z - s.z0) / (s.z1 - s.z0));
            return Plateau(x, z);
        }

        public static bool OnStairs(float x, float z, float margin = 0f)
        {
            foreach (var s in Stairs)
                if (x >= s.x0 - margin && x <= s.x1 + margin && z >= s.z0 - margin && z <= s.z1 + margin) return true;
            return false;
        }

        /// <summary>Can a walker step from a to b? No climbing terrace edges, no walking into buildings.</summary>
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
