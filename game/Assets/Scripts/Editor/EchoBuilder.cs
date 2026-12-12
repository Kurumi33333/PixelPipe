using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UIElements;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace EchoDemo.Editor
{
    /// <summary>Builds the playable scene of 雾灯谷 (Mistlamp Valley): URP + post FX, the follow camera, the player sprite,
    /// sun, sky and fog; the map itself comes from ValleyMap. Run headless (after ValleyKit.BuildAll):
    /// Unity -batchmode -projectPath game/EchoDemo -executeMethod EchoDemo.Editor.EchoBuilder.BuildAll -quit</summary>
    public static class EchoBuilder
    {
        const string Root = "Assets/Echo";
        /// <summary>The approved childhood protagonist, also used for NPC and creature placeholder art.</summary>
        public const string PlayerId = EchoLife.CharacterId;
        public const string ScenePath = "Assets/Valley/Valley.unity", BootPath = "Assets/Valley/Boot.unity";
        public static float Pitch = 22f, Fov = 15f, Dist = 58f;   // OT2 framing (tighter lens, fewer buildings in frame): the player ~9% of screen height at 2.3 m (the retired hero_child, 1.6 m, was only ~6%)
        public static readonly Vector3 Spawn = new Vector3(1.5f, 0, -7f);

        /// <summary>§439: Valley.unity is a hand-editable source file now, not a build output. The menu asks before overwriting it and the headless
        /// call only regenerates when `-regenerate` is passed, so a stray build can no longer wipe hand-placed objects.</summary>
        [MenuItem("Echo/Legacy/Regenerate Scene (overwrites hand edits)")]
        static void RegenerateMenu()
        {
            if (!EditorUtility.DisplayDialog("Regenerate the scene?", "This rebuilds Valley.unity from the scripts and DISCARDS every hand edit made in it (moved buildings, props...).\n\nSave a copy first if unsure.", "Regenerate", "Cancel")) return;
            RegenerateAll();
        }

        public static void BuildAll()
        {
            if (Application.isBatchMode && System.Array.IndexOf(System.Environment.GetCommandLineArgs(), "-regenerate") < 0)
            { Debug.LogWarning("[Echo] BuildAll skipped: Valley.unity is hand-edited source now. Pass -regenerate to overwrite it from the scripts."); return; }
            RegenerateAll();
        }

        static void RegenerateAll()
        {
            var rp = MakePipeline();
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            BuildWorld(rp);
            EditorSceneManager.SaveScene(scene, ScenePath);
            BuildBoot();
            Debug.Log("[Echo] scene built " + ScenePath);
        }

        /// <summary>The persistent Boot scene (first in the build): only the root LifetimeScope; it loads the Valley scene additively.</summary>
        static void BuildBoot()
        {
            var boot = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            new GameObject("Boot").AddComponent<EchoBoot>();
            EditorSceneManager.SaveScene(boot, BootPath);
            EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene(BootPath, true), new EditorBuildSettingsScene(ScenePath, true) };
        }

        static UniversalRenderPipelineAsset MakePipeline()
        {
            var rd = AssetDatabase.LoadAssetAtPath<UniversalRendererData>($"{Root}/EchoRenderer.asset");
            if (!rd) { rd = ScriptableObject.CreateInstance<UniversalRendererData>(); AssetDatabase.CreateAsset(rd, $"{Root}/EchoRenderer.asset"); }
            { var ppd = AssetDatabase.LoadAssetAtPath<Object>("Packages/com.unity.render-pipelines.universal/Runtime/Data/PostProcessData.asset");
              var rso = new SerializedObject(rd); var pp = rso.FindProperty("postProcessData");
              if (pp != null && ppd) { pp.objectReferenceValue = ppd; rso.ApplyModifiedProperties(); EditorUtility.SetDirty(rd); } }
            var rp = AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>($"{Root}/EchoURP.asset");
            if (!rp) { rp = UniversalRenderPipelineAsset.Create(rd); AssetDatabase.CreateAsset(rp, $"{Root}/EchoURP.asset"); }
            var so = new SerializedObject(rp);
            void Set(string n, int v) { var p = so.FindProperty(n); if (p != null) p.intValue = v; }
            Set("m_MSAA", 2); Set("m_SupportsHDR", 1); Set("m_ColorGradingMode", 1); Set("m_RequireDepthTexture", 1);   // the river reads scene depth
            Set("m_MainLightShadowsSupported", 1); Set("m_MainLightShadowmapResolution", 2048); Set("m_ShadowCascadeCount", 2); Set("m_SoftShadowsSupported", 1);
            { var p = so.FindProperty("m_ShadowDistance"); if (p != null) p.floatValue = 90f; }
            Set("m_AdditionalLightShadowsSupported", 0);
            SetSsao(rd); SetPainterly(rd); SetEchoHaze(rd); SetTiltShift(rd);
            so.ApplyModifiedProperties();
            GraphicsSettings.defaultRenderPipeline = rp;
            for (var i = 0; i < QualitySettings.names.Length; i++) { QualitySettings.SetQualityLevel(i); QualitySettings.renderPipeline = rp; }
            AssetDatabase.SaveAssets();
            return rp;
        }

        /// <summary>Painterly pass (Kuwahara flatten + palette quantise); kept but switched off, the pixel look comes from textures (EchoPixelTextures).</summary>
        static void SetPainterly(UniversalRendererData rd)
        {
            var mat = AssetDatabase.LoadAssetAtPath<Material>($"{Root}/Painterly.mat");
            if (!mat) { mat = new Material(Shader.Find("Echo/Painterly")); SaveAsset(mat, $"{Root}/Painterly.mat"); }
            mat.SetFloat("_Radius", 3f); mat.SetFloat("_Levels", 10f); EditorUtility.SetDirty(mat);
            var feat = rd.rendererFeatures.OfType<FullScreenPassRendererFeature>().FirstOrDefault(f => f.name == "Painterly");
            if (!feat)
            {
                feat = ScriptableObject.CreateInstance<FullScreenPassRendererFeature>(); feat.name = "Painterly";
                AssetDatabase.AddObjectToAsset(feat, rd);
                AssetDatabase.TryGetGUIDAndLocalFileIdentifier(feat, out string _, out long localId);
                var rso = new SerializedObject(rd);
                var list = rso.FindProperty("m_RendererFeatures"); list.arraySize++; list.GetArrayElementAtIndex(list.arraySize - 1).objectReferenceValue = feat;
                var map = rso.FindProperty("m_RendererFeatureMap"); map.arraySize++; map.GetArrayElementAtIndex(map.arraySize - 1).longValue = localId;
                rso.ApplyModifiedProperties();
            }
            feat.passMaterial = mat; feat.passIndex = 0; feat.injectionPoint = FullScreenPassRendererFeature.InjectionPoint.BeforeRenderingTransparents;
            feat.fetchColorBuffer = true; feat.requirements = ScriptableRenderPassInput.Color; feat.SetActive(false);
            EditorUtility.SetDirty(feat); EditorUtility.SetDirty(rd);
        }

        /// <summary>Depth-based distance and height haze with a warm forward-scattering sun glow.</summary>
        static void SetEchoHaze(UniversalRendererData rd)
        {
            var mat = AssetDatabase.LoadAssetAtPath<Material>($"{Root}/EchoHaze.mat");
            if (!mat) { mat = new Material(Shader.Find("Echo/Haze")); SaveAsset(mat, $"{Root}/EchoHaze.mat"); }
            mat.SetVector("_SunDir", new Vector4(0.307f, 0.438f, 0.845f, 0));
            mat.SetColor("_HazeColor", new Color(1f, 0.78f, 0.5f)); mat.SetFloat("_Density", 0.0055f); mat.SetFloat("_Scatter", 2f); EditorUtility.SetDirty(mat);
            var feat = rd.rendererFeatures.OfType<FullScreenPassRendererFeature>().FirstOrDefault(f => f.name == "EchoHaze");
            if (!feat)
            {
                feat = ScriptableObject.CreateInstance<FullScreenPassRendererFeature>(); feat.name = "EchoHaze";
                AssetDatabase.AddObjectToAsset(feat, rd);
                AssetDatabase.TryGetGUIDAndLocalFileIdentifier(feat, out string _, out long localId);
                var rso = new SerializedObject(rd);
                var list = rso.FindProperty("m_RendererFeatures"); list.arraySize++; list.GetArrayElementAtIndex(list.arraySize - 1).objectReferenceValue = feat;
                var map = rso.FindProperty("m_RendererFeatureMap"); map.arraySize++; map.GetArrayElementAtIndex(map.arraySize - 1).longValue = localId;
                rso.ApplyModifiedProperties();
            }
            feat.passMaterial = mat; feat.passIndex = 0; feat.injectionPoint = FullScreenPassRendererFeature.InjectionPoint.BeforeRenderingPostProcessing;
            feat.fetchColorBuffer = true; feat.requirements = ScriptableRenderPassInput.Color | ScriptableRenderPassInput.Depth; feat.SetActive(true);
            EditorUtility.SetDirty(feat); EditorUtility.SetDirty(rd);
        }

        /// <summary>Tilt-shift full-screen pass before post-processing (so bloom and the grade act on the blurred picture).</summary>
        static void SetTiltShift(UniversalRendererData rd)
        {
            var mat = AssetDatabase.LoadAssetAtPath<Material>($"{Root}/TiltShift.mat");
            if (!mat) { mat = new Material(Shader.Find("Echo/TiltShift")); SaveAsset(mat, $"{Root}/TiltShift.mat"); }
            mat.SetFloat("_Band", 0.22f); mat.SetFloat("_Soft", 0.5f); mat.SetFloat("_Radius", 11f); mat.SetFloat("_Bias", 1.6f); mat.SetFloat("_Top", 0.6f); mat.SetFloat("_Depth", 0.25f); mat.SetFloat("_DepthStart", 0.6f); EditorUtility.SetDirty(mat);   // §417: the far half softly out of focus like the references, the foreground melts
            var feat = rd.rendererFeatures.OfType<FullScreenPassRendererFeature>().FirstOrDefault(f => f.name == "TiltShift");
            if (!feat)
            {
                feat = ScriptableObject.CreateInstance<FullScreenPassRendererFeature>(); feat.name = "TiltShift";
                AssetDatabase.AddObjectToAsset(feat, rd);
                AssetDatabase.TryGetGUIDAndLocalFileIdentifier(feat, out string _, out long localId);
                var rso = new SerializedObject(rd);
                var list = rso.FindProperty("m_RendererFeatures"); list.arraySize++; list.GetArrayElementAtIndex(list.arraySize - 1).objectReferenceValue = feat;
                var map = rso.FindProperty("m_RendererFeatureMap"); map.arraySize++; map.GetArrayElementAtIndex(map.arraySize - 1).longValue = localId;
                rso.ApplyModifiedProperties();
            }
            feat.passMaterial = mat; feat.passIndex = 0; feat.injectionPoint = FullScreenPassRendererFeature.InjectionPoint.BeforeRenderingPostProcessing;
            feat.fetchColorBuffer = true; feat.requirements = ScriptableRenderPassInput.Color; feat.SetActive(true);
            EditorUtility.SetDirty(feat); EditorUtility.SetDirty(rd);
            MoveFeatureBefore(rd, rd.rendererFeatures.OfType<FullScreenPassRendererFeature>().FirstOrDefault(f => f.name == "EchoHaze"), feat);
        }

        static void MoveFeatureBefore(UniversalRendererData rd, ScriptableRendererFeature feature, ScriptableRendererFeature before)
        {
            if (!feature || !before) return;
            var rso = new SerializedObject(rd);
            var list = rso.FindProperty("m_RendererFeatures"); var map = rso.FindProperty("m_RendererFeatureMap");
            if (list == null || map == null || list.arraySize != map.arraySize) return;
            int from = -1, to = -1;
            for (int i = 0; i < list.arraySize; i++)
            {
                var item = list.GetArrayElementAtIndex(i).objectReferenceValue;
                if (item == feature) from = i;
                if (item == before) to = i;
            }
            if (from <= to || from < 0 || to < 0) return;
            var moved = list.GetArrayElementAtIndex(from).objectReferenceValue; long movedId = map.GetArrayElementAtIndex(from).longValue;
            for (int i = from; i > to; i--)
            {
                list.GetArrayElementAtIndex(i).objectReferenceValue = list.GetArrayElementAtIndex(i - 1).objectReferenceValue;
                map.GetArrayElementAtIndex(i).longValue = map.GetArrayElementAtIndex(i - 1).longValue;
            }
            list.GetArrayElementAtIndex(to).objectReferenceValue = moved; map.GetArrayElementAtIndex(to).longValue = movedId;
            rso.ApplyModifiedProperties(); EditorUtility.SetDirty(rd);
        }

        /// <summary>Screen-space AO: contact darkening under eaves, at wall feet and between trees.</summary>
        static void SetSsao(UniversalRendererData rd)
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
            F("Intensity", 1.4f); F("Radius", 0.5f); F("DirectLightingStrength", 0.25f); F("Falloff", 120f);
            // half-resolution AO with few samples: the contact darkening survives, the cost drops by about three quarters
            void I(string n, int v) { var p = fso.FindProperty("m_Settings." + n); if (p == null) return; if (p.propertyType == SerializedPropertyType.Boolean) p.boolValue = v != 0; else p.intValue = v; }
            I("AOMethod", 1); I("Downsample", 1); I("Samples", 2); I("BlurQuality", 2);
            fso.ApplyModifiedProperties();
            feat.SetActive(false); EditorUtility.SetDirty(feat); EditorUtility.SetDirty(rd);
        }

        // ---------------------------------------------------------------- world
        static void BuildWorld(UniversalRenderPipelineAsset rp)
        {
            // warm backlight from the valley, cool blue fill and pale haze: the valley morning of the design board
            var sky = new Material(Shader.Find("Skybox/Procedural"));
            sky.SetColor("_SkyTint", new Color(0.52f, 0.66f, 0.9f)); sky.SetColor("_GroundColor", new Color(0.55f, 0.6f, 0.62f));
            sky.SetFloat("_AtmosphereThickness", 0.8f); sky.SetFloat("_Exposure", 1.25f); sky.SetFloat("_SunSize", 0.03f);
            SaveAsset(sky, "Assets/Valley/Sky.mat"); RenderSettings.skybox = sky;
            RenderSettings.ambientMode = AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = new Color(0.32f, 0.38f, 0.58f); RenderSettings.ambientEquatorColor = new Color(0.25f, 0.29f, 0.41f); RenderSettings.ambientGroundColor = new Color(0.14f, 0.15f, 0.22f);
            RenderSettings.ambientIntensity = 0.55f;
            RenderSettings.fog = true; RenderSettings.fogMode = FogMode.ExponentialSquared;
            RenderSettings.fogColor = new Color(0.7f, 0.5f, 0.35f); RenderSettings.fogDensity = 0.002f;

            var sun = new GameObject("Sun").AddComponent<Light>(); sun.type = LightType.Directional;
            sun.transform.rotation = Quaternion.Euler(26, 200, 0); sun.intensity = 2.3f; sun.color = new Color(1f, 0.72f, 0.48f);
            sun.shadows = LightShadows.Soft; sun.shadowStrength = 0.85f; sun.shadowBias = 0.05f; sun.shadowNormalBias = 0.3f;
            RenderSettings.sun = sun;
            // §516: no light pool above the player; the hero is lit by the scene like everybody else
            var ck = $"{Root}/cookie_dapple.png";
            var cti = (TextureImporter)AssetImporter.GetAtPath(ck);
            if (cti) { cti.textureType = TextureImporterType.Default; cti.wrapMode = TextureWrapMode.Repeat; cti.filterMode = FilterMode.Bilinear; cti.mipmapEnabled = false; cti.sRGBTexture = false; cti.SaveAndReimport(); }
            sun.cookie = AssetDatabase.LoadAssetAtPath<Texture2D>(ck);   // dappled canopy light breaking up the flat lit ground
            var sud = sun.gameObject.GetComponent<UniversalAdditionalLightData>() ?? sun.gameObject.AddComponent<UniversalAdditionalLightData>();
            sud.lightCookieSize = new Vector2(34f, 34f);

            ValleyMap.Build();

            var tod = new GameObject("TimeOfDay").AddComponent<EchoTimeOfDay>(); tod.sun = sun; tod.glow = new Material[0];

            var spriteMat = new Material(Shader.Find("Echo/SpriteLit")); SaveAsset(spriteMat, $"{Root}/SpriteMat.mat");
            var shadowSprite = MakeShadowSprite();
            ShadowMat = new Material(Shader.Find("Echo/Shadow")); SaveAsset(ShadowMat, $"{Root}/ShadowMat.mat");
            var chars = new GameObject("Characters").transform;
            // the protagonist at his own world height from Assets/Echo/character_heights.json — no Q-style scale factor
            CheckPlayerClips();
            var player = AddCharacter(chars, PlayerId, Spawn.x, Spawn.z, spriteMat, shadowSprite);
            if (player)
            {
                Debug.Log($"[Echo] player {PlayerId} height {HeightOf(PlayerId, CharHeight)} m");
                var dm = new Material(Shader.Find("Sprites/Default")); dm.mainTexture = AssetDatabase.LoadAssetAtPath<Texture2D>($"{Root}/glow.png"); SaveAsset(dm, $"{Root}/DustMat.mat");
                player.AddComponent<EchoDust>().mat = dm; player.AddComponent<EchoMagic>(); player.AddComponent<EchoSkill>();
            }
            AddParticles(Spawn);
            var hud = new GameObject("Hud").AddComponent<EchoHud>(); hud.doc = hud.gameObject.AddComponent<UIDocument>();
            // panel and page are assigned at runtime: EchoHud.Awake takes the shared vector panel (EchoVec) and Assets/UI2/Resources/EchoHud.uxml
            hud.player = player ? player.transform : null; hud.timeOfDay = tod;
            var psr = player ? player.GetComponentInChildren<SpriteRenderer>() : null; if (psr) hud.portrait = psr.sprite;
            new GameObject("Scope").AddComponent<ValleyScope>(); {
                var life = new GameObject("Life").AddComponent<EchoLife>(); var tpl = new GameObject("Templates"); tpl.transform.SetParent(life.transform); tpl.SetActive(false);   // inactive: real creature sprites, cloned at runtime
                life.petTpl = CreatureTemplate(tpl.transform, "ling_wei_tu", HeightOf("ling_wei_tu", 1.0f), spriteMat); life.shadeTpl = CreatureTemplate(tpl.transform, "mist_shade", HeightOf("mist_shade", 1.5f), spriteMat); life.mossTpl = CreatureTemplate(tpl.transform, "tai_rong_tuan", HeightOf("tai_rong_tuan", 1.1f), spriteMat);
                var npcs = new System.Collections.Generic.List<EchoLife.NpcTpl>();
                foreach (var (key, id, scale) in new[] { ("elder", "village_elder", 0.95f), ("smith", "oni_blacksmith", 1.08f), ("trader", "village_trader", 1f), ("luoya", "luoya", 0.8f), ("nomi", "nomi", 0.78f), ("mother", "mother", 1.0f), ("father", "father", 1.08f), ("teacher", "mage_teacher", 1.05f) })
                { var t = CreatureTemplate(tpl.transform, id, HeightOf(id, CharHeight * scale), spriteMat); if (t) npcs.Add(new EchoLife.NpcTpl { key = key, tpl = t }); }
                life.npcTpls = npcs.ToArray();
            }
            new GameObject("Shots").AddComponent<EchoShots>(); new GameObject("WalkTest").AddComponent<EchoWalkTest>(); new GameObject("Perf").AddComponent<EchoPerf>();
            AddCamera(player ? player.transform : null);
            AddVolume(tod);
        }

        /// <summary>The animator states the player controllers ask for (EchoPlayer idle/walk/run, EchoSkill attack, EchoMagic cast,
        /// EchoVitals hurt) times the four facings. A missing one means the game falls back to another clip (run → walk) or keeps
        /// the last pose, so the build logs the gap instead of staying silent.</summary>
        static void CheckPlayerClips()
        {
            var ctrl = AssetDatabase.LoadAssetAtPath<UnityEditor.Animations.AnimatorController>($"{Root}/Characters/{PlayerId}/{PlayerId}.controller");
            if (!ctrl) { Debug.LogWarning("[Echo] player " + PlayerId + ": no exported controller"); return; }
            var have = new System.Collections.Generic.HashSet<string>();
            foreach (var layer in ctrl.layers) foreach (var cs in layer.stateMachine.states) have.Add(cs.state.name);
            var missing = new System.Collections.Generic.List<string>();
            foreach (var prefix in new[] { "idle_", "walk_", "run_", "attack_", "cast_", "hurt_" }) foreach (var f in new[] { "e", "n", "s", "w" })
                if (!have.Contains(prefix + f)) missing.Add(prefix + f);
            if (missing.Count == 0) Debug.Log($"[Echo] player {PlayerId}: 24 controller clips present ({have.Count} states)");
            else Debug.LogWarning($"[Echo] player {PlayerId}: missing controller clips {string.Join(", ", missing)}");
        }

        static Material ShadowMat;
        public static void SaveAsset(Object o, string path) { AssetDatabase.DeleteAsset(path); AssetDatabase.CreateAsset(o, path); }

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
            return AssetDatabase.LoadAssetAtPath<Sprite>($"{Root}/shadow.png");
        }

        static void AddShadow(Transform parent, float width, float aspect, Sprite shadow)
        {
            var s = new GameObject("shadow"); s.transform.SetParent(parent);
            s.transform.position = parent.position + new Vector3(0.15f, 0.03f, -0.05f);
            s.transform.rotation = Quaternion.Euler(90, 0, 0);
            s.transform.localScale = new Vector3(width, width * aspect, 1);
            var r = s.AddComponent<SpriteRenderer>(); r.sprite = shadow; r.sortingOrder = -50; r.sharedMaterial = ShadowMat;
        }

        const float CharHeight = 2.3f;

        [System.Serializable] class HeightList { public HeightRow[] items; }
        [System.Serializable] class HeightRow { public string id; public float height; }

        static HeightList heightList;
        /// <summary>World height in metres for a character id, from Assets/Echo/character_heights.json (read once), else <paramref name="fallback"/>.</summary>
        static float HeightOf(string id, float fallback)
        {
            if (heightList == null)
            {
                heightList = new HeightList { items = new HeightRow[0] };
                var path = Application.dataPath + "/Echo/character_heights.json";
                try
                {
                    if (File.Exists(path))
                    {
                        var parsed = JsonUtility.FromJson<HeightList>("{\"items\":" + File.ReadAllText(path) + "}");
                        if (parsed != null && parsed.items != null) heightList = parsed;
                    }
                    else Debug.LogWarning("no character_heights.json at " + path);
                }
                catch (System.Exception e) { Debug.LogWarning("character_heights.json ignored: " + e.Message); }
            }
            foreach (var row in heightList.items) if (row != null && row.id == id && row.height > 0) return row.height;
            return fallback;
        }

        /// <summary>An exported PixelPipe character (Assets/Echo/Characters/{id}): upright billboard sprite, animator, the
        /// player controller, a soft blob shadow. World height comes from character_heights.json, else CharHeight.</summary>
        static GameObject AddCharacter(Transform parent, string id, float x, float z, Material mat, Sprite shadow)
        {
            var dir = $"{Root}/Characters/{id}";
            var ctrl = AssetDatabase.LoadAssetAtPath<UnityEditor.Animations.AnimatorController>($"{dir}/{id}.controller");
            if (!ctrl) { Debug.LogWarning("no exported character " + id); return null; }
            var g = new GameObject(id); g.transform.SetParent(parent); g.transform.position = new Vector3(x, EchoTerrain.Height(x, z), z);
            var holder = new GameObject("sprite"); holder.transform.SetParent(g.transform, false);
            var r = holder.AddComponent<SpriteRenderer>(); r.sharedMaterial = mat; r.shadowCastingMode = ShadowCastingMode.On;
            var idle = Directory.GetFiles(dir, "idle_s.png").FirstOrDefault() ?? Directory.GetFiles(dir, "walk_s.png").FirstOrDefault();
            if (idle != null) r.sprite = AssetDatabase.LoadAllAssetsAtPath(idle.Replace('\\', '/')).OfType<Sprite>().OrderBy(s => s.name).First();
            // clips drawn at different native sizes keep one world height (EchoKeepHeight); measured from the PNGs here
            var pngs = Directory.GetFiles(dir, "*.png").Select(p => p.Replace('\\', '/')).ToArray();
            float h = HeightOf(id, CharHeight);
            var kh = holder.AddComponent<EchoKeepHeight>(); kh.target = h;
            kh.clips = pngs.Select(p => AssetDatabase.LoadAssetAtPath<Texture2D>(p)).ToArray();
            kh.heightPx = pngs.Select(OpaqueHeight).ToArray(); kh.refPx = StandingPx(kh);
            holder.transform.localScale = Vector3.one * (h / Mathf.Max(0.5f, r.sprite ? r.sprite.bounds.size.y : 3f));
            if (r.sprite) { int k = System.Array.IndexOf(kh.clips, r.sprite.texture); if (k >= 0 && kh.heightPx[k] > 0) holder.transform.localScale = Vector3.one * (h / (kh.heightPx[k] / 32f)); }
            holder.AddComponent<EchoBillboard>();
            holder.AddComponent<Animator>().runtimeAnimatorController = ctrl;
            g.AddComponent<EchoPlayer>().bounds = new Vector2(ValleyMap.Half - 10, ValleyMap.Half - 10);
            AddShadow(g.transform, 1.5f, 0.45f, shadow);
            return g;
        }
        /// <summary>A sprite holder using the approved character's art, retaining the creature's identity and world height.</summary>
        static GameObject CreatureTemplate(Transform parent, string id, float height, Material mat)
        {
            var dir = $"{Root}/Characters/{PlayerId}";
            var ctrl = AssetDatabase.LoadAssetAtPath<UnityEditor.Animations.AnimatorController>($"{dir}/{PlayerId}.controller"); if (!ctrl) { Debug.LogWarning("no exported character " + PlayerId); return null; }
            var h = new GameObject("tpl_" + id); h.transform.SetParent(parent, false);
            var r = h.AddComponent<SpriteRenderer>(); r.sharedMaterial = mat; r.shadowCastingMode = ShadowCastingMode.On;
            var idle = Directory.GetFiles(dir, "idle_e.png").FirstOrDefault() ?? Directory.GetFiles(dir, "idle_s.png").FirstOrDefault(); if (idle != null) r.sprite = AssetDatabase.LoadAllAssetsAtPath(idle.Replace('\\', '/')).OfType<Sprite>().OrderBy(s => s.name).First();
            var pngs = Directory.GetFiles(dir, "*.png").Select(p => p.Replace('\\', '/')).ToArray();
            var kh = h.AddComponent<EchoKeepHeight>(); kh.target = height; kh.clips = pngs.Select(p => AssetDatabase.LoadAssetAtPath<Texture2D>(p)).ToArray(); kh.heightPx = pngs.Select(OpaqueHeight).ToArray(); kh.refPx = StandingPx(kh);
            h.AddComponent<EchoBillboard>(); h.AddComponent<Animator>().runtimeAnimatorController = ctrl;
            return h;
        }
        /// <summary>The standing height in pixels: the tallest idle sheet. Every clip is drawn at this one scale (§514).</summary>
        public static float StandingPx(EchoKeepHeight kh)
        {
            float m = 0; for (int i = 0; i < kh.clips.Length; i++) if (kh.clips[i] && kh.clips[i].name.StartsWith("idle_") && kh.heightPx[i] > m) m = kh.heightPx[i];
            return m;
        }
        /// <summary>Re-bake every EchoKeepHeight in the open scene from the current PNGs (the saved scene holds serialized copies).</summary>
        [MenuItem("Echo/Legacy/Rebake character heights")]
        public static void RebakeHeights()
        {
            int n = 0;
            foreach (var kh in Object.FindObjectsByType<EchoKeepHeight>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                if (kh.clips == null) continue;
                kh.heightPx = kh.clips.Select(t => t ? OpaqueHeight(AssetDatabase.GetAssetPath(t)) : 0f).ToArray(); kh.refPx = StandingPx(kh);
                EditorUtility.SetDirty(kh); n++;
            }
            UnityEditor.SceneManagement.EditorSceneManager.MarkAllScenesDirty();
            Debug.Log($"Rebaked {n} EchoKeepHeight");
        }
        /// <summary>Opaque pixel rows of a clip sheet (all frames in one row): the drawn character's height in pixels.</summary>
        static float OpaqueHeight(string png)
        {
            var t = new Texture2D(2, 2); if (!t.LoadImage(File.ReadAllBytes(png))) return 0;
            var px = t.GetPixels32(); int top = -1, bot = -1;
            for (int y = 0; y < t.height; y++) for (int x = 0; x < t.width; x++) if (px[y * t.width + x].a > 127) { if (bot < 0) bot = y; top = y; break; }
            Object.DestroyImmediate(t); return top < 0 ? 0 : top - bot + 1;
        }

        /// <summary>Drifting light motes over the village.</summary>
        static void AddParticles(Vector3 centre)
        {
            var g = new GameObject("Motes"); g.transform.position = centre + new Vector3(0, 3, 6);
            var ps = g.AddComponent<ParticleSystem>();
            var main = ps.main; main.startLifetime = 9; main.startSpeed = 0.15f; main.startSize = 0.22f; main.maxParticles = 300;
            main.startColor = new ParticleSystem.MinMaxGradient(new Color(1f, 0.92f, 0.6f, 0.9f), new Color(0.7f, 0.95f, 1f, 0.9f)); main.simulationSpace = ParticleSystemSimulationSpace.World;
            var em = ps.emission; em.rateOverTime = 30;
            var sh = ps.shape; sh.shapeType = ParticleSystemShapeType.Box; sh.scale = new Vector3(60, 6, 50);
            var vel = ps.velocityOverLifetime; vel.enabled = true; vel.space = ParticleSystemSimulationSpace.World;
            vel.x = new ParticleSystem.MinMaxCurve(-0.3f, 0.3f); vel.y = new ParticleSystem.MinMaxCurve(0.05f, 0.35f); vel.z = new ParticleSystem.MinMaxCurve(-0.3f, 0.3f);
            var col = ps.colorOverLifetime; col.enabled = true;
            var gr = new Gradient(); gr.SetKeys(new[] { new GradientColorKey(Color.white, 0), new GradientColorKey(Color.white, 1) },
                new[] { new GradientAlphaKey(0, 0), new GradientAlphaKey(1, 0.2f), new GradientAlphaKey(1, 0.8f), new GradientAlphaKey(0, 1) });
            col.color = gr;
            var pr = g.GetComponent<ParticleSystemRenderer>(); pr.renderMode = ParticleSystemRenderMode.Billboard;
            var mm = new Material(Shader.Find("Echo/Mote")); mm.SetTexture("_MainTex", AssetDatabase.LoadAssetAtPath<Texture2D>($"{Root}/glow.png"));
            SaveAsset(mm, $"{Root}/MoteMat.mat"); pr.sharedMaterial = mm;
        }

        static void AddCamera(Transform player)
        {
            var go = new GameObject("Main Camera") { tag = "MainCamera" };
            var cam = go.AddComponent<Camera>(); cam.fieldOfView = Fov; cam.nearClipPlane = 0.5f; cam.farClipPlane = 900; cam.allowHDR = true; cam.allowMSAA = true;
            cam.clearFlags = CameraClearFlags.Skybox;
            cam.transparencySortMode = TransparencySortMode.CustomAxis; cam.transparencySortAxis = new Vector3(0, 0, 1);
            var ud = go.AddComponent<UniversalAdditionalCameraData>(); ud.renderPostProcessing = true; ud.antialiasing = AntialiasingMode.None;   // §462: the pipeline's MSAA handles edges; SMAA only softened them again
            ud.requiresDepthTexture = true;
            go.AddComponent<AudioListener>();
            var off = new Vector3(0, Dist * Mathf.Sin(Pitch * Mathf.Deg2Rad), -Dist * Mathf.Cos(Pitch * Mathf.Deg2Rad));
            go.transform.rotation = Quaternion.Euler(Pitch, 0, 0);
            var ec = go.AddComponent<EchoCamera>(); ec.target = player; ec.offset = off;
            var lp = Object.FindFirstObjectByType<EchoLightPool>(); if (lp) lp.target = player;
            go.transform.position = (player ? player.position : Vector3.zero) + off;
        }

        /// <summary>OT2-like grade: ACES, warm highlights over cool shadows, vignette, bloom on bright sources, and a (the diorama blur is the
        /// Echo/TiltShift renderer feature, not a depth-of-field). A dusk profile is blended in by EchoTimeOfDay.</summary>
        static void AddVolume(EchoTimeOfDay tod)
        {
            var go = new GameObject("PostFX"); var vol = go.AddComponent<Volume>(); vol.isGlobal = true;
            var prof = ScriptableObject.CreateInstance<VolumeProfile>(); SaveAsset(prof, $"{Root}/PostFX.asset");
            var bloom = prof.Add<Bloom>(true); bloom.threshold.Override(1.0f); bloom.intensity.Override(1.3f); bloom.scatter.Override(0.8f);
            var vig = prof.Add<Vignette>(true); vig.intensity.Override(0.38f); vig.smoothness.Override(0.42f); vig.color.Override(new Color(0.05f, 0.03f, 0.02f));
            var tm = prof.Add<Tonemapping>(true); tm.mode.Override(TonemappingMode.ACES);
            var ca = prof.Add<ColorAdjustments>(true); ca.postExposure.Override(0.04f); ca.contrast.Override(12); ca.saturation.Override(-22);
            var lgg = prof.Add<LiftGammaGain>(true); lgg.lift.Override(new Vector4(1, 1, 1, 0.015f));   // small black floor: OT2 shadows stay readable, nothing is pure black
            ca.colorFilter.Override(new Color(1f, 0.92f, 0.8f));
            var wb = prof.Add<WhiteBalance>(true); wb.temperature.Override(22);
            var st = prof.Add<SplitToning>(true); st.shadows.Override(new Color(0.2f, 0.42f, 0.45f)); st.highlights.Override(new Color(1f, 0.79f, 0.55f)); st.balance.Override(-5);
            vol.sharedProfile = prof; foreach (var c in prof.components) AssetDatabase.AddObjectToAsset(c, prof);
            var dgo = new GameObject("PostFX_Dusk"); var dv = dgo.AddComponent<Volume>(); dv.isGlobal = true; dv.priority = 1; dv.weight = 0;
            var dp = ScriptableObject.CreateInstance<VolumeProfile>(); SaveAsset(dp, $"{Root}/PostFX_Dusk.asset");
            var dca = dp.Add<ColorAdjustments>(true); dca.postExposure.Override(0.28f); dca.contrast.Override(14); dca.saturation.Override(-14); dca.colorFilter.Override(new Color(1f, 0.86f, 0.74f));
            var dst = dp.Add<SplitToning>(true); dst.shadows.Override(new Color(0.26f, 0.32f, 0.5f)); dst.highlights.Override(new Color(1f, 0.7f, 0.42f)); dst.balance.Override(-25);
            var dlg = dp.Add<LiftGammaGain>(true); dlg.lift.Override(new Vector4(1, 1, 1, 0.015f));
            var dvg = dp.Add<Vignette>(true); dvg.intensity.Override(0.4f); dvg.smoothness.Override(0.45f); dvg.color.Override(new Color(0.05f, 0.02f, 0.04f));
            var dbl = dp.Add<Bloom>(true); dbl.threshold.Override(0.78f); dbl.intensity.Override(1.8f); dbl.scatter.Override(0.85f);
            dv.sharedProfile = dp; foreach (var c in dp.components) AssetDatabase.AddObjectToAsset(c, dp);
            tod.duskVolume = dv;
            EditorUtility.SetDirty(prof); EditorUtility.SetDirty(dp); AssetDatabase.SaveAssets();
        }

        public static void BuildPlayer()
        {
            var args = System.Environment.GetCommandLineArgs();
            var i = System.Array.IndexOf(args, "-out");
            var exe = i >= 0 ? args[i + 1] : "Build/Echo.exe";
            PlayerSettings.defaultScreenWidth = 1920; PlayerSettings.defaultScreenHeight = 1080; PlayerSettings.fullScreenMode = FullScreenMode.FullScreenWindow; PlayerSettings.resizableWindow = true;
            // Direct3D 12 on this laptop (RTX 4070, hybrid) showed ~150 ms stalls every 10-20 s even on an idle scene and ~20% lower frame rate; Direct3D 11 does not (handbook §285).
            PlayerSettings.SetUseDefaultGraphicsAPIs(BuildTarget.StandaloneWindows64, false);
            PlayerSettings.SetGraphicsAPIs(BuildTarget.StandaloneWindows64, new[] { UnityEngine.Rendering.GraphicsDeviceType.Direct3D11 });
            var rep = BuildPipeline.BuildPlayer(new[] { BootPath, ScenePath }, exe, BuildTarget.StandaloneWindows64, BuildOptions.None);
            Debug.Log("[Echo] player build " + rep.summary.result);
            if (rep.summary.result != UnityEditor.Build.Reporting.BuildResult.Succeeded)
                throw new System.InvalidOperationException("Player build failed: " + rep.summary.result);
        }
    }
}
