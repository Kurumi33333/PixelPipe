using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;

namespace EchoDemo.Editor
{
    /// <summary>Builds the HD-2D playable slice: URP + post FX, perspective camera, upright sprite billboards on a textured
    /// ground, backdrop, shadows, ambient particles. Run headless:
    /// Unity -batchmode -projectPath game/EchoDemo -executeMethod EchoDemo.Editor.EchoBuilder.BuildAll -quit</summary>
    public static class EchoBuilder
    {
        const string Root = "Assets/Echo";
        // Town3D: the comparison variant with 3D houses (EchoTown3D) instead of house sprites; same camera, light, props, characters
        public static bool Town3D;
        static string ScenePath => Town3D ? "Assets/Echo/Echo3D.unity" : "Assets/Echo/Echo.unity";
        // every building is a 3D kit model in the 3D scene (EchoKit.Village / Castle / Landmarks); the pixel versions stay for the 2D scene
        static readonly HashSet<string> ReplacedIn3D = new HashSet<string>
        {
            "house_large", "tavern", "farmhouse", "house_small", "academy", "castle_gate", "castle_tower",
            "watchtower", "windmill", "ruin_gate", "ruin_corridor", "ruined_tower",
        };

        // name, x, z, height in world units (width follows the aspect ratio)
        static readonly (string n, double x, double z, double h)[] Props =
        {
            ("academy", 0, 20, 7.5), ("castle_tower", -17, 19, 8), ("castle_gate", 17, 19, 7.5),
            ("watchtower", -26, 13, 8), ("windmill", 24, 14, 7.5),
            ("house_large", -13, 10, 5.2), ("tavern", -4.5, 12, 5.6), ("farmhouse", 7, 11, 4.8), ("house_small", 15, 9.5, 4.2),
            ("house_small", -21, 7, 4.2), ("house_large", 29, 8, 5.2),
            ("fountain", 0, 1.5, 4), ("lamp", -5.5, -2.5, 3.6), ("lamp", 5.5, -2.5, 3.6), ("lamp", -5.5, 5.5, 3.6), ("lamp", 5.5, 5.5, 3.6),
            ("banner", -8, 1, 4.2), ("banner", 8, 1, 4.2), ("statue", 9.5, 6.5, 4.2), ("well", -10, 4, 2.8),
            ("crates", 10.5, -5.2, 1.7), ("cart", 13, -5.6, 1.7), ("haystack", 17, -4, 1.3), ("crates", -14, -5, 1.6),
            ("fence", -22, -5.4, 1.5), ("fence", -19.5, -5.4, 1.5), ("fence", -17, -5.4, 1.5), ("fence", 20, -5.4, 1.5), ("fence", 22.5, -5.4, 1.5),
            ("ruin_gate", 24, -1, 5.2), ("ruin_corridor", 30, 3, 5.4), ("echo_altar", 20.5, 3, 4.6), ("ruined_tower", 32, -1, 5.6),
            ("pillars", 19.5, -4, 3.4), ("pillars", 29, -5, 3.4), ("crystal", 23, -6.5, 2.0), ("crystal", 27, -6, 2.2), ("brazier", 21.5, -6.8, 2.6), ("moss_block", 18, -7, 2.0),
            ("stairs", 25.5, -4, 1.8),
        };

        static readonly string[] TreeNames = { "tree_a", "tree_b" };
        // distant landmarks may be enlarged by an integer factor; every other prop is drawn 1:1 at the characters' density
        static readonly HashSet<string> FarLandmarks = new HashSet<string> { "academy", "castle_tower", "castle_gate", "watchtower", "windmill" };

        [MenuItem("Echo/Build All 3D")]
        public static void BuildAll3D() { Town3D = true; Pitch = 32f; Fov = 28f; Dist = 46f; BuildAll(); }   // OT2 framing: characters ~9% of screen height

        [MenuItem("Echo/Build All")]
        public static void BuildAll()
        {
            Directory.CreateDirectory(Root);
            ImportSprites();
            var rp = MakePipeline();
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            if (Town3D) EchoTown3D.Prepare();
            BuildWorld(rp);
            EditorSceneManager.SaveScene(scene, ScenePath);
            var scenes = new[] { new EditorBuildSettingsScene(ScenePath, true) };
            EditorBuildSettings.scenes = scenes;
            Debug.Log("[Echo] scene built " + ScenePath);
        }

        // ---------------------------------------------------------------- assets
        static void ImportSprites()
        {
            AssetDatabase.Refresh();
            foreach (var path in Directory.GetFiles($"{Root}/Props", "*.png"))
            {
                var p = path.Replace('\\', '/');
                var ti = (TextureImporter)AssetImporter.GetAtPath(p);
                if (ti == null) continue;
                var tile = Path.GetFileName(p).StartsWith("tile_");
                ti.textureType = TextureImporterType.Sprite; ti.spriteImportMode = SpriteImportMode.Single;
                ti.spritePixelsPerUnit = 100; ti.alphaIsTransparency = true; ti.mipmapEnabled = false;
                ti.filterMode = FilterMode.Point; ti.textureCompression = TextureImporterCompression.Uncompressed;
                var s = new TextureImporterSettings(); ti.ReadTextureSettings(s);
                s.spriteAlignment = (int)SpriteAlignment.BottomCenter; s.spriteMeshType = SpriteMeshType.FullRect;
                ti.SetTextureSettings(s);
                ti.SaveAndReimport();
            }
            foreach (var p in new[] { $"{Root}/ground.png", $"{Root}/backdrop.png", $"{Root}/far_grass.png", $"{Root}/water_glint.png" })
            {
                var ti = (TextureImporter)AssetImporter.GetAtPath(p);
                if (ti == null) continue;
                bool rep = p.EndsWith("far_grass.png") || p.EndsWith("water_glint.png"); ti.textureType = TextureImporterType.Default; ti.mipmapEnabled = rep; ti.wrapMode = rep ? TextureWrapMode.Repeat : TextureWrapMode.Clamp;
                ti.filterMode = p.EndsWith("ground.png") ? FilterMode.Point : FilterMode.Bilinear;
                ti.textureCompression = TextureImporterCompression.Uncompressed; ti.maxTextureSize = 4096;
                ti.SaveAndReimport();
            }
        }

