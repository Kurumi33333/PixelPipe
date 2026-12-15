using UnityEngine;

namespace EchoDemo.Editor.WorldPcg
{
    public static partial class GridRoomFoliageBuilder
    {
        // Sample in room metres, independent of candidate order and camera position.
        internal static float MeadowCover(int seed, float x, float z)
        {
            float u = x + (seed & 1023);
            float v = z + ((seed >> 10) & 1023);
            float broad = Mathf.PerlinNoise(u * 0.23f, v * 0.23f);
            float detail = Mathf.PerlinNoise(u * 0.71f, v * 0.71f);
            float density = Mathf.Lerp(broad, detail, 0.29f);
            return Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.32f, 0.62f, density));
        }

        // UV4.y marks authored coverage so other meshes keep their original splat.
        public static void BakeMeadowCover(GridRoomPlan plan, Mesh mesh)
        {
            var uv = System.Array.ConvertAll(mesh.vertices,
                p => new Vector2(MeadowCover(plan.seed, p.x, p.z), 1f));
            mesh.SetUVs(4, uv);
        }

        internal static bool CanGrow(GridRoomPlan plan, float x, float z, float roadMargin)
            => CanGrow(plan, x, z, roadMargin, out _);

        internal static bool CanGrow(GridRoomPlan plan, float x, float z, float roadMargin, out float verge)
        {
            verge = 0f;
            const float cs = GridRoomPlan.CellSize;
            float halfX = plan.width * cs * 0.5f;
            if (Mathf.Abs(x) > halfX - 0.5f || z < 0.5f || z > plan.depth * cs - 0.5f) return false;
            if (plan.Roads.TrySample(new Vector2(x, z), out float dist,
                out _, out float width) && Mathf.Abs(dist) < width * roadMargin) return false;
            if (!plan.Roads.Enabled && TouchesSurface(plan, x, z, halfX, cs, 'D', .20f)) return false;
            verge = Mathf.Abs(dist) - width;
            if (TouchesWater(plan, x, z, halfX, cs, 0.45f)
                || TouchesSurface(plan, x, z, halfX, cs, 'S', 0.32f)
                || TouchesSurface(plan, x, z, halfX, cs, 'C', 0.26f)) return false;
            foreach (var st in plan.structures)
            {
                float dx = x + halfX - st.gx * cs;
                float dz = z - st.gz * cs;
                if (dx > -0.25f && dx < st.gridW * cs + 0.25f &&
                    dz > -0.6f && dz < st.gridD * cs + 0.25f) return false;
            }
            return true;
        }
    }
}
