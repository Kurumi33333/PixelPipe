using UnityEngine;

namespace EchoDemo
{
    /// <summary>§431: real particle fluid, used locally: the spray of the village fountain. The solver is aren227/unity-fluid-simulation (MIT):
    /// GPU smoothed-particle hydrodynamics with counting-sort neighbour search, 16 384 particles, run in "solver units" where the kernel
    /// radius is 1 and one unit is `Unit` metres. Landed particles are parked far away and relaunched from the fountain top, which sets the
    /// spray rate. Each particle is drawn as a soft billboard (Echo/Droplet). Real-time speed needs several solver steps per frame, so the
    /// cost is capped at `MaxSteps`. `-nofluid` switches it off.</summary>
    public static class EchoFluid
    {
        public static void Boot()
        {
            if (GameObject.Find("Fluid")) return;
            var a = System.Environment.GetCommandLineArgs();
            if (System.Array.IndexOf(a, "-fluid") < 0 || System.Array.IndexOf(a, "-nolook2") >= 0) return;   // §435: off by default (the hand-made EchoFountainWater replaced it); -fluid brings the particles back
            new GameObject("Fluid").AddComponent<Runner>();
        }

        class Runner : MonoBehaviour
        {
            const int N = 16384, Hashes = 1 << 20, Threads = 1 << 10, MaxSteps = 6;
            const float Unit = 0.1f, Dt = 0.0025f;
            struct P { public Vector4 pos, vel; }
            ComputeShader cs; Material mat; Vector3 origin; float floorY, topY;
            ComputeBuffer hashes, counter, local, inverse, particles, sorted, forces, group, dbg, dbgVal, mean, cov, principle, range;
            int kReset, kInsert, kP1, kP2, kP3, kSort, kRange, kPress, kForce, kPca, kStep, kRespawn;
            float acc; uint frame; bool ready;
            const string Probe = "[Fluid]";

            void Start()
            {
                var src = Resources.Load<ComputeShader>("Fluid/EchoSph");
                var sh = Resources.Load<Shader>("Fluid/EchoDroplet");
                if (!src || !sh || !SystemInfo.supportsComputeShaders || !sh.isSupported) { Debug.Log(Probe + " unsupported, off"); enabled = false; return; }
                cs = Instantiate(src);
                mat = new Material(sh);
                // fountain top and basin water level, found from the real geometry at the village centre
                topY = Ray(Vector3.zero, 1.0f); floorY = Ray(new Vector3(1.4f, 0, 0), 0.4f);
                float rim = Mathf.Max(Ray(new Vector3(0, 0, 1.4f), 0.4f), Ray(new Vector3(-1.4f, 0, 0), 0.4f));
                if (rim > floorY) floorY = rim;
                origin = new Vector3(0f, floorY, 0f);
                Debug.Log($"{Probe} fountain top y={topY:F2} basin y={floorY:F2}");
                Init();
            }

            static float Ray(Vector3 xz, float fallback)
            {
                return Physics.Raycast(new Vector3(xz.x, 8f, xz.z), Vector3.down, out var h, 12f, ~0, QueryTriggerInteraction.Ignore) ? h.point.y : fallback;
            }

            static ComputeBuffer Buf(int n, int stride) { return new ComputeBuffer(n, stride); }