        static UniversalRenderPipelineAsset MakePipeline()
        {
            var rd = AssetDatabase.LoadAssetAtPath<UniversalRendererData>($"{Root}/EchoRenderer.asset");
            if (!rd) { rd = ScriptableObject.CreateInstance<UniversalRendererData>(); AssetDatabase.CreateAsset(rd, $"{Root}/EchoRenderer.asset"); }
            { var ppd = AssetDatabase.LoadAssetAtPath<UnityEngine.Object>("Packages/com.unity.render-pipelines.universal/Runtime/Data/PostProcessData.asset");
              var rso = new SerializedObject(rd); var pp = rso.FindProperty("postProcessData");
              Debug.Log("[Echo] postProcessData " + (ppd ? "found" : "MISSING") + " prop " + (pp != null)); if (pp != null && ppd) { pp.objectReferenceValue = ppd; rso.ApplyModifiedProperties(); EditorUtility.SetDirty(rd); } }
            var rp = AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>($"{Root}/EchoURP.asset");
            if (!rp) { rp = UniversalRenderPipelineAsset.Create(rd); AssetDatabase.CreateAsset(rp, $"{Root}/EchoURP.asset"); }
            var so = new SerializedObject(rp);
            void Set(string n, int v) { var p = so.FindProperty(n); if (p != null) p.intValue = v; }
            Set("m_MSAA", 4); Set("m_SupportsHDR", 1); Set("m_ColorGradingMode", 1); Set("m_RequireDepthTexture", 1);   // soft atmosphere cards
            // sun shadows for the 3D scenery: far enough to cover the village from the follow camera, crisp texels
            Set("m_MainLightShadowsSupported", 1); Set("m_MainLightShadowmapResolution", 4096); Set("m_ShadowCascadeCount", 2); Set("m_SoftShadowsSupported", 1);
            { var p = so.FindProperty("m_ShadowDistance"); if (p != null) p.floatValue = Town3D ? 130f : 80f; }
            Set("m_AdditionalLightShadowsSupported", Town3D ? 1 : 0); Set("m_AdditionalLightsShadowmapResolution", 2048);
            if (Town3D) Set("m_ShadowCascadeCount", 3);
            SetSsao(rd, Town3D);
            so.ApplyModifiedProperties();
            GraphicsSettings.defaultRenderPipeline = rp;
            for (var i = 0; i < QualitySettings.names.Length; i++) { QualitySettings.SetQualityLevel(i); QualitySettings.renderPipeline = rp; }
            AssetDatabase.SaveAssets();
            return rp;
        }

        /// <summary>Screen-space AO on the renderer (contact darkening in corners, under eaves, at wall feet). Active only for
        /// the 3D variant; the custom shaders sample it through _SCREEN_SPACE_OCCLUSION.</summary>
        static void SetSsao(UniversalRendererData rd, bool on)
        {
            var feat = rd.rendererFeatures.OfType<ScreenSpaceAmbientOcclusion>().FirstOrDefault();
            if (!feat)
            {
                feat = ScriptableObject.CreateInstance<ScreenSpaceAmbientOcclusion>(); feat.name = "SSAO";
                AssetDatabase.AddObjectToAsset(feat, rd);
                AssetDatabase.TryGetGUIDAndLocalFileIdentifier(feat, out string _, out long localId);
                var rso = new SerializedObject(rd);
                var list = rso.FindProperty("m_RendererFeatures"); list.arraySize++; list.GetArrayElementAtIndex(list.arraySize - 1).objectReferenceValue = feat;
                var map = rso.FindProperty("m_RendererFeatureMap"); map.arraySize++; map.GetArrayElementAtIndex(map.arraySize - 1).longValue = localId;
                rso.ApplyModifiedProperties();
            }
            var fso = new SerializedObject(feat);
            void F(string n, float v) { var p = fso.FindProperty("m_Settings." + n); if (p != null) p.floatValue = v; }
            F("Intensity", 1.6f); F("Radius", 0.45f); F("DirectLightingStrength", 0.3f); F("Falloff", 120f);
            fso.ApplyModifiedProperties();
            feat.SetActive(on); EditorUtility.SetDirty(feat); EditorUtility.SetDirty(rd);
        }

        static Material LitGround(Texture tex)
        {
            var m = Mat("Universal Render Pipeline/Simple Lit", tex);
            m.SetColor("_SpecColor", Color.black); m.SetFloat("_Smoothness", 0f);
            return m;
        }

        static Material FarMat()
        {
            var m = Mat("Universal Render Pipeline/Unlit", AssetDatabase.LoadAssetAtPath<Texture2D>($"{Root}/far_grass.png"));
            m.mainTextureScale = new Vector2(700f / 16f, 500f / 16f); m.SetTextureScale("_BaseMap", new Vector2(700f / 16f, 500f / 16f));
            return m;
        }

