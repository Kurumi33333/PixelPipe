using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace EchoDemo
{
    /// <summary>
    /// Direction 3B — Wind-Animated Heraldic Crimson &amp; Gold / Mistlamp Guild / Sanctuary Banners (OT2 Shots #1, #4, #6):
    /// - 22 strategic flagpoles (4.4m–5.6m turned dark-timber &amp; iron masts, stone/iron sockets, 1.05m crossbars, brass/gold spearhead finials);
    /// - Crisp 64x128 FilterMode.Point pixel-art swallowtail cloth pennants (0.82m x 2.45m, 4x10 grid) with woven cloth shading,
    ///   top hanging loops, antique gold border trim &amp; alpha-clipped swallowtail tails;
    /// - 3 phase-offset shared dynamic meshes updated in Update() at zero GC allocation, casting real fluttering URP shadows onto walls &amp; stairs.
    /// </summary>
    public sealed class EchoBanners : MonoBehaviour
    {
        public static void Boot()
        {
            if (UnityEngine.SceneManagement.SceneManager.GetActiveScene().name == "FxLab") return;
            var args = System.Environment.GetCommandLineArgs();
            if (System.Array.IndexOf(args, "-nostage") >= 0 || System.Array.IndexOf(args, "-nobanners") >= 0) return;
            if (EchoValleySceneManifest.IsAnyLoadedValleyBaked() || FindFirstObjectByType<EchoBanners>()) return;
            new GameObject("EchoBanners").AddComponent<EchoBanners>();
        }

#if UNITY_EDITOR
        public static EchoBanners BakeInEditor(Transform worldGenRoot, Texture2DArray tiles)
        {
            var go = new GameObject("EchoBanners");
            if (worldGenRoot) go.transform.SetParent(worldGenRoot, false);
            var eb = go.AddComponent<EchoBanners>();
            eb.isBaked = true;
            eb.BuildBannersImmediate(tiles);
            eb.ownedAssets.Clear(); // persisted into ValleyBaked*.asset by EchoValleyBaker
            return eb;
        }
#endif

        const int Beam = 1, Stone = 3, Iron = -3;
        const int SubStone = 0, SubTrim = 1, SubGold = 2;

        const int GridX = 4, GridY = 10;
        const int Cols = GridX + 1, Rows = GridY + 1; // 5 x 11 = 55 nodes -> 110 vertices (front + back)
        const float ClothW = 0.82f, ClothH = 2.45f;
        const int PhaseCount = 3;

        enum Variant { RoyalCrimson = 0, GuildIndigo = 1, SanctuaryVermilion = 2 }

        class PoleBuf
        {
            public readonly List<Vector3> v = new(), n = new();
            public readonly List<Vector2> uv = new();
            public readonly List<Vector4> t = new(), tile = new();
            public readonly List<int>[] subs = { new List<int>(), new List<int>(), new List<int>() };

            public void Box(int sub, Vector3 c, Vector3 r, Vector3 u, Vector3 f, Vector3 s, int layer, float size = 3f, float bump = 4f)
            {
                Vector3 hx = r * (s.x * 0.5f), hy = u * (s.y * 0.5f), hz = f * (s.z * 0.5f);
                void Quad(Vector3 nn, Vector3 ax, Vector3 ay)
                {
                    int idx = v.Count;
                    Vector3 nrm = nn.normalized, axN = ax.normalized, ayN = ay.normalized, o = c + nn;
                    Vector3[] pts = { o - ax - ay, o - ax + ay, o + ax + ay, o + ax - ay };
                    for (int k = 0; k < 4; k++)
                    {
                        v.Add(pts[k]); n.Add(nrm); uv.Add(new Vector2(0.5f, 0.5f));
                        t.Add(new Vector4(axN.x, axN.y, axN.z, 1f));
                        tile.Add(layer < 0 ? new Vector4(0f, 0f, layer, 0f) : new Vector4(Vector3.Dot(pts[k], axN) / size, Vector3.Dot(pts[k], ayN) / size, layer, bump));
                    }
                    bool flip = Vector3.Dot(Vector3.Cross(pts[1] - pts[0], pts[3] - pts[0]), nrm) < 0f;
                    if (flip)
                    {
                        subs[sub].Add(idx); subs[sub].Add(idx + 2); subs[sub].Add(idx + 1);
                        subs[sub].Add(idx); subs[sub].Add(idx + 3); subs[sub].Add(idx + 2);
                    }
                    else
                    {
                        subs[sub].Add(idx); subs[sub].Add(idx + 1); subs[sub].Add(idx + 2);
                        subs[sub].Add(idx); subs[sub].Add(idx + 2); subs[sub].Add(idx + 3);
                    }
                }
                Quad(hz, hx, hy); Quad(-hz, -hx, hy); Quad(hx, -hz, hy); Quad(-hx, hz, hy); Quad(hy, -hx, hz); Quad(-hy, hx, hz);
            }

            public void Brace(int sub, Vector3 p0, Vector3 p1, Vector3 refSide, float w, float h, int layer)
            {
                Vector3 d = p1 - p0;
                float len = d.magnitude;
                if (len < 0.02f) return;
                d /= len;
                Vector3 r = Vector3.ProjectOnPlane(refSide, d);
                if (r.sqrMagnitude < 1e-4f) r = Vector3.Cross(Vector3.up, d);
                r.Normalize();
                Vector3 u = Vector3.Cross(d, r).normalized;
                Box(sub, (p0 + p1) * 0.5f, r, u, d, new Vector3(w, h, len), layer);
            }

            public void SpearPyramid(int sub, Vector3 baseC, Vector3 r, Vector3 f, float baseW, float h, bool inverted = false)
            {
                float hw = baseW * 0.5f;
                Vector3 apex = baseC + Vector3.up * (inverted ? -h : h);
                Vector3 p00 = baseC - r * hw - f * hw, p10 = baseC + r * hw - f * hw;
                Vector3 p11 = baseC + r * hw + f * hw, p01 = baseC - r * hw + f * hw;
                void Tri(Vector3 a, Vector3 b, Vector3 cPt, Vector3 hint)
                {
                    Vector3 rawN = Vector3.Cross(b - a, cPt - a);
                    if (rawN.sqrMagnitude < 1e-8f) return;
                    if (Vector3.Dot(rawN, hint) < 0f) { var tmp = b; b = cPt; cPt = tmp; rawN = -rawN; }
                    Vector3 nrm = rawN.normalized;
                    int idx = v.Count;
                    v.Add(a); v.Add(b); v.Add(cPt);
                    for (int k = 0; k < 3; k++)
                    {
                        n.Add(nrm); uv.Add(new Vector2(0.5f, 0.5f));
                        t.Add(new Vector4(r.x, r.y, r.z, 1f));
                        tile.Add(new Vector4(0f, 0f, Iron, 0f));
                    }
                    subs[sub].Add(idx); subs[sub].Add(idx + 1); subs[sub].Add(idx + 2);
                }
                float upSgn = inverted ? -1f : 1f;
                Tri(p00, apex, p10, -f + Vector3.up * upSgn);
                Tri(p10, apex, p11,  r + Vector3.up * upSgn);
                Tri(p11, apex, p01,  f + Vector3.up * upSgn);
                Tri(p01, apex, p00, -r + Vector3.up * upSgn);
            }

            public Mesh ToMesh(string name)
            {
                var m = new Mesh { name = name, indexFormat = IndexFormat.UInt32 };
                m.SetVertices(v); m.SetNormals(n); m.SetUVs(0, uv); m.SetTangents(t); m.SetUVs(3, tile);
                m.subMeshCount = subs.Length;
                for (int s = 0; s < subs.Length; s++) m.SetTriangles(subs[s], s, false);
                m.RecalculateBounds();
                return m;
            }
        }

        struct BannerSpec
        {
            public Vector3 pos;
            public float yaw;
            public float poleH;
            public Variant variant;
            public float sinkDepth;
            public float wallBracketBack; // > 0 when corbelled off a vertical fortress tower wall
        }

        [SerializeField] bool isBaked;
        readonly List<UnityEngine.Object> ownedAssets = new();
        Mesh[] clothMeshes;
        List<Vector3>[] clothVerts;
        List<Vector3>[] clothNorms;
        readonly Vector3[] gridScratch = new Vector3[Cols * Rows];
        readonly Vector3[] normScratch = new Vector3[Cols * Rows];
        bool ready;

        IEnumerator Start()
        {
            if (isBaked)
            {
                BindBakedBannerCloths();
                yield break;
            }

            yield return new WaitForSecondsRealtime(1.5f);
            if (!EchoTerrain.Active) { Destroy(gameObject); yield break; }

            Texture2DArray tiles = null;
            for (int i = 0; i < 6 && !tiles; i++)
            {
                foreach (var a in Resources.FindObjectsOfTypeAll<Texture2DArray>())
                    if (a && a.name == "EchoTiles") { tiles = a; break; }
                if (!tiles) yield return new WaitForSecondsRealtime(0.15f);
            }
            if (!BuildBannersImmediate(tiles))
                Destroy(gameObject);
        }

        void BindBakedBannerCloths()
        {
            clothMeshes = new Mesh[PhaseCount];
            clothVerts = new List<Vector3>[PhaseCount];
            clothNorms = new List<Vector3>[PhaseCount];
            for (int p = 0; p < PhaseCount; p++)
                clothMeshes[p] = CreateClothPrototypeMesh(p, out clothVerts[p], out clothNorms[p]);
            UpdateAllClothMeshes(0f);

            var tb = transform.Find("TownBanners");
            if (tb)
            {
                int idx = 0;
                for (int i = 0; i < tb.childCount; i++)
                {
                    var ch = tb.GetChild(i);
                    if (!ch || !ch.name.StartsWith("BannerCloth_")) continue;
                    var mf = ch.GetComponent<MeshFilter>();
                    if (mf) mf.sharedMesh = clothMeshes[idx % PhaseCount];
                    idx++;
                }
            }
            ready = true;
        }

        bool BuildBannersImmediate(Texture2DArray tiles)
        {
            Material kit = null;
            foreach (var m in Resources.FindObjectsOfTypeAll<Material>())
                if (m && m.shader && m.shader.name == "Echo/KitLit") { kit = m; break; }

            var urpLit = Shader.Find("Universal Render Pipeline/Lit");
            if (!urpLit && kit) urpLit = kit.shader;
            if (!urpLit) return false;

            Material MakePoleMat(string name, Color col, float smooth, float metal = 0f)
            {
                if (kit && tiles)
                {
                    var m = new Material(kit) { name = name };
                    m.EnableKeyword("_ECHO_MATTILES");
                    m.SetTexture("_EchoTiles", tiles);
                    m.SetTexture("_BaseMap", Texture2D.whiteTexture);
                    m.SetColor("_BaseColor", col);
                    m.DisableKeyword("_SPECULARHIGHLIGHTS_OFF");
                    m.DisableKeyword("_ENVIRONMENTREFLECTIONS_OFF");
                    if (m.HasProperty("_SpecularHighlights")) m.SetFloat("_SpecularHighlights", 1f);
                    if (m.HasProperty("_EnvironmentReflections")) m.SetFloat("_EnvironmentReflections", 1f);
                    if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", smooth);
                    ownedAssets.Add(m);
                    return m;
                }
                var fb = new Material(urpLit) { name = name };
                fb.SetColor("_BaseColor", col);
                fb.SetFloat("_Smoothness", smooth);
                fb.SetFloat("_Metallic", metal);
                ownedAssets.Add(fb);
                return fb;
            }

            var matPoleStone = MakePoleMat("BannerPoleStone", new Color(0.56f, 0.52f, 0.46f), 0.04f);
            var matPoleTrim  = MakePoleMat("BannerPoleTrim",  new Color(0.25f, 0.23f, 0.24f), 0.06f);
            var matPoleGold  = MakePoleMat("BannerPoleGold",  new Color(0.84f, 0.64f, 0.26f), 0.46f, 0.75f);

            var texRoyal     = BuildHeraldicTexture("BannerTex_RoyalCrimson",   Variant.RoyalCrimson);
            var texGuild     = BuildHeraldicTexture("BannerTex_GuildIndigo",    Variant.GuildIndigo);
            var texSanctuary = BuildHeraldicTexture("BannerTex_SanctuaryGold",  Variant.SanctuaryVermilion);

            Material MakeClothMat(string name, Texture2D tex)
            {
                var m = new Material(urpLit) { name = name };
                m.SetTexture("_BaseMap", tex);
                m.SetColor("_BaseColor", Color.white);
                if (m.HasProperty("_Surface")) m.SetFloat("_Surface", 0f);
                if (m.HasProperty("_AlphaClip")) m.SetFloat("_AlphaClip", 1f);
                if (m.HasProperty("_Cutoff")) m.SetFloat("_Cutoff", 0.45f);
                m.EnableKeyword("_ALPHATEST_ON");
                m.renderQueue = (int)RenderQueue.AlphaTest;
                if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", 0.04f);
                if (m.HasProperty("_Metallic")) m.SetFloat("_Metallic", 0f);
                if (m.HasProperty("_SpecularHighlights")) m.SetFloat("_SpecularHighlights", 0f);
                m.EnableKeyword("_SPECULARHIGHLIGHTS_OFF");
                ownedAssets.Add(m);
                return m;
            }

            Material[] clothMats =
            {
                MakeClothMat("BannerCloth_RoyalCrimson",   texRoyal),
                MakeClothMat("BannerCloth_GuildIndigo",    texGuild),
                MakeClothMat("BannerCloth_SanctuaryGold",  texSanctuary),
            };

            clothMeshes = new Mesh[PhaseCount];
            clothVerts = new List<Vector3>[PhaseCount];
            clothNorms = new List<Vector3>[PhaseCount];
            for (int p = 0; p < PhaseCount; p++)
                clothMeshes[p] = CreateClothPrototypeMesh(p, out clothVerts[p], out clothNorms[p]);

            UpdateAllClothMeshes(0f);

            var specs = GatherStrategicPlacements();
            var pb = new PoleBuf();
            var root = new GameObject("TownBanners").transform;
            root.SetParent(transform, false);

            for (int i = 0; i < specs.Count; i++)
            {
                var sp = specs[i];
                Vector3 crossbarAnchor = AddFlagpole(pb, sp);

                var cGo = new GameObject($"BannerCloth_{i:00}_{sp.variant}");
                cGo.transform.SetParent(root, false);
                cGo.transform.SetPositionAndRotation(crossbarAnchor, Quaternion.Euler(0f, sp.yaw, 0f));
                var mf = cGo.AddComponent<MeshFilter>();
                mf.sharedMesh = clothMeshes[i % PhaseCount];
                var mr = cGo.AddComponent<MeshRenderer>();
                mr.sharedMaterial = clothMats[(int)sp.variant];
                mr.shadowCastingMode = ShadowCastingMode.On;
                mr.receiveShadows = true;
            }

            var polesGo = new GameObject("BannerFlagpoles");
            polesGo.transform.SetParent(root, false);
            var poleMesh = pb.ToMesh("BannerFlagpolesMesh");
            ownedAssets.Add(poleMesh);
            polesGo.AddComponent<MeshFilter>().sharedMesh = poleMesh;
            var pmr = polesGo.AddComponent<MeshRenderer>();
            pmr.sharedMaterials = new[] { matPoleStone, matPoleTrim, matPoleGold };
            pmr.shadowCastingMode = ShadowCastingMode.On;
            pmr.receiveShadows = true;

            ready = true;
            Debug.Log($"[EchoBanners] Placed {specs.Count} wind-animated heraldic banners (3 shared dynamic phases, 64x128 pixel-art crests, URP cast shadows ON)");
            return true;
        }

        void Update()
        {
            if (!ready || clothVerts == null || clothNorms == null || clothMeshes == null || EchoInterior.Inside) return;
            UpdateAllClothMeshes(Time.time);
        }

        void OnDestroy()
        {
            for (int i = 0; i < ownedAssets.Count; i++)
                if (ownedAssets[i]) EchoWorldState.SafeDestroy(ownedAssets[i]);
            ownedAssets.Clear();
        }

        // ========================================================================================================
        // Strategic Placements (22 Banners across the Valley)
        // ========================================================================================================
        static List<BannerSpec> GatherStrategicPlacements()
        {
            var list = new List<BannerSpec>(24);

            // Helper for south-facing retaining-wall crest banners so they snap cleanly onto the upper terrace lip (never dropping to lower terrace)
            Vector3 CrestPos(float x, float z, float northSearch = 1.6f)
            {
                float bestY = EchoTerrain.Height(x, z);
                float bestZ = z;
                for (float dz = 0.35f; dz <= northSearch + 0.01f; dz += 0.35f)
                {
                    float h = EchoTerrain.Height(x, z + dz);
                    if (h > bestY + 0.35f) { bestY = h; bestZ = z + dz; }
                }
                return new Vector3(x, bestY, bestZ);
            }

            Vector3 GroundPos(float x, float z) => new Vector3(x, EchoTerrain.Height(x, z), z);

            // 1) 2 Royal Crimson-Gold banners flanking bottom newel piers of S1 Grand Chapel Stairs (clear of [-9.65..-1.15] approach)
            list.Add(new BannerSpec { pos = GroundPos(-10.15f, 13.20f), yaw = 180f, poleH = 5.15f, variant = Variant.RoyalCrimson, sinkDepth = 0.70f });
            list.Add(new BannerSpec { pos = GroundPos( -0.65f, 13.20f), yaw = 180f, poleH = 5.15f, variant = Variant.RoyalCrimson, sinkDepth = 0.70f });

            // 2) 2 Royal Crimson-Gold banners flanking top S1 Threshold Gate (outside [-10.93..+0.13] Gate Piers)
            list.Add(new BannerSpec { pos = CrestPos(-11.30f, 26.80f, 1.2f), yaw = 180f, poleH = 5.45f, variant = Variant.RoyalCrimson, sinkDepth = 1.35f });
            list.Add(new BannerSpec { pos = CrestPos(  0.50f, 26.80f, 1.2f), yaw = 180f, poleH = 5.45f, variant = Variant.RoyalCrimson, sinkDepth = 1.35f });

            // 3) 6 Royal Crimson-Gold banners along +5.15m Chapel Citadel retaining wall crest (OT2 Shot #4 rampart line) & Shrine S3 stair piers
            list.Add(new BannerSpec { pos = CrestPos(-26.00f, 25.40f, 1.8f), yaw = 180f, poleH = 4.95f, variant = Variant.RoyalCrimson, sinkDepth = 1.65f });
            list.Add(new BannerSpec { pos = CrestPos(-18.00f, 25.40f, 1.8f), yaw = 180f, poleH = 4.95f, variant = Variant.RoyalCrimson, sinkDepth = 1.65f });
            list.Add(new BannerSpec { pos = CrestPos(  5.00f, 25.40f, 1.8f), yaw = 180f, poleH = 4.95f, variant = Variant.RoyalCrimson, sinkDepth = 1.65f });
            list.Add(new BannerSpec { pos = CrestPos( 10.50f, 25.40f, 1.8f), yaw = 180f, poleH = 4.95f, variant = Variant.RoyalCrimson, sinkDepth = 1.65f });
            // S3 Upper Shrine Stair bottom piers (strictly outside S3 chute [-14.4..-6.6])
            list.Add(new BannerSpec { pos = GroundPos(-14.55f, 54.20f), yaw = 180f, poleH = 4.80f, variant = Variant.RoyalCrimson, sinkDepth = 0.85f });
            list.Add(new BannerSpec { pos = GroundPos( -6.45f, 54.20f), yaw = 180f, poleH = 4.80f, variant = Variant.RoyalCrimson, sinkDepth = 0.85f });

            // 4) 4 Royal Crimson-Gold banners crowning the twin North Curtain Gatehouse Watchtowers (corbelled cleanly south of flared eaves)
            const float kM = EchoTerraceScene.MapScale;
            const float wallZ = 51.5f * kM;
            const float mainGateX = -2.0f * kM, mainGateGap = 5.4f;
            float txL = mainGateX - mainGateGap * 0.5f - 1.8f; // -8.0f
            float txR = mainGateX + mainGateGap * 0.5f + 1.8f; // +1.0f
            float tzTower = wallZ - 0.5f;                      // 89.625f
            float gyTL = EchoTerrain.Ground(txL, tzTower);
            float gyTR = EchoTerrain.Ground(txR, tzTower);
            float bannerZ = tzTower - 3.45f; // 86.175f -> clears tower flared roof skirt (86.55f) while anchored by stone corbel into shaft (87.55f)
            list.Add(new BannerSpec { pos = new Vector3(txL - 1.55f, gyTL + 7.25f, bannerZ), yaw = 180f, poleH = 5.10f, variant = Variant.RoyalCrimson, sinkDepth = 0.65f, wallBracketBack = 1.48f });
            list.Add(new BannerSpec { pos = new Vector3(txL + 1.55f, gyTL + 7.25f, bannerZ), yaw = 180f, poleH = 5.10f, variant = Variant.RoyalCrimson, sinkDepth = 0.65f, wallBracketBack = 1.48f });
            list.Add(new BannerSpec { pos = new Vector3(txR - 1.55f, gyTR + 7.25f, bannerZ), yaw = 180f, poleH = 5.10f, variant = Variant.RoyalCrimson, sinkDepth = 0.65f, wallBracketBack = 1.48f });
            list.Add(new BannerSpec { pos = new Vector3(txR + 1.55f, gyTR + 7.25f, bannerZ), yaw = 180f, poleH = 5.10f, variant = Variant.RoyalCrimson, sinkDepth = 0.65f, wallBracketBack = 1.48f });

            // 5) 6 Mistlamp Guild Indigo-Amber banners: West Promontory bastion, outside 03_旅舍 Inn, outside 07_冒险者公会 Guild & S4 Guild stair piers
            list.Add(new BannerSpec { pos = CrestPos(-15.20f, -21.80f, 1.2f), yaw = 165f, poleH = 4.75f, variant = Variant.GuildIndigo, sinkDepth = 1.35f });
            list.Add(new BannerSpec { pos = GroundPos(-15.60f,  -8.85f),      yaw = 162f, poleH = 4.65f, variant = Variant.GuildIndigo, sinkDepth = 0.85f });

            if (TryFindBuildingBannerSpot("03_旅舍", new Vector3(0f, 0f, -2f), 1f, out var innPos, out float innYaw))
                list.Add(new BannerSpec { pos = innPos, yaw = innYaw, poleH = 4.85f, variant = Variant.GuildIndigo, sinkDepth = 0.75f });
            else
                list.Add(new BannerSpec { pos = GroundPos(13.60f, 13.80f), yaw = 218f, poleH = 4.85f, variant = Variant.GuildIndigo, sinkDepth = 0.75f });

            if (TryFindBuildingBannerSpot("07_冒险者公会", new Vector3(-59.5f, 0f, 28f), -1f, out var guildPos, out float guildYaw))
                list.Add(new BannerSpec { pos = guildPos, yaw = guildYaw, poleH = 4.90f, variant = Variant.GuildIndigo, sinkDepth = 0.75f });
            else
                list.Add(new BannerSpec { pos = GroundPos(-53.50f, 40.50f), yaw = 180f, poleH = 4.90f, variant = Variant.GuildIndigo, sinkDepth = 0.75f });

            // S4 Guild Stair bottom piers (strictly outside S4 chute [-64.1..-54.9])
            list.Add(new BannerSpec { pos = GroundPos(-64.45f, 30.20f), yaw = 180f, poleH = 4.75f, variant = Variant.GuildIndigo, sinkDepth = 0.80f });
            list.Add(new BannerSpec { pos = GroundPos(-54.55f, 30.20f), yaw = 180f, poleH = 4.75f, variant = Variant.GuildIndigo, sinkDepth = 0.80f });

            // 6) 2 Eastern Sanctuary Vermilion-Gold banners flanking S6 Eastern Sanctuary Temple Stairs
            list.Add(new BannerSpec { pos = GroundPos(57.80f, -112.85f), yaw = 205f, poleH = 5.10f, variant = Variant.SanctuaryVermilion, sinkDepth = 0.85f });
            list.Add(new BannerSpec { pos = GroundPos(57.80f, -104.15f), yaw = 205f, poleH = 5.10f, variant = Variant.SanctuaryVermilion, sinkDepth = 0.85f });

            return list;
        }

        static bool TryFindBuildingBannerSpot(string prefix, Vector3 focalPt, float cornerSign, out Vector3 worldPos, out float yaw)
        {
            worldPos = default;
            yaw = 180f;
            foreach (var r in FindObjectsByType<MeshRenderer>(FindObjectsSortMode.None))
            {
                if (!r || !r.enabled || !r.gameObject.activeInHierarchy) continue;
                if (r.name.Contains("(StageCluster)") || r.name.StartsWith("Kit_")) continue;
                bool match = r.name.StartsWith(prefix) || (r.transform.parent && r.transform.parent.name.StartsWith(prefix));
                if (!match) continue;

                Transform rootTr = (r.transform.parent && r.transform.parent.name.StartsWith(prefix)) ? r.transform.parent : r.transform;
                Bounds b = r.bounds;
                foreach (var cr in rootTr.GetComponentsInChildren<MeshRenderer>(false))
                    if (cr && !cr.name.StartsWith("Kit_") && cr.name != "House details" && !cr.name.StartsWith("Window")) b.Encapsulate(cr.bounds);

                Quaternion yRot = Quaternion.Euler(0f, rootTr.eulerAngles.y, 0f);
                Vector3 axX = yRot * Vector3.right, axZ = yRot * Vector3.forward;
                Vector3 toFocal = new Vector3(focalPt.x - b.center.x, 0f, focalPt.z - b.center.z);
                if (prefix == "07_冒险者公会" && b.center.x > -30f) toFocal = new Vector3(-b.center.x, 0f, -b.center.z);
                toFocal = toFocal.sqrMagnitude > 0.1f ? toFocal.normalized : Vector3.back;

                Vector3[] dirs = { -axZ, axZ, -axX, axX };
                Vector3 bestOut = dirs[0];
                float bestDot = -2f;
                for (int i = 0; i < 4; i++)
                {
                    float d = Vector3.Dot(dirs[i], toFocal);
                    if (d > bestDot) { bestDot = d; bestOut = dirs[i]; }
                }
                Vector3 right = Vector3.Cross(Vector3.up, bestOut).normalized;
                float halfDepth = Mathf.Abs(bestOut.x) * b.extents.x + Mathf.Abs(bestOut.z) * b.extents.z;
                float halfWidth = Mathf.Abs(right.x) * b.extents.x + Mathf.Abs(right.z) * b.extents.z;

                // Place outside front facade corner so doorway & road remain 100% clear
                foreach (float sgn in new[] { cornerSign, -cornerSign })
                {
                    Vector3 cand = new Vector3(b.center.x, 0f, b.center.z) + bestOut * (halfDepth + 0.95f) + right * (sgn * (halfWidth * 0.72f));
                    if (EchoTerraceScene.IsStairChute(cand.x, cand.z)) continue;
                    cand.y = EchoTerrain.Height(cand.x, cand.z);
                    worldPos = cand;
                    yaw = Mathf.Atan2(bestOut.x, bestOut.z) * Mathf.Rad2Deg;
                    return true;
                }
            }
            return false;
        }

        // ========================================================================================================
        // Turned Dark-Timber & Iron Flagpole Builder (Returns Crossbar Suspension Anchor)
        // ========================================================================================================
        static Vector3 AddFlagpole(PoleBuf pb, BannerSpec sp)
        {
            Quaternion rot = Quaternion.Euler(0f, sp.yaw, 0f);
            Vector3 fwd = rot * Vector3.forward;
            Vector3 right = rot * Vector3.right;
            Vector3 basePos = sp.pos;
            float h = sp.poleH;

            // 1. Stone & Iron Socket Plinth (sunk deeply to prevent slope/crest air gaps)
            float sink = Mathf.Max(0.55f, sp.sinkDepth);
            float plinthTop = 0.42f;
            pb.Box(SubStone, basePos + Vector3.up * ((plinthTop - sink) * 0.5f), right, Vector3.up, fwd, new Vector3(0.54f, plinthTop + sink, 0.54f), Stone);
            pb.Box(SubStone, basePos + Vector3.up * (plinthTop + 0.06f), right, Vector3.up, fwd, new Vector3(0.42f, 0.12f, 0.42f), Stone);
            pb.Box(SubTrim,  basePos + Vector3.up * (plinthTop + 0.22f), right, Vector3.up, fwd, new Vector3(0.22f, 0.24f, 0.22f), Iron);

            // Optional corbelled stone & iron wall-bracket anchoring elevated tower banners into fortress masonry
            if (sp.wallBracketBack > 0.1f)
            {
                float wb = sp.wallBracketBack;
                pb.Box(SubStone, basePos - fwd * (wb * 0.5f) - Vector3.up * 0.12f, right, Vector3.up, fwd, new Vector3(0.46f, 0.34f, wb + 0.30f), Stone);
                pb.Brace(SubTrim, basePos - fwd * (wb + 0.05f) - Vector3.up * 0.95f, basePos - Vector3.up * 0.18f, right, 0.18f, 0.18f, Iron);
            }

            // 2. Turned Two-Stage Dark-Timber Flagpole Mast + Forged Iron Collars
            float lowH = h * 0.54f;
            float upH  = h - lowH;
            pb.Box(SubTrim, basePos + Vector3.up * (lowH * 0.5f), right, Vector3.up, fwd, new Vector3(0.145f, lowH, 0.145f), Beam);
            pb.Box(SubTrim, basePos + Vector3.up * lowH, right, Vector3.up, fwd, new Vector3(0.18f, 0.09f, 0.18f), Iron);
            pb.Box(SubTrim, basePos + Vector3.up * (lowH + upH * 0.5f), right, Vector3.up, fwd, new Vector3(0.115f, upH, 0.115f), Beam);
            pb.Box(SubTrim, basePos + Vector3.up * (h - 0.08f), right, Vector3.up, fwd, new Vector3(0.15f, 0.08f, 0.15f), Iron);

            // 3. Horizontal 1.05m Crossbar held 0.24m forward of mast + diagonal wrought-iron stays + brass end-caps
            float crossY = basePos.y + h - 0.44f;
            const float armOut = 0.24f;
            Vector3 mastCross = new Vector3(basePos.x, crossY, basePos.z);
            Vector3 crossCenter = mastCross + fwd * armOut;

            pb.Box(SubTrim, mastCross + fwd * (armOut * 0.5f), right, Vector3.up, fwd, new Vector3(0.065f, 0.065f, armOut + 0.08f), Iron);
            pb.Brace(SubTrim, mastCross - Vector3.up * 0.32f + fwd * 0.02f, crossCenter - Vector3.up * 0.02f, right, 0.045f, 0.045f, Iron);

            const float crossW = 1.05f;
            pb.Box(SubTrim, crossCenter, right, Vector3.up, fwd, new Vector3(crossW, 0.075f, 0.075f), Beam);
            foreach (float sx in new[] { -1f, 1f })
            {
                Vector3 endP = crossCenter + right * (sx * (crossW * 0.5f + 0.04f));
                pb.Box(SubGold, endP, right, Vector3.up, fwd, new Vector3(0.10f, 0.10f, 0.10f), Iron);
                pb.Brace(SubTrim, mastCross + Vector3.up * 0.34f, crossCenter + right * (sx * 0.38f) + Vector3.up * 0.02f, fwd, 0.026f, 0.026f, Iron);
            }

            // 4. Spearhead Brass/Gold Finial at Mast Peak
            Vector3 peak = basePos + Vector3.up * h;
            pb.Box(SubGold, peak + Vector3.up * 0.07f, right, Vector3.up, fwd, new Vector3(0.16f, 0.14f, 0.16f), Iron);
            pb.SpearPyramid(SubGold, peak + Vector3.up * 0.22f, right, fwd, 0.15f, 0.10f, true);
            pb.SpearPyramid(SubGold, peak + Vector3.up * 0.22f, right, fwd, 0.15f, 0.38f, false);

            return crossCenter - Vector3.up * 0.025f;
        }

        // ========================================================================================================
        // 3-Phase Dynamic Cloth Mesh Creation & Zero-GC Wind Update
        // ========================================================================================================
        Mesh CreateClothPrototypeMesh(int phaseIndex, out List<Vector3> vertsOut, out List<Vector3> normsOut)
        {
            const int nodeCount = Cols * Rows;
            const int totalVerts = nodeCount * 2;
            vertsOut = new List<Vector3>(totalVerts);
            normsOut = new List<Vector3>(totalVerts);
            var uvs = new List<Vector2>(totalVerts);
            var tans = new List<Vector4>(totalVerts);
            var tris = new List<int>(GridX * GridY * 12);

            for (int side = 0; side < 2; side++)
            {
                float tSign = side == 0 ? 1f : -1f;
                for (int iy = 0; iy < Rows; iy++)
                {
                    float vTex = 1f - iy / (float)GridY;
                    for (int ix = 0; ix < Cols; ix++)
                    {
                        float uTex = ix / (float)GridX;
                        vertsOut.Add(Vector3.zero);
                        normsOut.Add(side == 0 ? Vector3.forward : Vector3.back);
                        uvs.Add(new Vector2(uTex, vTex));
                        tans.Add(new Vector4(1f, 0f, 0f, tSign));
                    }
                }
            }

            // Front face (+Z outward normal) & Back face (-Z outward normal) with clean opposite winding
            for (int iy = 0; iy < GridY; iy++)
            {
                for (int ix = 0; ix < GridX; ix++)
                {
                    int a = iy * Cols + ix;
                    int b = a + 1;
                    int c = a + Cols;
                    int d = c + 1;

                    // Front face (viewed from +Z: right = -X or +X; Cross(c - a, b - a) = (0,-1,0) x (1,0,0) = (0,0,1) = +Z!)
                    tris.Add(a); tris.Add(c); tris.Add(b);
                    tris.Add(b); tris.Add(c); tris.Add(d);

                    // Back face (offset by nodeCount, Cross(b - a, c - a) = (0,0,-1) = -Z!)
                    int ba = a + nodeCount, bb = b + nodeCount, bc = c + nodeCount, bd = d + nodeCount;
                    tris.Add(ba); tris.Add(bb); tris.Add(bc);
                    tris.Add(bb); tris.Add(bd); tris.Add(bc);
                }
            }

            var m = new Mesh { name = $"BannerClothProto_Phase{phaseIndex}" };
            m.MarkDynamic();
            m.SetVertices(vertsOut);
            m.SetNormals(normsOut);
            m.SetUVs(0, uvs);
            m.SetTangents(tans);
            m.SetTriangles(tris, 0, false);
            m.bounds = new Bounds(new Vector3(0f, -ClothH * 0.5f, 0f), new Vector3(ClothW + 0.65f, ClothH + 0.45f, 1.15f));
            ownedAssets.Add(m);
            return m;
        }

        void UpdateAllClothMeshes(float time)
        {
            const int nodeCount = Cols * Rows;
            for (int p = 0; p < PhaseCount; p++)
            {
                float phase = p * 2.0943951f; // 120 deg phase spacing across the 3 shared prototypes
                float gust = 0.5f + 0.5f * Mathf.Sin(time * 0.78f + phase * 0.65f);

                for (int iy = 0; iy < Rows; iy++)
                {
                    float d = iy / (float)GridY; // 0 at crossbar -> 1 at swallowtail tip
                    float env = d * (0.34f + 0.66f * d);
                    float belly = Mathf.Sin(d * 2.55f) * (0.075f + 0.065f * gust);

                    for (int ix = 0; ix < Cols; ix++)
                    {
                        float u = ix / (float)GridX;
                        float x0 = (u - 0.5f) * ClothW;
                        float y0 = -d * ClothH;

                        float w1 = Mathf.Sin(time * 2.45f - d * 3.90f + u * 1.15f + phase) * 0.165f;
                        float w2 = Mathf.Sin(time * 5.10f - d * 7.40f - u * 2.35f + phase * 1.7f) * 0.052f;
                        float dz = Mathf.Max(-0.14f, env * (belly + w1 + w2));
                        float dx = env * d * Mathf.Sin(time * 1.88f - d * 2.75f + phase) * 0.055f;
                        float dy = env * Mathf.Abs(w1) * 0.055f;

                        gridScratch[iy * Cols + ix] = new Vector3(x0 + dx, y0 + dy, dz);
                    }
                }

                // Compute smooth analytical finite-difference normals across the 5x11 grid
                for (int iy = 0; iy < Rows; iy++)
                {
                    int iyU = iy > 0 ? iy - 1 : 0;
                    int iyD = iy < GridY ? iy + 1 : GridY;
                    for (int ix = 0; ix < Cols; ix++)
                    {
                        int ixL = ix > 0 ? ix - 1 : 0;
                        int ixR = ix < GridX ? ix + 1 : GridX;
                        Vector3 dDown = gridScratch[iyD * Cols + ix] - gridScratch[iyU * Cols + ix];
                        Vector3 dRight = gridScratch[iy * Cols + ixR] - gridScratch[iy * Cols + ixL];
                        Vector3 nrm = Vector3.Cross(dDown, dRight).normalized;
                        if (nrm.sqrMagnitude < 0.01f) nrm = Vector3.forward;
                        normScratch[iy * Cols + ix] = nrm;
                    }
                }

                var vList = clothVerts[p];
                var nList = clothNorms[p];
                for (int k = 0; k < nodeCount; k++)
                {
                    Vector3 pos = gridScratch[k];
                    Vector3 nrm = normScratch[k];
                    vList[k] = pos + nrm * 0.004f;
                    nList[k] = nrm;
                    vList[k + nodeCount] = pos - nrm * 0.004f;
                    nList[k + nodeCount] = -nrm;
                }

                var mesh = clothMeshes[p];
                mesh.SetVertices(vList);
                mesh.SetNormals(nList);
            }
        }

        // ========================================================================================================
        // Crisp 64x128 FilterMode.Point Pixel-Art Heraldic Pennant Texture Generator
        // ========================================================================================================
        Texture2D BuildHeraldicTexture(string name, Variant variant)
        {
            const int W = 64, H = 128;
            var tex = new Texture2D(W, H, TextureFormat.RGBA32, false)
            {
                name = name,
                filterMode = FilterMode.Point,
                wrapMode = TextureWrapMode.Clamp
            };
            ownedAssets.Add(tex);

            Color clothBase, clothDark, clothLight, trimGold, trimHi, trimShadow, accentSub;
            switch (variant)
            {
                case Variant.RoyalCrimson:
                    clothBase  = new Color(0.56f, 0.10f, 0.12f, 1f);
                    clothDark  = new Color(0.35f, 0.05f, 0.07f, 1f);
                    clothLight = new Color(0.69f, 0.16f, 0.18f, 1f);
                    trimGold   = new Color(0.88f, 0.70f, 0.27f, 1f);
                    trimHi     = new Color(0.99f, 0.90f, 0.56f, 1f);
                    trimShadow = new Color(0.58f, 0.40f, 0.12f, 1f);
                    accentSub  = new Color(0.24f, 0.06f, 0.08f, 1f);
                    break;
                case Variant.GuildIndigo:
                    clothBase  = new Color(0.12f, 0.18f, 0.32f, 1f);
                    clothDark  = new Color(0.07f, 0.10f, 0.20f, 1f);
                    clothLight = new Color(0.18f, 0.27f, 0.45f, 1f);
                    trimGold   = new Color(0.90f, 0.61f, 0.21f, 1f);
                    trimHi     = new Color(1.00f, 0.85f, 0.48f, 1f);
                    trimShadow = new Color(0.54f, 0.33f, 0.10f, 1f);
                    accentSub  = new Color(0.08f, 0.25f, 0.30f, 1f);
                    break;
                default: // SanctuaryVermilion
                    clothBase  = new Color(0.50f, 0.12f, 0.14f, 1f);
                    clothDark  = new Color(0.31f, 0.06f, 0.08f, 1f);
                    clothLight = new Color(0.64f, 0.18f, 0.19f, 1f);
                    trimGold   = new Color(0.89f, 0.73f, 0.31f, 1f);
                    trimHi     = new Color(0.99f, 0.92f, 0.62f, 1f);
                    trimShadow = new Color(0.55f, 0.41f, 0.14f, 1f);
                    accentSub  = new Color(0.11f, 0.30f, 0.31f, 1f);
                    break;
            }

            var px = new Color32[W * H];

            for (int y = 0; y < H; y++)
            {
                float tFromTop = (H - 1 - y) / (float)(H - 1);
                // Slight heroic pennant taper from width 60px at top down to 50px near tails
                float halfSpan = Mathf.Lerp(29.5f, 24.5f, tFromTop);
                float leftEdge = 31.5f - halfSpan;
                float rightEdge = 31.5f + halfSpan;

                for (int x = 0; x < W; x++)
                {
                    bool inside = x >= leftEdge && x <= rightEdge;

                    // Top crossbar hanging loops (y in [121..127]: 5 cloth tabs with daylight gaps between them!)
                    if (inside && y >= 121)
                    {
                        bool inLoop = (x >= 4 && x <= 10) || (x >= 16 && x <= 22) || (x >= 29 && x <= 34) || (x >= 41 && x <= 47) || (x >= 53 && x <= 59);
                        if (!inLoop) inside = false;
                    }

                    // Deep Swallowtail V-Notch (y in [0..38]: cuts upward from tips at y=2 to center notch apex at y=38)
                    float notchHalfW = -1f;
                    if (y < 38)
                    {
                        notchHalfW = (38f - y) * 0.56f;
                        if (Mathf.Abs(x - 31.5f) < notchHalfW) inside = false;
                        if (y < 2) inside = false;
                    }

                    // Subtle battle-worn pixel nicks along lower edges
                    if (inside && y < 56)
                    {
                        if ((y >= 26 && y <= 28 && x <= leftEdge + 1.4f) ||
                            (y >= 42 && y <= 43 && x >= rightEdge - 1.2f) ||
                            (y >= 13 && y <= 15 && x >= rightEdge - 1.5f))
                            inside = false;
                    }

                    if (!inside)
                    {
                        px[y * W + x] = new Color32(0, 0, 0, 0);
                        continue;
                    }

                    // Woven pixel-art twill dither & vertical cloth fold shading
                    int twill = ((x + y * 2) & 3);
                    float weave = twill == 0 ? 1.05f : (twill == 2 ? 0.94f : 1.0f);
                    float fold = Mathf.Sin((x / (float)W) * Mathf.PI * 3f) * 0.08f;
                    float vGrad = Mathf.Lerp(1.06f, 0.86f, tFromTop);
                    Color c = Color.Lerp(clothDark, clothLight, Mathf.Clamp01(0.52f + fold)) * (weave * vGrad);
                    c = Color.Lerp(c, clothBase, 0.35f);
                    c.a = 1f;

                    float distOuter = Mathf.Min(x - leftEdge, rightEdge - x);
                    float distNotch = (y < 38) ? (Mathf.Abs(x - 31.5f) - notchHalfW) : 99f;
                    float edgeDist = Mathf.Min(distOuter, distNotch);

                    // Inner accent band + Double Antique Gold Border Trim
                    if (edgeDist >= 4.0f && edgeDist < 6.0f && y < 119)
                        c = Color.Lerp(c, accentSub, 0.72f);

                    bool isGoldBorder = (edgeDist >= 1.2f && edgeDist < 3.6f && y < 120)
                                     || (y >= 114 && y <= 116 && distOuter >= 1.5f)
                                     || (y >= 108 && y <= 109 && distOuter >= 4.0f)
                                     || (y >= 43 && y <= 44 && distOuter >= 4.0f);

                    if (edgeDist < 1.2f)
                        c = clothDark * 0.82f;
                    else if (isGoldBorder)
                        c = ((x + y) % 3 == 0) ? trimHi : (((x + y) % 4 == 1) ? trimShadow : trimGold);

                    // Center Heraldic Emblem (centered at x = 31.5, y = 78)
                    float cx = x - 31.5f, cy = y - 78f;
                    float r = Mathf.Sqrt(cx * cx + cy * cy);
                    float ax = Mathf.Abs(cx), ay = Mathf.Abs(cy);

                    if (variant == Variant.RoyalCrimson)
                    {
                        // Royal Citadel 8-Rayed Sunburst + Crowned Diamond Heart
                        float ang = Mathf.Atan2(cy, cx);
                        float ray8 = Mathf.Abs(Mathf.Cos(ang * 4f));
                        float ray16 = Mathf.Abs(Mathf.Cos(ang * 8f));
                        bool cardinalSpear = (ax <= 1.6f && ay <= 20f) || (ay <= 1.6f && ax <= 19f);
                        bool diagRay = Mathf.Abs(ax - ay) <= 1.5f && r <= 17.5f;
                        bool flameCorona = r >= 9.5f && r <= 12.5f + ray8 * 4.5f && ray16 > 0.55f;
                        bool outerRing = r >= 8.2f && r <= 10.2f;
                        bool innerSun = r <= 5.4f;
                        bool diamondCrown = (ax + ay * 0.75f <= 4.2f);
                        // Upper & lower fleur chevrons
                        bool upperCrest = cy > 21f && cy < 29f && Mathf.Abs(ax - (28f - cy) * 1.1f) <= 1.3f;
                        bool lowerCrest = cy < -21f && cy > -29f && Mathf.Abs(ax - (28f + cy) * 1.1f) <= 1.3f;

                        if (innerSun)
                            c = r < 3.0f ? trimHi : trimGold;
                        else if (outerRing || cardinalSpear || diagRay || flameCorona || upperCrest || lowerCrest)
                            c = (cy > 0f && ((x + y) & 1) == 0) ? trimHi : trimGold;
                        else if (r > 5.4f && r < 8.2f && !diamondCrown)
                            c = accentSub;
                    }
                    else if (variant == Variant.GuildIndigo)
                    {
                        // Mistlamp Wayfarer Lantern + Glowing Amber Flame Heart + Compass Star
                        bool lanternCap = cy >= 9f && cy <= 13f && ax <= (14f - cy) * 2.1f;
                        bool lanternRing = cy > 13f && cy <= 17f && Mathf.Abs(r - 15f) < 99f && ax <= 3.2f && ay >= 13.5f && (ax >= 1.6f || cy >= 15.6f);
                        bool lanternBase = cy >= -10f && cy <= -7f && ax <= 8.5f - (-7f - cy) * 1.2f;
                        bool lanternBody = cy > -7f && cy < 9f && ax <= 7.5f;
                        bool cageBars = lanternBody && (ax >= 6.0f || Mathf.Abs(ax - 2.6f) <= 0.7f);
                        bool flameCore = cy >= -5f && cy <= 5f && (ax + Mathf.Abs(cy + 0.5f) * 0.55f <= 4.6f);
                        // Lower 4-point wayfarer star & scroll
                        float sy = cy + 20f;
                        bool star = (ax <= 1.3f && Mathf.Abs(sy) <= 6.5f) || (Mathf.Abs(sy) <= 1.3f && ax <= 11f) || (ax + Mathf.Abs(sy) <= 4.5f);

                        if (flameCore && !cageBars)
                            c = (ax + Mathf.Abs(cy) * 0.45f <= 2.2f) ? new Color(1f, 0.96f, 0.76f, 1f) : trimHi;
                        else if (lanternCap || lanternRing || lanternBase || cageBars || star)
                            c = (cy > 2f && ((x + y) & 1) == 0) ? trimHi : trimGold;
                        else if (lanternBody)
                            c = new Color(0.42f, 0.24f, 0.10f, 1f);
                    }
                    else
                    {
                        // Eastern Sanctuary Concentric Sacred Halo + Lotus Petals + Diamond Spire
                        bool outerHalo = r >= 14.2f && r <= 16.4f;
                        bool midLotus = r >= 7.0f && r <= 12.8f && Mathf.Abs(Mathf.Cos(Mathf.Atan2(cy, cx) * 3f)) > 0.62f;
                        bool sacredDiamond = (ax * 1.15f + ay * 0.72f) <= 6.8f;
                        bool innerJewel = (ax + ay) <= 3.2f;
                        bool spireTop = ax <= 1.4f && cy >= 16f && cy <= 25f;
                        bool lotusBase = Mathf.Abs(cy + 20f) <= 1.5f && ax <= 12f;

                        if (innerJewel)
                            c = trimHi;
                        else if (outerHalo || midLotus || sacredDiamond || spireTop || lotusBase)
                            c = ((x + y) & 1) == 0 ? trimHi : trimGold;
                        else if (r < 14.2f)
                            c = Color.Lerp(c, accentSub, 0.55f);
                    }

                    c.a = 1f;
                    px[y * W + x] = (Color32)c;
                }
            }

            tex.SetPixels32(px);
            tex.Apply(false, false);
            return tex;
        }
    }
}
