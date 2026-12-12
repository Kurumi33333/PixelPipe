using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using Debug = UnityEngine.Debug;

namespace EchoDemo.Editor.WorldPcg
{
    public static partial class Room01LightingLabEditor
    {
        [Serializable]
        private class UrpPbrAfterReport
        {
            public string label;
            public bool reflectionProbeBaked;
            public string reflectionProbeMode;
            public string reflectionProbeTexture;
            public float hdrMaxLuma;
            public float hdrP90Luma;
            public float hdrP99Luma;
            public float pctAbove088;
            public float pctAbove100;
            public float pctAbove150;
            public double[] roundMs;
            public double meanMs;
            public int drawCalls;
            public int batches;
            public int triangles;
            public int setPassCalls;
        }

        [MenuItem("Echo/Lighting/Lab/4. Apply URP PBR Materials, ReflectionProbe & Capture After")]
        public static void ApplyUrpPbrUpgradeAndCapture()
        {
            Scene activeScene = SceneManager.GetActiveScene();
            if (!activeScene.IsValid() || !activeScene.path.EndsWith("Room01_HomeHomestead.unity", StringComparison.OrdinalIgnoreCase))
            {
                Debug.LogError($"[LightingLab] Expected Room01_HomeHomestead.unity to be active, got '{activeScene.path}'. Aborting.");
                return;
            }

            EnsureLabAssets(out int labRendererIndex);

            // A. Calibrate Room 01 Materials
            CalibrateUrpLitMat("Assets/Valley/Pcg/Rooms/Room01_StairBeamsMat.mat", true, 0f, 0.48f, new Color(0.86f, 0.82f, 0.76f, 1f));
            CalibrateUrpLitMat("Assets/Valley/Materials/Props/RoomProp_stone02.mat", true, 0f, 0.36f, new Color(0.80f, 0.76f, 0.70f, 1f));
            CalibrateUrpLitMat("Assets/Valley/Materials/Props/RoomProp_metal02.mat", true, 0.85f, 0.62f, new Color(0.78f, 0.76f, 0.74f, 1f));

            string[] woodMats =
            {
                "Assets/Valley/Materials/Props/RoomProp_planks03.mat",
                "Assets/Valley/Materials/Props/RoomProp_planks05.mat",
                "Assets/Valley/Materials/Props/RoomProp_wood05.mat",
                "Assets/Valley/Materials/Props/RoomProp_wood06.mat",
                "Assets/Valley/Materials/Props/RoomProp_wood_detail.mat",
                "Assets/Valley/Materials/Props/RoomProp_rooftiles05.mat"
            };
            foreach (var p in woodMats)
                CalibrateUrpLitMat(p, true, 0f, 0.28f, new Color(0.82f, 0.78f, 0.72f, 1f));

            CalibrateUrpLitMat("Assets/Valley/Materials/Props/RoomProp_rope.mat", true, 0f, 0.14f, new Color(0.80f, 0.76f, 0.68f, 1f));

            var heroHomeMat = AssetDatabase.LoadAssetAtPath<Material>("Assets/Valley/Pcg/Rooms/MatOverrides/_hero_home.mat");
            if (heroHomeMat != null)
            {
                if (heroHomeMat.HasProperty("roughnessFactor")) heroHomeMat.SetFloat("roughnessFactor", 0.68f);
                if (heroHomeMat.HasProperty("metallicFactor")) heroHomeMat.SetFloat("metallicFactor", 0.15f);
                if (heroHomeMat.HasProperty("baseColorFactor")) heroHomeMat.SetColor("baseColorFactor", new Color(0.68f, 0.64f, 0.58f, 1f));
                EditorUtility.SetDirty(heroHomeMat);
            }

            string[] rockNames = { "rock_07", "rock_09", "rock_moss_set_01", "rock_moss_set_02", "stone_01" };
            foreach (var rn in rockNames)
            {
                var rm = AssetDatabase.LoadAssetAtPath<Material>($"Assets/Valley/Materials/Nature/{rn}.mat")
                      ?? AssetDatabase.LoadAssetAtPath<Material>($"Assets/Valley/Materials/自然/{rn}.mat");
                if (rm == null) continue;
                if (rm.HasProperty("_MossSmoothness")) rm.SetFloat("_MossSmoothness", 0.14f);
                EditorUtility.SetDirty(rm);
            }
            var dkStone = AssetDatabase.LoadAssetAtPath<Material>("Assets/Valley/Pcg/Rooms/MatOverrides/stone_01_prop_dk.mat");
            if (dkStone != null)
            {
                if (dkStone.HasProperty("_MossSmoothness")) dkStone.SetFloat("_MossSmoothness", 0.14f);
                EditorUtility.SetDirty(dkStone);
            }

            foreach (var p in new[] { "Assets/Valley/Pcg/Rooms/Room01_GrassCardsMat.mat", "Assets/Valley/Pcg/Rooms/Room01_FlowerCardsMat.mat" })
            {
                var gm = AssetDatabase.LoadAssetAtPath<Material>(p);
                if (gm == null) continue;
                if (gm.HasProperty("_Translucency")) gm.SetFloat("_Translucency", 0.68f);
                if (gm.HasProperty("_TipSpec")) gm.SetFloat("_TipSpec", 0.28f);
                EditorUtility.SetDirty(gm);
            }

            var skyMat = AssetDatabase.LoadAssetAtPath<Material>("Assets/Resources/Sky/EchoForestSky.mat");
            if (skyMat != null)
            {
                if (skyMat.HasProperty("_DayZenith")) skyMat.SetColor("_DayZenith", new Color(0.18f, 0.46f, 0.76f, 1f));
                if (skyMat.HasProperty("_DayHorizon")) skyMat.SetColor("_DayHorizon", new Color(0.72f, 0.82f, 0.72f, 1f));
                if (skyMat.HasProperty("_SunColor")) skyMat.SetColor("_SunColor", new Color(1.0f, 0.90f, 0.66f, 1f));
                EditorUtility.SetDirty(skyMat);
            }

            AssetDatabase.SaveAssets();
            DynamicGI.UpdateEnvironment();

            var probeGo = GameObject.Find("[Room01_ReflectionProbe]") ?? new GameObject("[Room01_ReflectionProbe]");
            probeGo.transform.position = new Vector3(-1f, 3.2f, -1f);
            var probe = probeGo.GetComponent<ReflectionProbe>();
            if (!probe) probe = probeGo.AddComponent<ReflectionProbe>();
            probe.mode = ReflectionProbeMode.Baked;
            probe.boxProjection = true;
            probe.size = new Vector3(64f, 24f, 64f);
            probe.resolution = 256;
            probe.hdr = true;
            probe.intensity = 1.15f;
            probe.clearFlags = ReflectionProbeClearFlags.Skybox;
            probe.nearClipPlane = 0.3f;
            probe.farClipPlane = 200f;

            EnsureFolder(LabFolder);
            string probeExrPath = LabFolder + "/Room01_ReflectionProbe.exr";
            bool bakedOk = Lightmapping.BakeReflectionProbe(probe, probeExrPath);
            Texture bakedCube = AssetDatabase.LoadAssetAtPath<Texture>(probeExrPath);
            if (bakedOk && bakedCube != null)
            {
                probe.mode = ReflectionProbeMode.Custom;
                probe.customBakedTexture = bakedCube;
            }
            else
            {
                probe.mode = ReflectionProbeMode.Realtime;
                probe.refreshMode = ReflectionProbeRefreshMode.ViaScripting;
                probe.RenderProbe();
            }
            EditorUtility.SetDirty(probeGo);
            EditorSceneManager.SaveScene(activeScene);

            Camera mainCam = Camera.main;
            var camData = mainCam.GetUniversalAdditionalCameraData();
            int origCamRendererIdx = GetCameraRendererIndex(camData);
            var origEnv = RenderSettingsSnapshot.Capture();
            bool prevPost = camData.renderPostProcessing;
            var prevTarget = mainCam.targetTexture;
            var prevActive = RenderTexture.active;

            RefreshOptionalRoomHelpers();

            string outputDir = Path.GetFullPath(Path.Combine(Application.dataPath, OutputDirRelative));
            Directory.CreateDirectory(outputDir);
            GameObject transientVolGo = null;

            try
            {
                VolumeProfile cleanProfile = AssetDatabase.LoadAssetAtPath<VolumeProfile>(LabCleanProfilePath);
                transientVolGo = new GameObject(TransientVolumeName) { hideFlags = HideFlags.DontSave };
                var vol = transientVolGo.AddComponent<Volume>();
                vol.isGlobal = true; vol.priority = 55f; vol.weight = 1f; vol.sharedProfile = cleanProfile;

                camData.SetRenderer(labRendererIndex);
                float scale = 0.50f / 0.22f;
                RenderSettings.ambientMode = AmbientMode.Trilight;
                RenderSettings.ambientIntensity = 0.50f;
                RenderSettings.ambientSkyColor = new Color(0.11f * scale, 0.14f * scale, 0.16f * scale, 1f);
                RenderSettings.ambientEquatorColor = new Color(0.10f * scale, 0.12f * scale, 0.10f * scale, 1f);
                RenderSettings.ambientGroundColor = new Color(0.06f * scale, 0.06f * scale, 0.05f * scale, 1f);
                RenderSettings.fog = true; RenderSettings.fogMode = FogMode.ExponentialSquared;
                RenderSettings.fogColor = new Color(0.05f, 0.06f, 0.05f, 1f); RenderSettings.fogDensity = 0.0042f;
                DynamicGI.UpdateEnvironment();

                var rt = new RenderTexture(1920, 1080, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
                var tex = new Texture2D(1920, 1080, TextureFormat.RGB24, false);
                double[] roundMs = new double[3];
                int drawCalls = 0, batches = 0, tris = 0, setPass = 0;

                try
                {
                    camData.renderPostProcessing = true;
                    mainCam.targetTexture = rt;
                    for (int i = 0; i < 20; i++) mainCam.Render();
                    for (int r = 0; r < 3; r++)
                    {
                        var sw = Stopwatch.StartNew();
                        for (int f = 0; f < 300; f++) mainCam.Render();
                        sw.Stop();
                        roundMs[r] = Math.Round(sw.Elapsed.TotalMilliseconds / 300.0, 4);
                    }
                    drawCalls = UnityStats.drawCalls; batches = UnityStats.batches;
                    tris = UnityStats.triangles; setPass = UnityStats.setPassCalls;

                    RenderTexture.active = rt;
                    tex.ReadPixels(new Rect(0, 0, 1920, 1080), 0, 0);
                    tex.Apply();
                    File.WriteAllBytes(Path.Combine(outputDir, "r01_urp_pbr_after.png"), tex.EncodeToPNG());
                }
                finally
                {
                    UnityEngine.Object.DestroyImmediate(rt); UnityEngine.Object.DestroyImmediate(tex);
                }

                var hdrRt = new RenderTexture(640, 360, 24, RenderTextureFormat.DefaultHDR);
                var hdrTex = new Texture2D(640, 360, TextureFormat.RGBAFloat, false, true);
                float hdrMax = 0f, hdrP90 = 0f, hdrP99 = 0f, pct088 = 0f, pct100 = 0f, pct150 = 0f;
                try
                {
                    camData.renderPostProcessing = false;
                    mainCam.targetTexture = hdrRt;
                    mainCam.Render();
                    RenderTexture.active = hdrRt;
                    hdrTex.ReadPixels(new Rect(0, 0, 640, 360), 0, 0);
                    hdrTex.Apply();
                    var px = hdrTex.GetPixels();
                    var lumas = new float[px.Length];
                    int c088 = 0, c100 = 0, c150 = 0;
                    for (int i = 0; i < px.Length; i++)
                    {
                        float l = 0.2126f * px[i].r + 0.7152f * px[i].g + 0.0722f * px[i].b;
                        lumas[i] = l;
                        if (l > hdrMax) hdrMax = l;
                        if (l >= 0.88f) c088++;
                        if (l >= 1.00f) c100++;
                        if (l >= 1.50f) c150++;
                    }
                    Array.Sort(lumas);
                    hdrP90 = lumas[(int)(lumas.Length * 0.90f)];
                    hdrP99 = lumas[(int)(lumas.Length * 0.99f)];
                    pct088 = 100f * c088 / px.Length; pct100 = 100f * c100 / px.Length; pct150 = 100f * c150 / px.Length;
                }
                finally
                {
                    UnityEngine.Object.DestroyImmediate(hdrRt); UnityEngine.Object.DestroyImmediate(hdrTex);
                }

                var afterReport = new UrpPbrAfterReport
                {
                    label = "after", reflectionProbeBaked = bakedOk && bakedCube != null,
                    reflectionProbeMode = probe.mode.ToString(),
                    reflectionProbeTexture = bakedCube != null ? AssetDatabase.GetAssetPath(bakedCube) : "realtime",
                    hdrMaxLuma = (float)Math.Round(hdrMax, 4), hdrP90Luma = (float)Math.Round(hdrP90, 4),
                    hdrP99Luma = (float)Math.Round(hdrP99, 4), pctAbove088 = (float)Math.Round(pct088, 3),
                    pctAbove100 = (float)Math.Round(pct100, 3), pctAbove150 = (float)Math.Round(pct150, 3),
                    roundMs = roundMs, meanMs = Math.Round(roundMs.Average(), 4),
                    drawCalls = drawCalls, batches = batches, triangles = tris, setPassCalls = setPass
                };

                string reportPath = Path.Combine(outputDir, "urp_pbr_after.json");
                File.WriteAllText(reportPath, JsonUtility.ToJson(afterReport, true));
                Debug.Log($"[LightingLab] URP PBR upgrade + AFTER capture complete. Report saved to {reportPath}");
            }
            finally
            {
                if (transientVolGo != null) UnityEngine.Object.DestroyImmediate(transientVolGo);
                camData.renderPostProcessing = prevPost;
                mainCam.targetTexture = prevTarget; RenderTexture.active = prevActive;
                SetCameraRendererIndex(camData, origCamRendererIdx);
                origEnv.Apply(); DynamicGI.UpdateEnvironment();
            }
        }

        private static void CalibrateUrpLitMat(string assetPath, bool enableSpecRefl, float metallic, float smoothness, Color baseColor)
        {
            var m = AssetDatabase.LoadAssetAtPath<Material>(assetPath);
            if (m == null) return;
            if (enableSpecRefl)
            {
                if (m.HasProperty("_SpecularHighlights")) m.SetFloat("_SpecularHighlights", 1f);
                if (m.HasProperty("_EnvironmentReflections")) m.SetFloat("_EnvironmentReflections", 1f);
                m.DisableKeyword("_SPECULARHIGHLIGHTS_OFF");
                m.DisableKeyword("_ENVIRONMENTREFLECTIONS_OFF");
            }
            if (m.HasProperty("_Metallic")) m.SetFloat("_Metallic", metallic);
            if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", smoothness);
            if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", baseColor);
            EditorUtility.SetDirty(m);
        }
    }
}
