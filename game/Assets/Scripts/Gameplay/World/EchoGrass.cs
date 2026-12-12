using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace EchoDemo
{
    /// <summary>Scatters grass, wheat and flower tufts over the valley at start-up. `density` is a map over the terrain
    /// (R grass, G wheat, B flowers; 0..1 per texel); the tufts are crossed cut-out cards merged into 24 m chunks, so the
    /// camera culls whole chunks. Heights come from the active Terrain. Layer 8 like the rest of the map.
    /// Standing grass is no carpet: a clump stands only where a grass texel touches bare ground (road, plaza, footprint, slope,
    /// water, field) or where 12 m noise says so, and it is drawn from a 32 texel/m runtime card with dark roots, so the grass
    /// colour belongs to the ground texture. `-oldgrass` restores the old carpet for comparison.</summary>
    [ExecuteAlways]
    public class EchoGrass : MonoBehaviour
    {
        public Texture2D density;
        public Material grass, wheat, flower;
        public float half = 315f;
        const float Chunk = 24f;
        const float ClumpCell = 0.75f;                    // at most one grass tuft per cell of this size along the borders
        // a 0.625 x 0.875 m card at GrassPx texels per metre (§417: 32, so a blade is a fine one-pixel stroke, not a 2 px block); -look "gpx=x"
        static readonly float GrassPx = EchoPixelTextures.LookArg("gpx", 32f);
        static readonly int CardW = Mathf.Max(6, Mathf.RoundToInt(0.625f * GrassPx)), CardH = Mathf.Max(8, Mathf.RoundToInt(0.875f * GrassPx));
        const int Variants = 4;
        // root, mid, upper, tip: close to the lawn green so a tuft blends into the ground and only the tips catch light (§417)
        static readonly Color32[] Ramp = { new(44, 66, 30, 255), new(64, 92, 38, 255), new(88, 118, 46, 255), new(124, 150, 62, 255) };
        static readonly Color32[] Petals = { new(255, 246, 232, 255), new(255, 226, 140, 255), new(206, 178, 232, 255) };  // white, pale yellow, lilac

        static Vector3 ShadowDir = new Vector3(0.5f, 0, -0.86f); static float ShadowLen = 0.8f;   // away from the sun on the ground; length per metre of tuft
        static float FaceYaw;   // yaw of the quad so its normal points back at the camera

        class Bucket
        {
            public List<Vector3> v = new(), nr = new();
            public List<Vector2> uv = new();
            public List<Color32> c = new();
            public List<int> i = new();

            public void Clear()
            {
                v.Clear(); v.TrimExcess();
                nr.Clear(); nr.TrimExcess();
                uv.Clear(); uv.TrimExcess();
                c.Clear(); c.TrimExcess();
                i.Clear(); i.TrimExcess();
            }
        }

        static void AddQuadIndices(List<int> indices, int o)
        {
            indices.Add(o); indices.Add(o + 2); indices.Add(o + 1);
            indices.Add(o + 1); indices.Add(o + 2); indices.Add(o + 3);
        }

        /// <summary>One kind of card: collects tufts into 24 m chunks and emits one mesh per chunk.</summary>
        class Field
        {
            public readonly Material m; public int tufts; public int variants = Variants; public float aspect; public int per = 2, spread = 3; public bool shadow; public int force = -1;   // force >= 0: the next tufts use this sprite
            readonly float half; readonly int nc; readonly Dictionary<int, Bucket> chunks = new();
            public Field(Material m, float half, int nc) { this.m = m; this.half = half; this.nc = nc; }

            /// <summary>One card at a random bar of the atlas; the height comes from the active Terrain so it follows the ground.</summary>
            public void One(float x, float z, float w0, float w1, float h0, float h1, System.Random rng)
            {
                if (EchoTerraceScene.ShouldClearGrass(x, z)) return;
                float y = EchoTerrain.Height(x, z);
                if (Physics.Raycast(new Vector3(x, y + 1.5f, z), Vector3.down, out var hit, 2.5f, 1 << EchoTerrain.WalkLayer, QueryTriggerInteraction.Ignore) && hit.normal.y < 0.88f) return;
                if (Physics.CheckSphere(new Vector3(x, y + 0.55f, z), 0.50f, ~(1 << EchoTerrain.WalkLayer), QueryTriggerInteraction.Ignore)) return;
                float w = Mathf.Lerp(w0, w1, (float)rng.NextDouble());   // aspect > 0: height follows width so the card pixels stay square (§420)
                Tuft(x, y - 0.03f, z, w, aspect > 0f ? w * aspect : Mathf.Lerp(h0, h1, (float)rng.NextDouble()), rng);
            }

            /// <summary>A tuft: 2-4 cards within 0.3 m, so it reads as one tall sparse sheaf of blades, not a cushion.</summary>
            public void Clump(float x, float z, float w0, float w1, float h0, float h1, System.Random rng)
            {
                int cnt = per + rng.Next(spread);
                for (int t = 0; t < cnt; t++)
                {
                    float a = (float)rng.NextDouble() * 6.2832f, r = Mathf.Sqrt((float)rng.NextDouble()) * 0.3f;   // even disc
                    One(x + Mathf.Cos(a) * r, z + Mathf.Sin(a) * r, w0, w1, h0, h1, rng);
                }
            }

            /// <summary>One flat quad facing the camera (§499: a sprite is one picture, not two crossed cards), randomly mirrored; vertex colour =
            /// brightness / hue variation, alpha = wind phase. `FaceYaw` is the camera's yaw when the grass was scattered.</summary>
            void Tuft(float x, float y, float z, float w, float h, System.Random rng)
            {
                float s = (float)rng.NextDouble();
                byte br = (byte)(190 + s * 65), g = (byte)(205 + (float)rng.NextDouble() * 50), bl = (byte)(160 + s * 60), ph = (byte)rng.Next(256);
                var col = new Color32(br, g, bl, ph);
                float u0 = variants > 1 ? (force >= 0 ? force % variants : rng.Next(variants)) / (float)variants : 0f, du = 1f / variants;
                bool flip = rng.Next(2) == 0; float ua = flip ? u0 + du : u0, ub = flip ? u0 : u0 + du;
                int key = Mathf.Clamp((int)((z + half) / Chunk), 0, nc - 1) * nc + Mathf.Clamp((int)((x + half) / Chunk), 0, nc - 1);
                if (!chunks.TryGetValue(key, out var b)) chunks[key] = b = new Bucket();
                float a = FaceYaw + ((float)rng.NextDouble() - 0.5f) * 0.2f; float dx = Mathf.Cos(a) * w * 0.5f, dz = Mathf.Sin(a) * w * 0.5f; int o = b.v.Count;
                var nrm = new Vector3(Mathf.Sin(a), 0, -Mathf.Cos(a));
                b.v.Add(new Vector3(x - dx, y, z - dz)); b.v.Add(new Vector3(x + dx, y, z + dz)); b.v.Add(new Vector3(x - dx, y + h, z - dz)); b.v.Add(new Vector3(x + dx, y + h, z + dz));
                for (int c = 0; c < 4; c++) b.nr.Add(nrm);
                b.uv.Add(new Vector2(ua, 0)); b.uv.Add(new Vector2(ub, 0)); b.uv.Add(new Vector2(ua, 1)); b.uv.Add(new Vector2(ub, 1));
                for (int c = 0; c < 4; c++) b.c.Add(col);
                AddQuadIndices(b.i, o);
                if (shadow)
                {
                    // §619/§620: All 4 shadow vertices start at tuft root (x, gy, z); nrm.x = +/-w*0.5, nrm.y = h so shader rotates BOTH width & length cleanly with sun (never collapses edge-on!)
                    int so = b.v.Count; float gy = y + 0.06f, hw = w * 0.5f;
                    for (int c = 0; c < 4; c++) { b.v.Add(new Vector3(x, gy, z)); b.nr.Add(new Vector3((c & 1) == 0 ? -hw : hw, h, 0f)); b.c.Add(col); }
                    b.uv.Add(new Vector2(ua, -0.02f)); b.uv.Add(new Vector2(ub, -0.02f)); b.uv.Add(new Vector2(ua, -1f)); b.uv.Add(new Vector2(ub, -1f));
                    AddQuadIndices(b.i, so);
                }
                tufts++;
            }

            public void Emit(Transform parent, List<Object> owned, bool dontSave)
            {
                if (!m) { chunks.Clear(); return; }
                foreach (var kv in chunks)
                {
                    var b = kv.Value;
                    var go = dontSave ? EchoWorldState.CreateTransientGameObject($"{m.name}_{kv.Key}") : new GameObject($"{m.name}_{kv.Key}");
                    go.transform.SetParent(parent, false); go.layer = 8;
                    var mesh = new Mesh
                    {
                        name = $"{m.name}_chunk_{kv.Key}",
                        indexFormat = b.v.Count > 65535 ? IndexFormat.UInt32 : IndexFormat.UInt16
                    };
                    if (dontSave) mesh.hideFlags = HideFlags.DontSave;
                    owned?.Add(mesh);
                    mesh.SetVertices(b.v); mesh.SetNormals(b.nr); mesh.SetUVs(0, b.uv); mesh.SetColors(b.c); mesh.SetTriangles(b.i, 0); mesh.RecalculateBounds();
                    var bo = mesh.bounds; bo.Expand(new Vector3(1.2f, 0.5f, 1.2f)); mesh.bounds = bo;
                    mesh.UploadMeshData(true); // free CPU-side VertexData/IndexData copy immediately after GPU upload
                    b.Clear();
                    go.AddComponent<MeshFilter>().sharedMesh = mesh; var r = go.AddComponent<MeshRenderer>(); r.sharedMaterial = m;
                    r.shadowCastingMode = ShadowCastingMode.Off; r.receiveShadows = true;
                }
                chunks.Clear();
            }
        }

        GameObject runtimeContainer;
        readonly List<Object> ownedObjects = new();

        static void HandleGroundTilesUpdated() => RefreshLawnColour();

        void OnEnable()
        {
            EchoWorldState.OnGroundTilesUpdated -= HandleGroundTilesUpdated;
            EchoWorldState.OnGroundTilesUpdated += HandleGroundTilesUpdated;
            if (!Application.isPlaying && EchoValleySceneManifest.IsBakedInScene(gameObject.scene))
                RebuildNow();
        }

        void Start()
        {
            if (Application.isPlaying)
                RebuildNow();
        }

        void OnDisable()
        {
            EchoWorldState.OnGroundTilesUpdated -= HandleGroundTilesUpdated;
            ClearGenerated();
        }

        public void ClearGenerated()
        {
            if (runtimeContainer)
            {
                EchoWorldState.SafeDestroy(runtimeContainer);
                runtimeContainer = null;
            }
            for (int i = 0; i < ownedObjects.Count; i++)
                if (ownedObjects[i]) EchoWorldState.SafeDestroy(ownedObjects[i]);
            ownedObjects.Clear();

            // Sweep orphaned [EchoGrass_Preview] / [EchoGrass_Runtime] objects left over from Domain Reloads
            foreach (var go in Resources.FindObjectsOfTypeAll<GameObject>())
            {
                if (!go) continue;
                string gn = go.name;
                if (gn != "[EchoGrass_Preview]" && gn != "[EchoGrass_Runtime]") continue;
                foreach (var mf in go.GetComponentsInChildren<MeshFilter>(true))
                {
                    if (mf && mf.sharedMesh && mf.sharedMesh.name.IndexOf("_chunk_", System.StringComparison.Ordinal) >= 0)
                        EchoWorldState.SafeDestroy(mf.sharedMesh);
                }
                EchoWorldState.SafeDestroy(go);
            }
        }

        T TrackOwned<T>(T obj, bool dontSave) where T : Object
        {
            if (obj)
            {
                if (dontSave) obj.hideFlags = HideFlags.DontSave;
                ownedObjects.Add(obj);
            }
            return obj;
        }

        public void RebuildNow()
        {
            ClearGenerated();
            EchoTerrain.RefreshActiveTerrain();
            if (!density || !EchoTerrain.Active) return;
            Physics.SyncTransforms();

            bool dontSave = !Application.isPlaying;
            runtimeContainer = dontSave
                ? EchoWorldState.CreateTransientGameObject("[EchoGrass_Preview]")
                : new GameObject("[EchoGrass_Runtime]");
            if (Application.isPlaying && gameObject.scene.IsValid() && gameObject.scene.isLoaded)
                UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(runtimeContainer, gameObject.scene);

            if (EchoTerrain.Active && EchoTerrain.T && EchoTerrain.T.terrainData) half = EchoTerrain.T.terrainData.size.x * 0.5f;
            var cam = Camera.main; if (cam) { var f = cam.transform.forward; f.y = 0; if (f.sqrMagnitude > 1e-4f) { f.Normalize(); FaceYaw = Mathf.Atan2(-f.x, f.z); } }
            var sun = RenderSettings.sun;
            if (sun) { var sf = sun.transform.forward; var fl = new Vector3(sf.x, 0, sf.z); if (fl.sqrMagnitude > 1e-4f) { ShadowDir = fl.normalized; ShadowLen = Mathf.Clamp(fl.magnitude / Mathf.Max(0.2f, -sf.y), 0.35f, 1.1f); } }
            var px = density.GetPixels32(); int n = density.width; float texel = half * 2 / n;
            var rng = new System.Random(11); int nc = Mathf.CeilToInt(half * 2 / Chunk);
            if (System.Array.IndexOf(System.Environment.GetCommandLineArgs(), "-oldgrass") >= 0) Old(px, n, texel, rng, nc, dontSave);
            else New(px, n, texel, rng, nc, dontSave);
        }

        /// <summary>Old look: a tuft wherever the density map says so, the 128 px card with mips, strong wind.</summary>
        void Old(Color32[] px, int n, float texel, System.Random rng, int nc, bool dontSave)
        {
            var kinds = new (Material m, int ch, float perTexel, float w0, float w1, float h0, float h1)[]
            {
                (grass, 0, 1.8f, 0.7f, 1.1f, 0.4f, 0.85f), (wheat, 1, 5f, 0.8f, 1.1f, 1.0f, 1.4f), (flower, 2, 0.9f, 0.5f, 0.8f, 0.35f, 0.6f),
            };
            var counts = new int[3];
            foreach (var k in kinds)
            {
                if (!k.m) continue;
                var field = new Field(k.m, half, nc) { variants = 1 };
                for (int j = 0; j < n; j++) for (int i = 0; i < n; i++)
                {
                    var p = px[j * n + i]; float d = (k.ch == 0 ? p.r : k.ch == 1 ? p.g : p.b) / 255f; if (d <= 0.01f) continue;
                    float want = d * k.perTexel; int cnt = (int)want + (rng.NextDouble() < want - (int)want ? 1 : 0);
                    for (int t = 0; t < cnt; t++)
                        field.One(-half + (i + (float)rng.NextDouble()) * texel, -half + (j + (float)rng.NextDouble()) * texel, k.w0, k.w1, k.h0, k.h1, rng);
                }
                field.Emit(runtimeContainer.transform, ownedObjects, dontSave); counts[k.ch] = field.tufts;
            }
            if (Application.isPlaying) Debug.Log($"[GRASS] grass={counts[0]} wheat={counts[1]} flower={counts[2]}");
        }

        /// <summary>New look: clumps on the borders of the grass areas and in sparse noise blobs, running card atlases, still wind.</summary>
        void New(Color32[] px, int n, float texel, System.Random rng, int nc, bool dontSave)
        {
            var card = Cards();
            TrackOwned(card.grass, dontSave);
            TrackOwned(card.flower, dontSave);
            var paintG = Resources.Load<Texture2D>("GrassCards/grass"); var paintF = Resources.Load<Texture2D>("GrassCards/flower");
            var paintW = Resources.Load<Texture2D>("GrassCards/wheat");
            var normalG = Resources.Load<Texture2D>("GrassCards/grass_n");
            var normalF = Resources.Load<Texture2D>("GrassCards/flower_n");
            var normalW = Resources.Load<Texture2D>("GrassCards/wheat_n");
            bool painted = paintG && System.Array.IndexOf(System.Environment.GetCommandLineArgs(), "-codegrass") < 0;
            var wheatTex = wheat ? wheat.GetTexture("_MainTex") : null;
            var wheatPoint = (!painted || !paintW) ? TrackOwned(PointCopy(wheatTex), dontSave) : null;
            var gf = new Field(TrackOwned(painted ? Look(grass, paintG, new Color(0.22f, 0.31f, 0.16f), new Color(0.56f, 0.66f, 0.34f), 0.11f, normalG)
                                                  : Look(grass, card.grass, new Color(0.22f, 0.31f, 0.16f), new Color(0.56f, 0.66f, 0.34f), 0.11f), dontSave), half, nc);
            var wf = painted && paintW ? new Field(TrackOwned(Look(wheat, paintW, Color.white, Color.white, 0.09f, normalW), dontSave), half, nc) { aspect = 1f, variants = Mathf.Max(1, paintW.width / 16), shadow = true }
                                       : new Field(TrackOwned(Look(wheat, wheatPoint ?? wheatTex, null, null, 0.05f), dontSave), half, nc) { variants = 1, shadow = true };
            var ff = new Field(TrackOwned(painted && paintF ? Look(flower, paintF, new Color(0.26f, 0.35f, 0.18f), new Color(0.62f, 0.66f, 0.52f), 0.12f, normalF) : Look(flower, card.flower, null, null, 0.03f), dontSave), half, nc);
            if (painted) { gf.aspect = ff.aspect = 1f; gf.variants = Mathf.Max(1, paintG.width / 16); ff.variants = paintF ? Mathf.Max(1, paintF.width / 16) : 1; gf.per = 1; gf.spread = 1; gf.shadow = wf.shadow = ff.shadow = true; }   // §499/§640: ALL grass, wheat & flower cards cast sun-synced ground shadows!
            float tw = painted ? 1.5f : 1f;   // a 16 px sprite spans ~0.75 m

            // A grass texel is kept when bare ground (R == 0: road, plaza, footprint, slope, water, field) is within 2 texels,
            // or inside a 12 m noise blob above 0.78. One clump per 1.4 m cell thins that to ~12% of the old carpet.
            var has = new bool[n * n]; for (int i = 0; i < has.Length; i++) has[i] = px[i].r > 2;
            // §422: painted tufts are accents, not a fringe: one per 2.4 m cell at most, half of those kept, no noise blobs
            if (painted)
            {
                // §501: meadow patches. One small tuft per 0.42 m cell, kept with a probability that feathers from the middle of a 12 m
                // noise blob (dense, taller) to nothing, plus a thinner ragged fringe along roads and walls. No lone tufts on open lawn.
                const float pc = 0.72f; /* §633: 630x630m map (~75k tufts) */ int pn = Mathf.CeilToInt(half * 2 / pc);
                for (int cz = 0; cz < pn; cz++) for (int cx = 0; cx < pn; cx++)
                {
                    float x = -half + (cx + 0.5f + ((float)rng.NextDouble() - 0.5f) * 1.45f) * pc;
                    float z = -half + (cz + 0.5f + ((float)rng.NextDouble() - 0.5f) * 1.45f) * pc;
                    int i = Mathf.Clamp((int)((x + half) / texel), 0, n - 1), j = Mathf.Clamp((int)((z + half) / texel), 0, n - 1);
                    if (!has[j * n + i]) continue;
                    float blob = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.58f, 0.8f, Noise(x, z)));
                    float p = Mathf.Max(blob * 0.9f, Edge(has, n, i, j) ? 0.3f : 0f);
                    if (rng.NextDouble() > p) continue;
                    float sz = Mathf.Lerp(0.42f, 0.78f, blob * (0.5f + 0.5f * (float)rng.NextDouble()));
                    // §502: each 7 m neighbourhood has its own dominant grass sprite (60%), the rest is any of the others, so patches differ
                    int hg = Hash((int)Mathf.Floor(x / 7f), (int)Mathf.Floor(z / 7f));
                    gf.force = rng.NextDouble() < 0.6 ? hg % gf.variants : -1;
                    gf.One(x, z, sz, sz, 0, 0, rng);
                    // flowers: drifts of one species (per 4 m neighbourhood) where a finer noise peaks inside the meadow, plus the painted B channel
                    float drift = Noise(x * 2.6f + 311f, z * 2.6f - 97f); int fl = px[j * n + i].b;
                    if ((drift > 0.62f && rng.NextDouble() < 0.3f) || (fl > 2 && rng.NextDouble() < fl / 255f * 0.04f))
                    {
                        int hf = Hash((int)Mathf.Floor(x / 4f) + 57, (int)Mathf.Floor(z / 4f) - 13);
                        ff.force = rng.NextDouble() < 0.8 ? hf % ff.variants : -1;
                        float fx = x + ((float)rng.NextDouble() - 0.5f) * 0.3f, fz = z - 0.12f;   // a step toward the camera so it is not buried in the tuft
                        ff.One(fx, fz, 0.5f, 0.68f, 0, 0, rng);
                    }
                }
            }
            float cell = painted ? 1.7f : ClumpCell; float keep = painted ? 0f : 1f;
            int cn = Mathf.CeilToInt(half * 2 / cell); var used = new bool[cn * cn];
            if (!painted) for (int j = 0; j < n; j++) for (int i = 0; i < n; i++)
            {
                if (!has[j * n + i]) continue;
                float x = -half + (i + 0.5f) * texel, z = -half + (j + 0.5f) * texel;
                if (!Edge(has, n, i, j) && Noise(x, z) <= 0.86f) continue;
                int cx = Mathf.Clamp((int)((x + half) / cell), 0, cn - 1), cz = Mathf.Clamp((int)((z + half) / cell), 0, cn - 1);
                if (used[cz * cn + cx]) continue; used[cz * cn + cx] = true;
                if (rng.NextDouble() > keep) continue;
                gf.Clump(x + ((float)rng.NextDouble() - 0.5f) * cell * 0.5f, z + ((float)rng.NextDouble() - 0.5f) * cell * 0.5f, 0.5f * tw, 0.65f * tw, 0.6f, 0.95f, rng);
                int fl = 0;
                for (int dz = -1; dz <= 1; dz++) for (int dx = -1; dx <= 1; dx++)
                    fl = Mathf.Max(fl, px[Mathf.Clamp(j + dz, 0, n - 1) * n + Mathf.Clamp(i + dx, 0, n - 1)].b);
                if (fl > 2 && rng.NextDouble() < fl / 255f * 0.75f) ff.One(x, z, 0.45f * tw, 0.6f * tw, 0.6f, 0.85f, rng);
            }

            // wheat stays a field, at 60% of the old per-texel count
            for (int j = 0; j < n; j++) for (int i = 0; i < n; i++)
            {
                float d = px[j * n + i].g / 255f; if (d <= 0.01f) continue;
                float want = d * (painted && paintW ? 0.07f : 3f);   // §422: sparse stalks, not a carpet
                int cnt = (int)want + (rng.NextDouble() < want - (int)want ? 1 : 0);
                for (int t = 0; t < cnt; t++)
                    wf.One(-half + (i + (float)rng.NextDouble()) * texel, -half + (j + (float)rng.NextDouble()) * texel, painted && paintW ? 0.7f : 0.8f, painted && paintW ? 0.85f : 1.1f, 1.0f, 1.4f, rng);
            }

            if (painted) RefreshLawnColour();
            gf.Emit(runtimeContainer.transform, ownedObjects, dontSave);
            wf.Emit(runtimeContainer.transform, ownedObjects, dontSave);
            ff.Emit(runtimeContainer.transform, ownedObjects, dontSave);
            if (Application.isPlaying) Debug.Log($"[GRASS] grass={gf.tufts} wheat={wf.tufts} flower={ff.tufts}");
        }

        /// <summary>Average colour of the greenest terrain layer (the lawn), alpha 0.8 = how far the sprites take it (§500). Called by EchoGrass and refreshed by EchoGroundTiles after layer swap.</summary>
        public static Color RefreshLawnColour()
        {
            var c = LawnColour();
            Shader.SetGlobalColor("_EchoLawn", c);
            return c;
        }

        static Color LawnColour()
        {
            var best = new Color(0.3f, 0.4f, 0.2f, 0.8f); float bs = -9f;
            var t = Terrain.activeTerrain; if (!t) return best;
            foreach (var l in t.terrainData.terrainLayers)
            {
                if (!l || !l.diffuseTexture) continue;
                var rt = RenderTexture.GetTemporary(4, 4, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB); Graphics.Blit(l.diffuseTexture, rt);
                var prev = RenderTexture.active; RenderTexture.active = rt; var r = new Texture2D(4, 4, TextureFormat.RGBA32, false, false); r.ReadPixels(new Rect(0, 0, 4, 4), 0, 0); RenderTexture.active = prev; RenderTexture.ReleaseTemporary(rt);
                Color a = Color.black; foreach (var c in r.GetPixels()) a += c; a /= 16f; EchoWorldState.SafeDestroy(r);
                float sc = a.g - (a.r + a.b) * 0.5f; if (sc > bs) { bs = sc; best = new Color(a.r, a.g, a.b, 0.8f); }
            }
            if (Application.isPlaying) Debug.Log("[GRASS] lawn colour " + best);
            return best;
        }

        /// <summary>Material instance with the new card tints, a much stiller wind and the new shader path on.</summary>
        static Material Look(Material src, Texture tex, Color? root, Color? tip, float wind, Texture normal = null)
        {
            if (!src) return null;
            var m = new Material(src) { name = src.name + " (standing)" };
            if (tex) m.SetTexture("_CardTex", tex);   // the runtime card lives outside _MainTex so it is not pixelised again
            if (normal) m.SetTexture("_CardNormal", normal);
            m.SetFloat("_NormalStrength", normal ? 0.55f : 0f);
            if (root.HasValue) m.SetColor("_Root", root.Value);
            if (tip.HasValue) m.SetColor("_Tip", tip.Value);
            m.SetFloat("_PixelLevels", 10f);
            m.SetFloat("_Wind", wind); m.SetFloat("_NewLook", 1f); m.SetFloat("_LawnTint", !tex ? 0f : tex.name == "grass" ? 1f : tex.name == "flower" ? 0.5f : 0f);   // 0.5: leaves take the lawn colour, petals keep theirs
            return m;
        }

        /// <summary>True when bare ground (R == 0) is 2 texels away or nearer, i.e. the texel sits on the border of a grass area.</summary>
        static bool Edge(bool[] has, int n, int i, int j)
        {
            for (int dj = -2; dj <= 2; dj++) for (int di = -2; di <= 2; di++)
            {
                int x = i + di, y = j + dj;
                if (x < 0 || y < 0 || x >= n || y >= n || !has[y * n + x]) return true;
            }
            return false;
        }

        /// <summary>Value noise with a ~12 m lattice, 0..1: big soft blobs, so the clumps come in patches and not in specks.</summary>
        static int Hash(int a, int b) { unchecked { uint h = (uint)(a * 73856093) ^ (uint)(b * 19349663); h ^= h >> 13; h *= 1274126177u; h ^= h >> 16; return (int)(h & 0x7fffffff); } }

        static float Noise(float x, float z)
        {
            const float S = 12f; x /= S; z /= S;
            int i = Mathf.FloorToInt(x), j = Mathf.FloorToInt(z); float fx = x - i, fz = z - j;
            fx = fx * fx * (3 - 2 * fx); fz = fz * fz * (3 - 2 * fz);
            return Mathf.Lerp(Mathf.Lerp(H(i, j), H(i + 1, j), fx), Mathf.Lerp(H(i, j + 1), H(i + 1, j + 1), fx), fz);
        }

        static float H(int i, int j)
        {
            unchecked
            {
                int h = i * 374761393 + j * 668265263;
                h = (h ^ (h >> 13)) * 1274126177;
                return ((h ^ (h >> 16)) & 0x7fffffff) / (float)0x7fffffff;
            }
        }

        /// <summary>Grass and flower cards as 4-bar atlases at 32 texels per metre: hard alpha, point filtered, no mips, and a
        /// 3-step ramp whose tip stays under the lit ground grass.</summary>
        static (Texture2D grass, Texture2D flower) Cards()
        {
            var rnd = new System.Random(3);
            return (Atlas(rnd, false), Atlas(rnd, true));
        }

        static Texture2D Atlas(System.Random rnd, bool blooms)
        {
            var px = new Color32[CardW * Variants * CardH];
            for (int v = 0; v < Variants; v++)
            {
                int ox = v * CardW;
                Blades(px, ox, 5 + rnd.Next(4), rnd);   // 5..8 fine blades per card
                if (blooms) Blooms(px, ox, rnd);
            }
            var t = new Texture2D(CardW * Variants, CardH, TextureFormat.RGBA32, false)
            { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp, anisoLevel = 0, name = blooms ? "EchoFlowerCards" : "EchoGrassCards" };
            t.SetPixels32(px); t.Apply(false, false); return t;
        }

        /// <summary>3-5 one-pixel blades fanning out from a narrow base, each its own height, the top pixel or two in the lit tip colour:
        /// the reference grass is a few long separate strokes with bright ends, not a filled silhouette.</summary>
        static void Blades(Color32[] px, int ox, int count, System.Random rnd)
        {
            for (int b = 0; b < count; b++)
            {
                float u = Mathf.Clamp((b + 0.5f) / count + ((float)rnd.NextDouble() - 0.5f) * 0.5f / count, 0.05f, 0.95f);
                float baseX = CardW * 0.5f + (u - 0.5f) * CardW * 0.3f, lean = (u - 0.5f) * (CardW - 3) + ((float)rnd.NextDouble() - 0.5f) * CardW * 0.15f;
                int top = Mathf.Clamp(Mathf.RoundToInt(CardH * (0.55f + 0.45f * Mathf.Sin(u * Mathf.PI)) * (0.75f + 0.3f * (float)rnd.NextDouble())), CardH / 3, CardH);
                for (int y = 0; y < top; y++)
                {
                    float t = y / (float)top;
                    int x = ox + Mathf.Clamp(Mathf.RoundToInt(baseX + lean * t * t), 0, CardW - 1);
                    var c = t > 0.86f ? Ramp[3] : t < 0.3f ? Ramp[0] : t < 0.62f ? Ramp[1] : Ramp[2];
                    px[y * CardW * Variants + x] = c;
                }
            }
        }

        /// <summary>2-3 single-pixel blooms sitting on a blade tip: white, pale yellow or lilac.</summary>
        static void Blooms(Color32[] px, int ox, System.Random rnd)
        {
            int want = 2 + rnd.Next(2);
            for (int k = 0, guard = 0; k < want && guard < 40; guard++)
            {
                int x = ox + 1 + rnd.Next(CardW - 2), y = -1;
                for (int yy = CardH - 1; yy >= CardH / 2 && y < 0; yy--) if (px[yy * CardW * Variants + x].a > 0) y = yy;
                if (y < 0) continue;
                px[y * CardW * Variants + x] = Petals[rnd.Next(Petals.Length)]; k++;
            }
        }

        /// <summary>Point-filtered, mip-less copy of a card texture so the wheat stops shimmering.</summary>
        static Texture PointCopy(Texture src)
        {
            if (!src) return null;
            var t = new Texture2D(src.width, src.height, TextureFormat.RGBA32, false)
            { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp, anisoLevel = 0, name = src.name + " (point)" };
            if (src is Texture2D s && s.isReadable) t.SetPixels32(s.GetPixels32());
            else
            {
                var rt = RenderTexture.GetTemporary(src.width, src.height, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
                var prev = RenderTexture.active; var prevFilter = src.filterMode; src.filterMode = FilterMode.Point;
                try { Graphics.Blit(src, rt); RenderTexture.active = rt; t.ReadPixels(new Rect(0, 0, src.width, src.height), 0, 0); }
                finally { src.filterMode = prevFilter; RenderTexture.active = prev; RenderTexture.ReleaseTemporary(rt); }
            }
            t.Apply(false, false); return t;
        }
    }
}