            void Init()
            {
                kReset = cs.FindKernel("ResetCounter"); kInsert = cs.FindKernel("InsertToBucket"); kP1 = cs.FindKernel("PrefixSum1"); kP2 = cs.FindKernel("PrefixSum2");
                kP3 = cs.FindKernel("PrefixSum3"); kSort = cs.FindKernel("Sort"); kRange = cs.FindKernel("CalcHashRange"); kPress = cs.FindKernel("CalcPressure");
                kForce = cs.FindKernel("CalcForces"); kPca = cs.FindKernel("CalcPCA"); kStep = cs.FindKernel("Step"); kRespawn = cs.FindKernel("Respawn");
                var init = new P[N];
                for (int i = 0; i < N; i++) init[i].pos = new Vector4(10000f + i * 3f, 0, 0, 0);
                hashes = Buf(N, 4); counter = Buf(Hashes, 4); local = Buf(N, 4); inverse = Buf(N, 4);
                particles = Buf(N, 32); particles.SetData(init); sorted = Buf(N, 32); forces = Buf(N * 2, 16);
                group = Buf(Mathf.CeilToInt(Hashes / 1024f), 4); dbg = Buf(4, 4); dbgVal = Buf(N, 12);
                mean = Buf(N, 16); cov = Buf(N * 2, 12); principle = Buf(N * 4, 12); range = Buf(Hashes, 8);
                for (int k = 0; k < 14; k++)
                {
                    cs.SetBuffer(k, "hashes", hashes); cs.SetBuffer(k, "globalHashCounter", counter); cs.SetBuffer(k, "localIndices", local);
                    cs.SetBuffer(k, "inverseIndices", inverse); cs.SetBuffer(k, "particles", particles); cs.SetBuffer(k, "sorted", sorted);
                    cs.SetBuffer(k, "forces", forces); cs.SetBuffer(k, "groupArr", group); cs.SetBuffer(k, "hashDebug", dbg); cs.SetBuffer(k, "mean", mean);
                    cs.SetBuffer(k, "cov", cov); cs.SetBuffer(k, "principle", principle); cs.SetBuffer(k, "hashRange", range); cs.SetBuffer(k, "hashValueDebug", dbgVal);
                }
                const float radius = 1f;
                cs.SetInt("numHash", Hashes); cs.SetInt("numParticles", N);
                cs.SetFloat("radiusSqr", radius * radius); cs.SetFloat("radius", radius); cs.SetFloat("gasConst", 3000f); cs.SetFloat("restDensity", 10f);
                cs.SetFloat("mass", 1f); cs.SetFloat("viscosity", 0.01f); cs.SetFloat("gravity", 9.8f / Unit); cs.SetFloat("deltaTime", Dt);
                float poly6 = 315f / (64f * Mathf.PI * Mathf.Pow(radius, 9f)), spiky = 45f / (Mathf.PI * Mathf.Pow(radius, 6f));
                cs.SetFloat("poly6Coeff", poly6); cs.SetFloat("spikyCoeff", spiky); cs.SetFloat("viscoCoeff", spiky * 0.01f);
                var planes = new Vector4[7]; planes[0] = new Vector4(0, 1, 0, 0);   // the basin water surface (solver y = 0)
                cs.SetVectorArray("planes", planes);
                cs.SetVector("emitPos", new Vector3(0, (topY - floorY) / Unit, 0)); cs.SetFloat("emitSpeed", 46f); cs.SetFloat("emitSpread", 2.2f);
                cs.SetFloat("emitRate", 0.0012f); cs.SetFloat("floorY", 0f);
                mat.SetBuffer("_Particles", particles); mat.SetVector("_FluidOrigin", origin); mat.SetFloat("_FluidScale", Unit); mat.SetFloat("_Size", 0.075f);
                ready = true; Debug.Log($"{Probe} {N} particles, unit {Unit} m");
            }

            void Update()
            {
                if (!ready) return;
                // the fountain only matters near the player
                var pl = FindFirstObjectByType<EchoPlayer>();
                if (pl && (pl.transform.position - origin).sqrMagnitude > 40f * 40f) return;
                acc += Mathf.Min(Time.deltaTime, 0.05f); int steps = 0;
                cs.SetInt("moveSize", 0);
                while (acc >= Dt && steps < MaxSteps) { acc -= Dt; steps++; Step(); }
                acc = Mathf.Min(acc, Dt);
                var rp = new RenderParams(mat) { worldBounds = new Bounds(origin, new Vector3(60, 60, 60)), layer = 0 };
                Graphics.RenderPrimitives(rp, MeshTopology.Triangles, 6, N);
            }

            void Step()
            {
                cs.SetInt("frameSeed", (int)(++frame));
                cs.Dispatch(kReset, Mathf.CeilToInt((float)Hashes / Threads), 1, 1);
                cs.Dispatch(kInsert, Mathf.CeilToInt((float)N / Threads), 1, 1);
                cs.Dispatch(kP1, Mathf.CeilToInt((float)Hashes / Threads), 1, 1);
                cs.Dispatch(kP2, 1, 1, 1);
                cs.Dispatch(kP3, Mathf.CeilToInt((float)Hashes / Threads), 1, 1);
                cs.Dispatch(kSort, Mathf.CeilToInt((float)N / Threads), 1, 1);
                cs.Dispatch(kRange, Mathf.CeilToInt((float)Hashes / Threads), 1, 1);
                cs.Dispatch(kPress, Mathf.CeilToInt((float)N / 128), 1, 1);
                cs.Dispatch(kForce, Mathf.CeilToInt((float)N / 128), 1, 1);
                cs.Dispatch(kPca, Mathf.CeilToInt((float)N / Threads), 1, 1);
                cs.Dispatch(kStep, Mathf.CeilToInt((float)N / Threads), 1, 1);
                cs.Dispatch(kRespawn, Mathf.CeilToInt((float)N / Threads), 1, 1);
            }

            void OnDisable()
            {
                foreach (var b in new[] { hashes, counter, local, inverse, particles, sorted, forces, group, dbg, dbgVal, mean, cov, principle, range }) b?.Dispose();
            }
        }
    }
}
