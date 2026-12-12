using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
#if UNITY_EDITOR
using UnityEditor.SceneManagement;
using UnityEngine.SceneManagement;
#endif

namespace EchoDemo
{
    public sealed partial class EchoDayNightController
    {
        // Only custom, prefiltered HDR captures. Sky and realtime probes keep their native paths.
        sealed class Capture
        {
            public ReflectionProbe probe;
            public Cubemap source;
            public RenderTexture scaled;
            public float gain = -1f;
            public uint revision;

            public void Restore()
            {
                if (probe && scaled && probe.customBakedTexture == scaled)
                    probe.customBakedTexture = source;
            }
        }

        readonly List<Capture> captures = new List<Capture>();
        ComputeShader scaleReflection;
        int scaleKernel;
        bool savingScene;

        void EnableReflections()
        {
#if UNITY_EDITOR
            EditorSceneManager.sceneSaving += BeforeSceneSave;
            EditorSceneManager.sceneSaved += AfterSceneSave;
#endif
            RefreshReflectionProbes();
        }

        public void RefreshReflectionProbes()
        {
            ReleaseCaptures();
            if (!SystemInfo.supportsComputeShaders || !SystemInfo.supports2DArrayTextures ||
                !SystemInfo.SupportsRenderTextureFormat(RenderTextureFormat.ARGBHalf) ||
                !SystemInfo.SupportsRandomWriteOnRenderTextureFormat(RenderTextureFormat.ARGBHalf) ||
                (SystemInfo.copyTextureSupport & CopyTextureSupport.DifferentTypes) == 0) return;

            foreach (var probe in FindObjectsByType<ReflectionProbe>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                if (probe.gameObject.scene != gameObject.scene || probe.mode != ReflectionProbeMode.Custom) continue;
                captures.Add(new Capture { probe = probe });
            }
            if (captures.Count == 0) return;
            scaleReflection = Resources.Load<ComputeShader>("EchoScaleReflection");
            if (!scaleReflection) { Debug.LogError("Missing EchoScaleReflection compute shader.", this); return; }
            scaleKernel = scaleReflection.FindKernel("ScaleReflection");
        }

        void DisableReflections()
        {
#if UNITY_EDITOR
            EditorSceneManager.sceneSaving -= BeforeSceneSave;
            EditorSceneManager.sceneSaved -= AfterSceneSave;
#endif
            savingScene = false;
            ReleaseCaptures();
        }

        void ReleaseCaptures()
        {
            foreach (var capture in captures)
            {
                capture.Restore();
                if (!capture.scaled) continue;
                if (Application.isPlaying) Destroy(capture.scaled);
                else DestroyImmediate(capture.scaled);
            }
            captures.Clear();
        }

#if UNITY_EDITOR
        void BeforeSceneSave(Scene scene, string path)
        {
            if (scene != gameObject.scene) return;
            savingScene = true;
            foreach (var capture in captures) capture.Restore();
        }

        void AfterSceneSave(Scene scene)
        {
            if (scene != gameObject.scene) return;
            savingScene = false;
            if (profile) ApplyReflections(profile.Evaluate(timeOfDay).reflectionIntensity);
        }
#endif

        void ApplyReflections(float gain)
        {
            if (savingScene || !scaleReflection || !isActiveAndEnabled) return;
            foreach (var capture in captures)
            {
                var probe = capture.probe;
                if (!probe || probe.mode != ReflectionProbeMode.Custom || Mathf.Approximately(gain, 1f))
                {
                    capture.Restore();
                    continue;
                }
                if (probe.customBakedTexture != capture.scaled || !capture.scaled)
                {
                    var source = probe.customBakedTexture as Cubemap;
                    if (!source) continue;
                    if (capture.source != source)
                    {
                        capture.source = source;
                        capture.gain = -1f;
                    }
                }
                if (!capture.source) continue;
                if (!capture.scaled || !capture.scaled.IsCreated() ||
                    capture.source.updateCount != capture.revision || Mathf.Abs(capture.gain - gain) >= 0.0005f)
                    ScaleCapture(capture, gain);
                if (capture.scaled && capture.scaled.IsCreated() && probe.customBakedTexture != capture.scaled)
                    probe.customBakedTexture = capture.scaled;
            }
        }

        void ScaleCapture(Capture capture, float gain)
        {
            int size = capture.source.width;
            if (!capture.scaled || capture.scaled.width != size)
            {
                if (capture.scaled)
                {
                    if (Application.isPlaying) Destroy(capture.scaled);
                    else DestroyImmediate(capture.scaled);
                }
                capture.scaled = new RenderTexture(size, size, 0, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear)
                {
                    name = capture.source.name + " (DayNight)",
                    hideFlags = HideFlags.HideAndDontSave,
                    dimension = TextureDimension.Cube,
                    useMipMap = true,
                    autoGenerateMips = false,
                    filterMode = FilterMode.Trilinear,
                    wrapMode = TextureWrapMode.Clamp
                };
            }
            if (!capture.scaled.IsCreated() && !capture.scaled.Create()) return;

            // Unity validates UAV dimensions. Write six array slices, then copy all mips on GPU.
            var desc = capture.scaled.descriptor;
            desc.dimension = TextureDimension.Tex2DArray;
            desc.volumeDepth = 6;
            desc.enableRandomWrite = true;
            var scratch = RenderTexture.GetTemporary(desc);
            try
            {
                scaleReflection.SetFloat("_Gain", gain);
                scaleReflection.SetTexture(scaleKernel, "_Source", capture.source);
                for (int mip = 0; mip < capture.scaled.mipmapCount; ++mip)
                {
                    int width = Mathf.Max(1, size >> mip);
                    int groups = (width + 7) / 8;
                    scaleReflection.SetInt("_Size", width);
                    scaleReflection.SetInt("_Mip", mip);
                    scaleReflection.SetTexture(scaleKernel, "_Output", scratch, mip);
                    scaleReflection.Dispatch(scaleKernel, groups, groups, 6);
                }
                for (int face = 0; face < 6; ++face)
                    Graphics.CopyTexture(scratch, face, capture.scaled, face);
                capture.scaled.IncrementUpdateCount();
                capture.gain = gain;
                capture.revision = capture.source.updateCount;
            }
            finally { RenderTexture.ReleaseTemporary(scratch); }
        }
    }
}