        static Material Mat(string shader, Texture tex = null, Color? col = null, bool transparent = false)
        {
            var m = new Material(Shader.Find(shader));
            if (tex) { m.SetTexture("_BaseMap", tex); m.mainTexture = tex; }
            if (col.HasValue) { m.SetColor("_BaseColor", col.Value); m.color = col.Value; }
            if (transparent) { m.SetFloat("_Surface", 1); m.SetFloat("_Blend", 0); m.renderQueue = 3000; m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT"); m.SetOverrideTag("RenderType", "Transparent"); m.SetInt("_ZWrite", 0); m.SetInt("_SrcBlend", 5); m.SetInt("_DstBlend", 10); }
            return m;
        }

        // ---------------------------------------------------------------- world
        static void BuildWorld(UniversalRenderPipelineAsset rp)
        {
            EchoTerrain.Active = Town3D;   // prop / character heights below follow the terraces
            RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Flat;
            RenderSettings.ambientLight = new Color(0.40f, 0.42f, 0.50f);
            RenderSettings.fog = true; RenderSettings.fogMode = FogMode.Linear;
            RenderSettings.fogColor = new Color(0.72f, 0.82f, 0.92f); RenderSettings.fogStartDistance = 40; RenderSettings.fogEndDistance = 200;

            var sun = new GameObject("Sun").AddComponent<Light>(); sun.type = LightType.Directional; sun.intensity = 1.05f;
            sun.color = new Color(1f, 0.93f, 0.8f); sun.transform.rotation = Quaternion.Euler(50, -30, 0);
            // 3D scenery: sun from the front-left so fronts are lit and cast shadows fall back-right, visible from the camera
            if (Town3D)
            {
                // OT2-style key: low warm sun, near-black shadows, cool dim ambient; a dappled canopy cookie breaks up the light
                RenderSettings.ambientLight = new Color(0.15f, 0.17f, 0.24f);
                sun.transform.rotation = Quaternion.Euler(30, 38, 0); sun.intensity = 1.7f; sun.color = new Color(1f, 0.8f, 0.58f);
                sun.shadows = LightShadows.Soft; sun.shadowStrength = 0.93f; sun.shadowBias = 0.05f; sun.shadowNormalBias = 0.3f;
                var ck = $"{Root}/cookie_dapple.png";
                var cti = (TextureImporter)AssetImporter.GetAtPath(ck);
                if (cti) { cti.textureType = TextureImporterType.Default; cti.wrapMode = TextureWrapMode.Repeat; cti.filterMode = FilterMode.Point; cti.mipmapEnabled = false; cti.sRGBTexture = false; cti.SaveAndReimport(); }
                sun.cookie = AssetDatabase.LoadAssetAtPath<Texture2D>(ck);
                var sud = sun.gameObject.GetComponent<UniversalAdditionalLightData>() ?? sun.gameObject.AddComponent<UniversalAdditionalLightData>();
                sud.lightCookieSize = new Vector2(22f, 22f);
            }

            // ground
            var gtex = AssetDatabase.LoadAssetAtPath<Texture2D>($"{Root}/ground.png");
            var ground = GameObject.CreatePrimitive(PrimitiveType.Quad); ground.name = "Ground";
            Object.DestroyImmediate(ground.GetComponent<Collider>());
            ground.transform.rotation = Quaternion.Euler(90, 0, 0);
            ground.transform.localScale = new Vector3(gtex.width / 32f, gtex.height / 32f, 1);
            ground.GetComponent<MeshRenderer>().sharedMaterial = Town3D ? EchoTown3D.GroundMat() : SaveMat(LitGround(gtex), "Ground");
            ground.SetActive(!Town3D);   // 3D: the terrain levels carry the ground (EchoTown3D.Levels)
            // far field so the horizon is not an abrupt edge
            var far = GameObject.CreatePrimitive(PrimitiveType.Quad); far.name = "FarField";
            Object.DestroyImmediate(far.GetComponent<Collider>());
            far.transform.rotation = Quaternion.Euler(90, 0, 0); far.transform.position = new Vector3(0, Town3D ? -2.8f : -0.02f, 0);
            far.transform.localScale = new Vector3(700, 500, 1);
            far.GetComponent<MeshRenderer>().sharedMaterial = SaveMat(FarMat(), "FarField");

            // backdrop (the 3D variant has layered 3D ridges and a sky instead, see EchoNature3D)
            var bd = AssetDatabase.LoadAssetAtPath<Texture2D>($"{Root}/backdrop.png");
            var back = GameObject.CreatePrimitive(PrimitiveType.Quad); back.name = "Backdrop"; back.SetActive(!Town3D);
            Object.DestroyImmediate(back.GetComponent<Collider>());
            float bw = 240, bh = bw * bd.height / bd.width;
            { float k = 60f / 92f; bw *= k; bh *= k; back.transform.position = new Vector3(0, bh / 2 - 3, 60); back.transform.localScale = new Vector3(bw, bh, 1); }
            back.GetComponent<MeshRenderer>().sharedMaterial = SaveMat(Mat("Universal Render Pipeline/Unlit", bd), "Backdrop");

            var spriteMat = new Material(Shader.Find("Echo/SpriteLit"));
            AssetDatabase.CreateAsset(spriteMat, $"{Root}/SpriteMat.mat");
            var swayMat = new Material(Shader.Find("Echo/SpriteLit")); swayMat.SetFloat("_Sway", 1f);
            AssetDatabase.CreateAsset(swayMat, $"{Root}/SwayMat.mat");
            var shadowSprite = MakeShadowSprite();
            ShadowMat = new Material(Shader.Find("Echo/Shadow")); AssetDatabase.CreateAsset(ShadowMat, $"{Root}/ShadowMat.mat");

            var propsRoot = new GameObject("Props").transform;
            foreach (var (n, x, z, h) in Props)
            {
                if (Town3D && ReplacedIn3D.Contains(n)) continue;
                AddProp(propsRoot, n, (float)x, (float)z, (float)h, spriteMat, shadowSprite);
            }
            if (Town3D)
            {
                var town = new GameObject("Town3D").transform; EchoTown3D.SpriteMat = spriteMat;
                EchoKit.Prepare();   // kit materials first: terrain stairs, castle, houses and the dusk glow all use them
                EchoTown3D.Terrain(town);
                EchoNature3D.Backdrop(town, spriteMat);
                EchoNature3D.Clouds(town, spriteMat);
                EchoNature3D.Atmosphere(town, sun.transform.forward, Pitch);
                EchoNature3D.VillageLife(town, spriteMat);
                var tod = new GameObject("TimeOfDay").AddComponent<EchoTimeOfDay>(); tod.sun = sun; tod.glow = new[] { EchoKit.GlassMat, EchoKit.InteriorMat };
                EchoTown3D.Castle(town);
                foreach (var hs in EchoKit.Village) EchoKit.Build(town, hs);
                EchoKit.BuildLandmarks(town);
            }
            // trees and bushes: ring around the village, a few in the foreground
            var rng = new System.Random(11);
            for (int i = 0; i < 70; i++)
            {
                float x = (float)(rng.NextDouble() * 62 - 31), z = (float)(rng.NextDouble() * 40 - 20);
                bool nearPlaza = Mathf.Abs(x) < 12 && z > -8 && z < 8, onRoad = z > -9 && z < -5.5f || (x > -9.5f && x < -6 && z < -2);
                if ((!Town3D && x > 6 && x < 19 && z > -19 && z < -9) || nearPlaza || onRoad || z < -9 || (z < 0 && Mathf.Abs(x) < 15) || (z > 7 && z < 17 && Mathf.Abs(x) < 26 && rng.NextDouble() < 0.8)) continue;
                if (Town3D && EchoTown3D.Blocked(x, z, 1.6f)) continue;
                if (Town3D) EchoNature3D.Tree(propsRoot, x, z, rng.Next(2) == 1, rng, swayMat, EchoTown3D.MatOf(EchoTown3D.Cls.Timber));
                else AddProp(propsRoot, TreeNames[rng.Next(2)], x, z, 3.6f + (float)rng.NextDouble() * 1.6f, swayMat, shadowSprite);
            }
            if (Town3D)   // trees among the upper-town houses
                for (int i = 0; i < 40; i++)
                {
                    float x = (float)(rng.NextDouble() * 50 + 22) * (rng.Next(2) == 0 ? -1 : 1), z = (float)(rng.NextDouble() * 18 + 24);
                    if (!EchoTown3D.Blocked(x, z, 1.8f)) EchoNature3D.Tree(propsRoot, x, z, rng.Next(2) == 1, rng, swayMat, EchoTown3D.MatOf(EchoTown3D.Cls.Timber));
                }
            for (int i = 0; i < 38; i++)
            {
                float x = (float)(rng.NextDouble() * 60 - 30), z = (float)(rng.NextDouble() * 40 - 20);
                if (Mathf.Abs(x) < 9 && z > -4 && z < 7 || z > -9 && z < -5.5f || (!Town3D && x > 6 && x < 19 && z > -19 && z < -9)) continue;
                if (Town3D && EchoTown3D.Blocked(x, z, 0.8f)) continue;
                AddProp(propsRoot, "scatter_" + (1 + rng.Next(3)), x, z, 1.1f + (float)rng.NextDouble() * 0.5f, spriteMat, null);
            }

            // animated glints over the pond (3D: along the canal)
            var wm = new Material(Shader.Find("Echo/WaterGlint")); wm.mainTexture = AssetDatabase.LoadAssetAtPath<Texture2D>($"{Root}/water_glint.png");
            AssetDatabase.CreateAsset(wm, $"{Root}/WaterGlint.mat");
            foreach (var gx in Town3D ? new[] { -40f, -28f, -16f, -4f, 8f, 20f, 32f, 44f } : new[] { 12f })
            {
                var wq = GameObject.CreatePrimitive(PrimitiveType.Quad); wq.name = "PondGlint"; Object.DestroyImmediate(wq.GetComponent<Collider>());
                wq.transform.rotation = Quaternion.Euler(90, 0, 0);
                wq.transform.position = Town3D ? new Vector3(gx, EchoTerrain.CanalH + 0.03f, (EchoTerrain.CanalZ0 + EchoTerrain.CanalZ1) / 2) : new Vector3(12, 0.03f, -14);
                wq.transform.localScale = Town3D ? new Vector3(10.5f, 3.2f, 1) : new Vector3(10.5f, 7.2f, 1);
                wq.GetComponent<MeshRenderer>().sharedMaterial = wm;
            }
            if (Town3D)   // the canal walk: lamps and stacked goods along the towpath wall
                foreach (var (n, x, z, h) in new[] { ("lamp", -15f, -13.3f, 3.6f), ("lamp", 9f, -12.9f, 3.6f), ("lamp", 30f, -12.9f, 3.6f), ("crates", -20.5f, -12.3f, 1.6f), ("crates", 13.5f, -11.9f, 1.7f), ("cart", -27f, -12.6f, 1.7f) })
                    AddProp(propsRoot, n, x, z, h, spriteMat, shadowSprite);

            // dense grass tufts and flowers: the small-detail density HD-2D relies on
            var flora = new GameObject("Flora").transform;
            var fr = new System.Random(23);
            for (int i = 0, made = 0; i < 12000 && made < 1700; i++)
            {
                float x = (float)(fr.NextDouble() * 60 - 30), z = (float)(fr.NextDouble() * 36 - 19);
                bool plaza = x * x / 64f + (z - 1f) * (z - 1f) / 38f < 1f;
                bool road = (z > -9.5f && z < -5f) || (x > -9.5f && x < -6f && z < -2f);
                bool pond = !Town3D && x > 6 && x < 19 && z > -20 && z < -8;
                if (plaza || road || pond || z > 21) continue;
                if (Town3D && EchoTown3D.Blocked(x, z, 0.3f)) continue;
                bool flower = fr.NextDouble() < 0.28;
                string nm = flower ? "flower_" + (1 + fr.Next(5)) : "tuft_" + (1 + fr.Next(4));
                float hh = flower ? 0.75f + (float)fr.NextDouble() * 0.3f : 0.5f + (float)fr.NextDouble() * 0.35f;
                var o = AddProp(flora, nm, x, z, hh, swayMat, null);
                if (o != null) made++;
            }

            // characters
            var chars = new GameObject("Characters").transform;
            Transform player = null;
            foreach (var (id, x, z, isPlayer) in new[] { ("human_adventurer", 0f, -4f, true), ("human_mage", -3f, -1f, false), ("human_knight", 3.2f, -1.5f, false), ("beastfolk_cat", -7f, -7.5f, false), ("beastfolk_fox", 7.5f, -7f, false), ("oni_warrior", 21.5f, -9f, false), ("oni_sorceress", 24.5f, -9.5f, false), ("demon_king", 27.5f, -8f, false), ("villager_baker", -20f, 9.6f, false), ("villager_farmer", -12f, -12.4f, false), ("villager_child", -8f, 1f, false), ("villager_smith", 9f, -3f, false), ("villager_gran", -5f, -6.5f, false) })
            {
                var g = AddCharacter(chars, id, x, z, isPlayer, spriteMat, shadowSprite);
                if (g && isPlayer) player = g.transform;
                if (g && Routes.TryGetValue(id, out var route)) g.AddComponent<EchoStroll>().route = route.Select(p => new Vector3(p.x, 0, p.y)).ToArray();
            }
            // farm chickens peck around the haystack and the cart
            foreach (var (x, z) in new[] { (13.5f, -3.2f), (15.2f, -2.4f), (16.4f, -4.8f), (12.2f, -4.4f) })
                AddCharacter(chars, "village_chicken", x, z, false, spriteMat, shadowSprite, true);
            // creatures wander around their spawn point (east clips, west is flipX)
            foreach (var (id, x, z, lift) in new[] { ("tai_rong_tuan", -12f, -2f, 0f), ("ling_wei_tu", 10f, 6f, 0f), ("yan_ke_gui", 14f, -6f, 0f), ("qing_jiao_lu", -17f, 8f, 0f), ("xing_hen_hu", 18f, 9f, 0f), ("zhi_yi_e", -4f, 5f, 1.5f), ("fu_hai_ling", 6f, 3f, 1.8f), ("jing_ming_niao", -10f, 11f, 2.4f) })
                AddCharacter(chars, id, x, z, false, spriteMat, shadowSprite, true, lift);
            AddParticles();
            if (Town3D) AddInteraction(chars, player, swayMat, spriteMat);
            new GameObject("Shots").AddComponent<EchoShots>();
            AddCamera(player);
            AddVolume();
        }

        /// <summary>Talk / inspect points, the echo-herb pickups, the HUD, and layer 8 (the minimap camera's world) on the 3D town.</summary>
        static void AddInteraction(Transform chars, Transform player, Material swayMat, Material spriteMat)
        {
            foreach (var (npc, id, title) in new[] { ("human_mage", "mage", "见习法师"), ("human_knight", "knight", "骑士"), ("beastfolk_cat", "cat", "猫耳族少女"), ("beastfolk_fox", "fox", "狐耳族少女"),
                ("oni_warrior", "oni_warrior", "鬼人族战士"), ("oni_sorceress", "oni_sorceress", "鬼人族术士"), ("demon_king", "demon_king", "魔王"),
                ("villager_baker", "baker", "莉娜"), ("villager_farmer", "farmer", "霍克"), ("villager_child", "child", "小豆"), ("villager_smith", "smith", "布兰"), ("villager_gran", "gran", "艾玛奶奶") })
            {
                var t = chars.Find(npc); if (!t) continue;
                var it = t.gameObject.AddComponent<EchoInteractable>(); it.id = id; it.title = title; it.promptHeight = 3.1f;
            }
            foreach (Transform c in chars)
                if (c.GetComponent<EchoWander>() && !c.GetComponent<EchoInteractable>())
                {
                    var it = c.gameObject.AddComponent<EchoInteractable>(); it.id = c.name == "village_chicken" ? "chicken" : c.name; it.title = ""; it.verb = "观察"; it.radius = 1.8f; it.promptHeight = 2.2f;
                }
            var spots = new GameObject("Inspect").transform;
            foreach (var (id, title, x, z, r) in new[] { ("fountain", "喷泉", 0f, 1.5f, 3.4f), ("well", "古井", -10f, 4f, 2.6f), ("statue", "骑士雕像", 9.5f, 6.5f, 2.6f), ("altar", "回响祭坛", 20.5f, 3f, 3.2f), ("cart", "板车", -27f, -12.6f, 2.4f), ("crates", "木箱", -20.5f, -12.3f, 2.4f) })
            {
                var g = new GameObject("inspect_" + id); g.transform.SetParent(spots); g.transform.position = new Vector3(x, EchoTerrain.Height(x, z), z);
                var it = g.AddComponent<EchoInteractable>(); it.id = id; it.title = title; it.verb = "调查"; it.radius = r; it.promptHeight = 2.2f;
            }
            var herbs = new GameObject("EchoHerbs").transform;
            foreach (var (x, z) in new[] { (17.5f, -2f), (32.5f, -7.5f), (26f, 6f) })
            {
                var g = new GameObject("echo_herb"); g.transform.SetParent(herbs); g.transform.position = new Vector3(x, EchoTerrain.Height(x, z), z);
                var vis = AddProp(g.transform, "flower_3", x, z, 1.15f, swayMat, null);
                if (vis) foreach (var sr in vis.GetComponentsInChildren<SpriteRenderer>()) sr.color = new Color(0.55f, 1f, 0.95f);
                var l = new GameObject("herb_glow").AddComponent<Light>(); l.transform.SetParent(g.transform, false); l.transform.localPosition = Vector3.up * 0.8f;
                l.type = LightType.Point; l.color = new Color(0.4f, 1f, 0.9f); l.range = 4f; l.intensity = 2.6f; l.shadows = LightShadows.None;
                var it = g.AddComponent<EchoInteractable>(); it.id = "herb"; it.pickupCounter = "herb"; it.pickupFlag = "herbs_done"; it.pickupName = "回响草"; it.pickupGoal = 3; it.promptHeight = 1.6f;
            }
            // layer 8 = what the minimap camera sees: terrain, houses, castle, landmarks; not the sky layers or village life
            var town = GameObject.Find("Town3D");
            if (town) SetLayer(town.transform, 8, "Backdrop3D", "Clouds", "Atmosphere", "VillageLife");
            if (player) { var dm = new Material(Shader.Find("Sprites/Default")); dm.mainTexture = AssetDatabase.LoadAssetAtPath<Texture2D>($"{Root}/glow.png"); AssetDatabase.CreateAsset(dm, $"{Root}/DustMat.mat");
              player.gameObject.AddComponent<EchoDust>().mat = dm; }
            var hud = new GameObject("Hud").AddComponent<EchoHud>();
            hud.player = player; hud.timeOfDay = Object.FindFirstObjectByType<EchoTimeOfDay>();
            var psr = player ? player.GetComponentInChildren<SpriteRenderer>() : null; if (psr) hud.portrait = psr.sprite;
        }
        static void SetLayer(Transform t, int layer, params string[] skip)
        {
            foreach (Transform c in t) { if (System.Array.IndexOf(skip, c.name) >= 0) continue; c.gameObject.layer = layer; SetLayer(c, layer, skip); }
        }

        static Material ShadowMat;
        static Material SaveMat(Material m, string name) { AssetDatabase.CreateAsset(m, $"{Root}/{name}.mat"); return m; }

        static Sprite MakeShadowSprite()
        {
            const int n = 64; var t = new Texture2D(n, n, TextureFormat.RGBA32, false);
            for (int y = 0; y < n; y++) for (int x = 0; x < n; x++)
            {
                float d = Mathf.Sqrt(Mathf.Pow((x - n / 2f) / (n / 2f), 2) + Mathf.Pow((y - n / 2f) / (n / 2f), 2));
                t.SetPixel(x, y, new Color(0.08f, 0.1f, 0.2f, Mathf.Clamp01(1 - d) * 0.55f));
            }
            t.Apply(); File.WriteAllBytes($"{Root}/shadow.png", t.EncodeToPNG()); AssetDatabase.ImportAsset($"{Root}/shadow.png");
            var ti = (TextureImporter)AssetImporter.GetAtPath($"{Root}/shadow.png");
            ti.textureType = TextureImporterType.Sprite; ti.spritePixelsPerUnit = 64; ti.alphaIsTransparency = true; ti.SaveAndReimport();
            var g = new Texture2D(n, n, TextureFormat.RGBA32, false);
            for (int y = 0; y < n; y++) for (int x = 0; x < n; x++)
            { float d = Mathf.Sqrt(Mathf.Pow((x - n / 2f) / (n / 2f), 2) + Mathf.Pow((y - n / 2f) / (n / 2f), 2)); g.SetPixel(x, y, new Color(1, 1, 1, Mathf.Pow(Mathf.Clamp01(1 - d), 1.6f))); }
            g.Apply(); File.WriteAllBytes($"{Root}/glow.png", g.EncodeToPNG()); AssetDatabase.ImportAsset($"{Root}/glow.png");
            var sp = AssetDatabase.LoadAssetAtPath<Sprite>($"{Root}/shadow.png"); Debug.Log("[Echo] shadow sprite " + (sp ? sp.rect.ToString() : "NULL")); return sp;
        }

        static GameObject AddProp(Transform parent, string name, float x, float z, float height, Material mat, Sprite shadow)
        {
            var sp = AssetDatabase.LoadAssetAtPath<Sprite>($"{Root}/Props/{name}.png");
            if (!sp) { Debug.LogWarning("missing prop " + name); return null; }
            var g = new GameObject(name); g.transform.SetParent(parent);
            g.transform.position = new Vector3(x, EchoTerrain.Height(x, z), z);
            // pixel integrity: every art pixel becomes an integer block of a 1/32-unit grid, so props and characters share one density
            // generated env_prop art is drawn at the characters' density: near/mid props stay 1:1, only far landmarks are enlarged
            float k = FarLandmarks.Contains(name) ? Mathf.Max(1f, Mathf.Floor(height * 32f / sp.rect.height + 0.6f)) : 1f;
            height = sp.rect.height * k / 32f;   // actual world height (lights hang off it)
            float s = k * sp.pixelsPerUnit / 32f;
            g.transform.localScale = new Vector3(s, s, 1);
            var r = g.AddComponent<SpriteRenderer>(); r.sprite = sp; r.sharedMaterial = mat;
            if (Town3D && shadow) r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;   // real sun shadows from upright sprites
            g.AddComponent<EchoBillboard>();
            if (name.StartsWith("tree") || name.StartsWith("scatter")) g.AddComponent<EchoSway>();
            if (name == "lamp" || name == "brazier" || name == "crystal")
            {
                var lt = new GameObject("light").AddComponent<Light>(); lt.transform.SetParent(g.transform, false);
                lt.transform.position = g.transform.position + new Vector3(0, height * 0.8f, -1.6f);
                lt.type = LightType.Point; lt.range = name == "lamp" ? (Town3D ? 11f : 9f) : 4.5f; lt.intensity = name == "lamp" ? (Town3D ? 6.5f : 3.6f) : (Town3D ? 2.2f : 1.1f);
                lt.color = name == "crystal" ? new Color(0.5f, 0.85f, 1f) : name == "brazier" ? new Color(0.75f, 0.45f, 1f) : new Color(1f, 0.78f, 0.45f);
                lt.shadows = Town3D && name == "lamp" ? LightShadows.Soft : LightShadows.None;
            }
            if (shadow) AddShadow(g.transform, Mathf.Min(sp.rect.width / sp.pixelsPerUnit * s * 0.6f, 3.2f), 0.4f, shadow);
            return g;
        }

        static void AddShadow(Transform parent, float width, float aspect, Sprite shadow, bool follow = false)
        {
            var s = new GameObject("shadow"); s.transform.SetParent(follow ? parent : parent.parent);
            s.transform.position = parent.position + new Vector3(0.15f, 0.03f, -0.05f);
            s.transform.rotation = Quaternion.Euler(90, 0, 0);
            s.transform.localScale = new Vector3(width, width * aspect, 1);
            var r = s.AddComponent<SpriteRenderer>(); r.sprite = shadow; r.sortingOrder = -50; r.sharedMaterial = ShadowMat;
        }

        static GameObject AddCharacter(Transform parent, string id, float x, float z, bool isPlayer, Material mat, Sprite shadow, bool creature = false, float lift = 0f)
        {
            var dir = $"{Root}/Characters/{id}";
            var ctrl = AssetDatabase.LoadAssetAtPath<UnityEditor.Animations.AnimatorController>($"{dir}/{id}.controller");
            if (!ctrl) { Debug.LogWarning("no exported character " + id); return null; }
            bool towpath = z < EchoTerrain.CutZ(x) && z > EchoTerrain.CanalZ1;   // walkable, though kept clear of props
            if (Town3D && !towpath && EchoTown3D.Blocked(x, z, 0.5f)) z = 4.5f;   // spawn points inside a 3D house move to the plaza edge
            var g = new GameObject(id); g.transform.SetParent(parent); g.transform.position = new Vector3(x, EchoTerrain.Height(x, z), z);
            var holder = new GameObject("sprite"); holder.transform.SetParent(g.transform, false); holder.transform.localPosition = new Vector3(0, lift, 0);
            var r = holder.AddComponent<SpriteRenderer>(); r.sharedMaterial = mat;
            if (Town3D) r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
            var idle = Directory.GetFiles(dir, creature ? "idle_e.png" : "idle_s.png").FirstOrDefault() ?? Directory.GetFiles(dir, "walk_s.png").FirstOrDefault();
            if (idle != null) r.sprite = AssetDatabase.LoadAllAssetsAtPath(idle.Replace('\\', '/')).OfType<Sprite>().OrderBy(s => s.name).First();
            { float th = Targets.TryGetValue(id, out var t) ? t : CharHeight; float sh = r.sprite ? r.sprite.bounds.size.y : 3f;
              holder.transform.localScale = Vector3.one * (th / Mathf.Max(0.5f, sh)); }
            // clips drawn at different native sizes keep one world height (EchoKeepHeight); measured from the PNGs here
            {
                var pngs = Directory.GetFiles(dir, "*.png").Select(p => p.Replace('\\', '/')).ToArray();
                if (pngs.Length > 1)
                {
                    var kh = holder.AddComponent<EchoKeepHeight>(); kh.target = Targets.TryGetValue(id, out var t2) ? t2 : CharHeight;
                    kh.clips = pngs.Select(p => AssetDatabase.LoadAssetAtPath<Texture2D>(p)).ToArray();
                    kh.heightPx = pngs.Select(OpaqueHeight).ToArray();
                    if (r.sprite) { int k = System.Array.IndexOf(kh.clips, r.sprite.texture); if (k >= 0 && kh.heightPx[k] > 0) holder.transform.localScale = Vector3.one * (kh.target / (kh.heightPx[k] / 32f)); }
                }
            }
            holder.AddComponent<EchoBillboard>();
            var anim = holder.AddComponent<Animator>(); anim.runtimeAnimatorController = ctrl; if (creature) { var w = holder.GetComponent<Animator>(); g.AddComponent<EchoWander>(); } else if (!isPlayer) holder.AddComponent<EchoIdle>();
            if (!creature) { var pl = g.AddComponent<EchoPlayer>(); pl.enabled = isPlayer; }
            AddShadow(g.transform, creature ? Mathf.Max(1.0f, (Targets.TryGetValue(id, out var tt) ? tt : 1.5f) * 0.85f) : 1.5f, 0.45f, shadow, true);
            return g;
        }
        /// <summary>Opaque pixel rows of a clip sheet (all frames in one row): the drawn character's height in pixels.</summary>
        static float OpaqueHeight(string png)
        {
            var t = new Texture2D(2, 2); if (!t.LoadImage(File.ReadAllBytes(png))) return 0;
            var px = t.GetPixels32(); int top = -1, bot = -1;
            for (int y = 0; y < t.height; y++) for (int x = 0; x < t.width; x++) if (px[y * t.width + x].a > 127) { if (bot < 0) bot = y; top = y; break; }
            Object.DestroyImmediate(t); return top < 0 ? 0 : top - bot + 1;
        }
        const float CharHeight = 2.5f;
        // villager walking loops (x, z); the knight climbs the plaza stairs onto the village terrace and back
        static readonly Dictionary<string, Vector2[]> Routes = new()
        {
            ["human_mage"] = new[] { new Vector2(-3, -1), new Vector2(-4.5f, 2.5f), new Vector2(3, 3), new Vector2(3.5f, -1) },
            ["human_knight"] = new[] { new Vector2(2, -1.5f), new Vector2(1.5f, 4), new Vector2(1.5f, 9.5f), new Vector2(-1.5f, 9.5f), new Vector2(-1.5f, 4), new Vector2(-2, -1.5f) },
            ["beastfolk_cat"] = new[] { new Vector2(-7, -7.5f), new Vector2(-14, -7.2f), new Vector2(-7, -6.4f), new Vector2(0, -6.8f) },
            ["beastfolk_fox"] = new[] { new Vector2(7.5f, -7), new Vector2(14, -6.6f), new Vector2(7, -5.6f), new Vector2(2, -7.2f) },
            // villagers: the baker along the village terrace, the farmer down on the canal towpath, the child round the fountain
            ["villager_baker"] = new[] { new Vector2(-20, 9.6f), new Vector2(-12, 9.4f), new Vector2(-20, 9.6f), new Vector2(-30, 9.8f) },
            ["villager_farmer"] = new[] { new Vector2(-12, -12.4f), new Vector2(-22, -12.3f), new Vector2(-12, -12.4f), new Vector2(-4, -13.6f) },
            ["villager_smith"] = new[] { new Vector2(9, -3), new Vector2(12, -6.5f), new Vector2(7, -6.5f), new Vector2(9, -3) },
            ["villager_gran"] = new[] { new Vector2(-5, -6.5f), new Vector2(1, -6.7f), new Vector2(-5, -6.5f), new Vector2(-12, -6.8f) },
            ["villager_child"] = new[] { new Vector2(-8, 1), new Vector2(-6, -3), new Vector2(-11, -4), new Vector2(-12, 0) },
        };
        static readonly System.Collections.Generic.Dictionary<string, float> Targets = new() { ["human_adventurer"] = 2.3f, ["human_mage"] = 2.3f, ["human_knight"] = 2.5f, ["beastfolk_cat"] = 2.1f, ["beastfolk_fox"] = 2.1f, ["oni_warrior"] = 2.7f, ["oni_sorceress"] = 2.4f, ["demon_king"] = 3.4f, ["villager_baker"] = 2.3f, ["villager_farmer"] = 2.25f, ["villager_child"] = 1.75f, ["villager_smith"] = 2.45f, ["villager_gran"] = 2.0f,["tai_rong_tuan"] = 1.0f, ["village_chicken"] = 0.75f, ["ling_wei_tu"] = 1.1f, ["yan_ke_gui"] = 1.2f, ["qing_jiao_lu"] = 2.3f, ["xing_hen_hu"] = 1.8f, ["zhi_yi_e"] = 1.0f, ["fu_hai_ling"] = 1.0f, ["jing_ming_niao"] = 1.2f };

        static void AddParticles()
        {
            var g = new GameObject("Motes"); g.transform.position = new Vector3(0, 3, 0);
            var ps = g.AddComponent<ParticleSystem>();
            var main = ps.main; main.startLifetime = 9; main.startSpeed = 0.15f; main.startSize = 0.22f; main.maxParticles = 220;
            main.startColor = new ParticleSystem.MinMaxGradient(new Color(1f, 0.92f, 0.6f, 0.9f), new Color(0.7f, 0.9f, 1f, 0.9f)); main.simulationSpace = ParticleSystemSimulationSpace.World;
            var em = ps.emission; em.rateOverTime = 24;
            var sh = ps.shape; sh.shapeType = ParticleSystemShapeType.Box; sh.scale = new Vector3(50, 6, 32);
            var vel = ps.velocityOverLifetime; vel.enabled = true; vel.space = ParticleSystemSimulationSpace.World;
            vel.x = new ParticleSystem.MinMaxCurve(-0.3f, 0.3f); vel.y = new ParticleSystem.MinMaxCurve(0.05f, 0.35f); vel.z = new ParticleSystem.MinMaxCurve(-0.3f, 0.3f);
            var col = ps.colorOverLifetime; col.enabled = true;
            var gr = new Gradient(); gr.SetKeys(new[] { new GradientColorKey(Color.white, 0), new GradientColorKey(Color.white, 1) },
                new[] { new GradientAlphaKey(0, 0), new GradientAlphaKey(1, 0.2f), new GradientAlphaKey(1, 0.8f), new GradientAlphaKey(0, 1) });
            col.color = gr;
            var pr = g.GetComponent<ParticleSystemRenderer>(); pr.sharedMaterial = new Material(Shader.Find("Echo/Mote")); pr.sharedMaterial.SetTexture("_MainTex", AssetDatabase.LoadAssetAtPath<Texture2D>($"{Root}/glow.png")); 
            
            AssetDatabase.CreateAsset(pr.sharedMaterial, $"{Root}/MoteMat.mat");
            pr.billboard();
        }

        static void billboard(this ParticleSystemRenderer r) { r.renderMode = ParticleSystemRenderMode.Billboard; }

        public static float Pitch = 21f, Fov = 40f, Dist = 22f;
        static void AddCamera(Transform player)
        {
            var go = new GameObject("Main Camera") { tag = "MainCamera" };
            var cam = go.AddComponent<Camera>(); cam.fieldOfView = Fov; cam.nearClipPlane = 0.5f; cam.farClipPlane = Town3D ? 600 : 400; cam.allowHDR = true; cam.allowMSAA = true;
            cam.clearFlags = Town3D ? CameraClearFlags.Skybox : CameraClearFlags.SolidColor; cam.backgroundColor = new Color(0.55f, 0.72f, 0.92f);
            cam.transparencySortMode = TransparencySortMode.CustomAxis; cam.transparencySortAxis = new Vector3(0, 0, 1);
            var ud = go.AddComponent<UniversalAdditionalCameraData>(); ud.renderPostProcessing = true; ud.antialiasing = AntialiasingMode.SubpixelMorphologicalAntiAliasing;
            go.AddComponent<AudioListener>();
            var off = new Vector3(0, Dist * Mathf.Sin(Pitch * Mathf.Deg2Rad), -Dist * Mathf.Cos(Pitch * Mathf.Deg2Rad));
            go.transform.rotation = Quaternion.Euler(Pitch, 0, 0);
            var ec = go.AddComponent<EchoCamera>(); ec.target = player; ec.offset = off;
            go.transform.position = (player ? player.position : Vector3.zero) + off;
            // foreground framing: big tree canopies parented to the camera, thrown out of focus by the near blur
            var fgMat = AssetDatabase.LoadAssetAtPath<Material>($"{Root}/SpriteMat.mat");
            // 3D variant: out-of-focus foliage in the lower frame corners, like OT2's foreground framing (thrown out of focus by DoF)
            var fg = Town3D ? new[] { ("scatter_1", -5.9f, -5.3f, 3.3f, false), ("scatter_3", 6.0f, -5.4f, 3.0f, true), ("scatter_3", -7.0f, 3.0f, 2.8f, true) }
                            : new[] { ("tree_b", -9.6f, -4.9f, 6.0f, true), ("tree_b", 9.8f, -5.0f, 6.2f, false) };
            foreach (var (nm, px, py, sc, flip) in fg)
            {
                var sp = AssetDatabase.LoadAssetAtPath<Sprite>($"{Root}/Props/{nm}.png"); if (!sp) continue;
                var f = new GameObject("fg_" + nm); f.transform.SetParent(go.transform, false);
                f.transform.localPosition = new Vector3(px, py, Town3D ? 13f : 10f);
                float k = sc / (sp.rect.height / sp.pixelsPerUnit); f.transform.localScale = new Vector3(flip ? -k : k, k, 1);
                var fr = f.AddComponent<SpriteRenderer>(); fr.sprite = sp; fr.sharedMaterial = fgMat;
            }
        }

        static void AddVolume()
        {
            var go = new GameObject("PostFX"); var vol = go.AddComponent<Volume>(); vol.isGlobal = true;
            var prof = ScriptableObject.CreateInstance<VolumeProfile>(); AssetDatabase.CreateAsset(prof, $"{Root}/PostFX.asset");
            if (Town3D)
            {
                Grade3D(prof); vol.sharedProfile = prof; foreach (var c in prof.components) AssetDatabase.AddObjectToAsset(c, prof);
                // dusk grade, blended in by EchoTimeOfDay: darker, warmer highlights, deeper violet shadows, heavier vignette
                var dgo = new GameObject("PostFX_Dusk"); var dv = dgo.AddComponent<Volume>(); dv.isGlobal = true; dv.priority = 1; dv.weight = 0;
                var dp = ScriptableObject.CreateInstance<VolumeProfile>(); AssetDatabase.CreateAsset(dp, $"{Root}/PostFX_Dusk.asset");
                var dca = dp.Add<ColorAdjustments>(true); dca.postExposure.Override(0.55f); dca.contrast.Override(26); dca.saturation.Override(-10); dca.colorFilter.Override(new Color(1f, 0.86f, 0.74f));
                var dst = dp.Add<SplitToning>(true); dst.shadows.Override(new Color(0.32f, 0.3f, 0.6f)); dst.highlights.Override(new Color(1f, 0.7f, 0.42f)); dst.balance.Override(-25);
                var dvg = dp.Add<Vignette>(true); dvg.intensity.Override(0.55f); dvg.smoothness.Override(0.45f); dvg.color.Override(new Color(0.05f, 0.02f, 0.04f));
                var dbl = dp.Add<Bloom>(true); dbl.threshold.Override(0.9f); dbl.intensity.Override(1.6f); dbl.scatter.Override(0.8f);
                dv.sharedProfile = dp; foreach (var c in dp.components) AssetDatabase.AddObjectToAsset(c, dp); EditorUtility.SetDirty(dp);
                var todc = Object.FindFirstObjectByType<EchoTimeOfDay>(); if (todc) todc.duskVolume = dv;
                EditorUtility.SetDirty(prof); AssetDatabase.SaveAssets(); return;
            }
            var bloom = prof.Add<Bloom>(true); bloom.threshold.Override(0.85f); bloom.intensity.Override(0.9f); bloom.scatter.Override(0.7f);
            var vig = prof.Add<Vignette>(true); vig.intensity.Override(0.28f); vig.smoothness.Override(0.5f);
            var dof = prof.Add<DepthOfField>(true); dof.mode.Override(DepthOfFieldMode.Bokeh);
            dof.focusDistance.Override(23f); dof.focalLength.Override(95f); dof.aperture.Override(2.8f); dof.bladeCount.Override(6);
            var ca = prof.Add<ColorAdjustments>(true); ca.postExposure.Override(0.1f); ca.contrast.Override(20); ca.saturation.Override(4);
            ca.colorFilter.Override(new Color(1f, 0.97f, 0.92f));
            var tm = prof.Add<Tonemapping>(true); tm.mode.Override(TonemappingMode.Neutral);
            var wb = prof.Add<WhiteBalance>(true); wb.temperature.Override(4);
            var sh = prof.Add<ShadowsMidtonesHighlights>(true);
            sh.shadows.Override(new Vector4(0.9f, 0.95f, 1.1f, -0.1f)); sh.highlights.Override(new Vector4(1.1f, 1.04f, 0.92f, 0.1f));
            vol.sharedProfile = prof;
            foreach (var c in prof.components) AssetDatabase.AddObjectToAsset(c, prof);
            EditorUtility.SetDirty(prof); AssetDatabase.SaveAssets();
        }

        /// <summary>OT2-like grade for the 3D variant: ACES, crushed warm-amber highlights over cool shadows, strong vignette,
        /// bloom only on bright sources, and a narrow-focus Bokeh DoF whose depth falloff on the tilted camera reads as tilt-shift.</summary>
        static void Grade3D(VolumeProfile prof)
        {
            var bloom = prof.Add<Bloom>(true); bloom.threshold.Override(1.05f); bloom.intensity.Override(1.1f); bloom.scatter.Override(0.75f);
            var vig = prof.Add<Vignette>(true); vig.intensity.Override(0.46f); vig.smoothness.Override(0.42f); vig.color.Override(new Color(0.05f, 0.03f, 0.02f));
            var dof = prof.Add<DepthOfField>(true); dof.mode.Override(DepthOfFieldMode.Bokeh);
            dof.focusDistance.Override(Dist); dof.focalLength.Override(340f); dof.aperture.Override(1.1f);   // ~22-26 px CoC at frame top/bottom dof.bladeCount.Override(7);
            var tm = prof.Add<Tonemapping>(true); tm.mode.Override(TonemappingMode.ACES);
            var ca = prof.Add<ColorAdjustments>(true); ca.postExposure.Override(0.42f); ca.contrast.Override(22); ca.saturation.Override(-24);
            ca.colorFilter.Override(new Color(1f, 0.94f, 0.84f));
            var wb = prof.Add<WhiteBalance>(true); wb.temperature.Override(8);
            var st = prof.Add<SplitToning>(true); st.shadows.Override(new Color(0.36f, 0.48f, 0.6f)); st.highlights.Override(new Color(1f, 0.8f, 0.55f)); st.balance.Override(-15);
            var sh = prof.Add<ShadowsMidtonesHighlights>(true);
            sh.shadows.Override(new Vector4(0.85f, 0.92f, 1.08f, -0.18f)); sh.midtones.Override(new Vector4(1.02f, 0.98f, 0.94f, -0.04f)); sh.highlights.Override(new Vector4(1.08f, 1.0f, 0.88f, 0.05f));
        }

        public static void BuildPlayer()
        {
            var args = System.Environment.GetCommandLineArgs();
            var i = System.Array.IndexOf(args, "-out");
            var exe = i >= 0 ? args[i + 1] : "Build/Echo.exe";
            Town3D = System.Array.IndexOf(args, "-town3d") >= 0;
            var rep = BuildPipeline.BuildPlayer(new[] { ScenePath }, exe, BuildTarget.StandaloneWindows64, BuildOptions.None);
            Debug.Log("[Echo] player build " + rep.summary.result);
        }

        // ---------------------------------------------------------------- screenshots
        public static void Capture()
        {
            EditorSceneManager.OpenScene(ScenePath);
            var cam = Camera.main;
            var args = System.Environment.GetCommandLineArgs();
            string Arg(string k, string d) { var i = System.Array.IndexOf(args, k); return i >= 0 && i + 1 < args.Length ? args[i + 1] : d; }
            var outDir = Arg("-out", "shots"); Directory.CreateDirectory(outDir);
            int w = int.Parse(Arg("-w", "1920")), h = int.Parse(Arg("-h", "1080"));
            var shots = new[] { ("plaza", new Vector3(0, 0, -3)), ("ruins", new Vector3(24, 0, -8)), ("village", new Vector3(-8, 0, 6)) };
            foreach (var (name, pos) in shots)
            {
                var p = FindPlayer(); if (p && name == "plaza") pos.Set(p.position.x, 0, p.position.z);
                var off = new Vector3(0, Dist * Mathf.Sin(Pitch * Mathf.Deg2Rad), -Dist * Mathf.Cos(Pitch * Mathf.Deg2Rad));
                cam.transform.position = pos + off;
                var rt = new RenderTexture(w, h, 24, RenderTextureFormat.DefaultHDR); cam.targetTexture = rt;
                for (int i = 0; i < 2; i++) cam.Render();
                RenderTexture.active = rt;
                var tex = new Texture2D(w, h, TextureFormat.RGB24, false); tex.ReadPixels(new Rect(0, 0, w, h), 0, 0); tex.Apply();
                File.WriteAllBytes(Path.Combine(outDir, name + ".png"), tex.EncodeToPNG());
                cam.targetTexture = null; RenderTexture.active = null; Object.DestroyImmediate(rt);
            }
            var stack = VolumeManager.instance.stack;
            Debug.Log($"[Echo] vignette={stack.GetComponent<Vignette>().intensity.value} dof={stack.GetComponent<DepthOfField>().mode.value} pp={cam.GetUniversalAdditionalCameraData().renderPostProcessing} rp={GraphicsSettings.currentRenderPipeline}");
            Debug.Log("[Echo] captured to " + outDir);
        }

        static Transform FindPlayer() { var g = GameObject.Find("human_adventurer"); return g ? g.transform : null; }
    }
}
