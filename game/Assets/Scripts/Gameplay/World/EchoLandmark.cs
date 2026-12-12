using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace EchoDemo
{
    /// <summary>OT2 Golden Diorama Camera + the same complete observatory tower for distant framing and arrival,
    /// plus a 3-layer horizon mountain ring. The baked tower is grounded on the actual Grand Valley terrain.</summary>
    public static class EchoLandmark
    {
        public static void Boot()
        {
            if (UnityEngine.SceneManagement.SceneManager.GetActiveScene().name == "FxLab") return;
            var a = System.Environment.GetCommandLineArgs();
            if (System.Array.IndexOf(a, "-oldcam") < 0 && !GameObject.Find("WideCam"))
            {
                var cfg = EchoRenderConfig.Resolve();
                var w = new GameObject("WideCam").AddComponent<PitchRunner>();
                w.fov = Arg(a, "-fov", cfg ? cfg.cameraFov : 22.0f);
                w.pitch = Arg(a, "-pitch", cfg ? cfg.cameraPitch : 22.0f);
                w.dist = Arg(a, "-dist", cfg ? cfg.cameraDistance : 29.5f);
                w.shift = Arg(a, "-shift", cfg ? cfg.cameraShiftZ : 2.8f);
            }
            if (EchoValleySceneManifest.IsAnyLoadedValleyBaked() || GameObject.Find("OT2_HorizonVista")) return;
            if (System.Array.IndexOf(a, "-nolandmark") >= 0) return;
            new GameObject("Landmark").AddComponent<Runner>();
        }

        public static void BuildVistaNow(Transform mountParent = null)
        {
            Runner.BuildHorizonVistaImmediate(mountParent);
        }

        public static void PlaceObservatoryNow(Terrain terrain = null)
        {
            Runner.PlaceObservatoryNow(terrain);
        }

        static float Arg(string[] a, string k, float def)
        {
            int i = System.Array.IndexOf(a, k);
            return i >= 0 && i + 1 < a.Length && float.TryParse(a[i + 1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var v) ? v : def;
        }

        /// <summary>Golden OT2 diorama follow camera: lower 21.2 deg pitch brings elevated terraces, Chapel spire, North Gatehouse,
        /// distant Citadel, and misty 3-layer mountain peaks into the upper frame while keeping crisp hero scale.</summary>
        class PitchRunner : MonoBehaviour
        {
            public float fov, pitch, dist, shift;
            EchoCamera ec;

            void LateUpdate()
            {
                if (EchoBattle.Active || EchoCamera.BattleShot || EchoCamera.RoomActive) return;
                var cam = Camera.main;
                if (!cam) return;
                if (!ec) { ec = cam.GetComponent<EchoCamera>(); if (!ec) return; }
                float r = pitch * Mathf.Deg2Rad;
                ec.offset = new Vector3(0f, dist * Mathf.Sin(r), -dist * Mathf.Cos(r) + shift);
                cam.fieldOfView = fov;
                cam.farClipPlane = Mathf.Max(cam.farClipPlane, 850f);
                cam.transform.rotation = Quaternion.Euler(pitch, cam.transform.eulerAngles.y, 0f);
            }
        }

        class Runner : MonoBehaviour
        {
            IEnumerator Start()
            {
                yield return new WaitForSeconds(1.8f); // after EchoTerraceScene 630m valley expansion
                BuildHorizonVistaImmediate(null);
                Destroy(gameObject);
            }

            public static void BuildHorizonVistaImmediate(Transform mountParent)
            {
                var t = Object.FindFirstObjectByType<Terrain>();
                if (!t) return;

                var vistaRoot = new GameObject("OT2_HorizonVista");
                vistaRoot.layer = 8;
                if (mountParent) vistaRoot.transform.SetParent(mountParent, false);

                PlaceObservatoryNow(t);
                BuildHorizonMountainRing(vistaRoot.transform);
            }

            /// <summary>The authored tower is both the distant landmark and the arrival building. Never clone a giant
            /// over a buried original: one tower keeps its silhouette, courtyard, collision and map marker in agreement.</summary>
            public static void PlaceObservatoryNow(Terrain t = null)
            {
                if (!t) t = Object.FindFirstObjectByType<Terrain>();
                if (!t) return;
                Transform src = null;
                foreach (var tr in Object.FindObjectsByType<Transform>(FindObjectsSortMode.None))
                    if (tr.name.Equals("obs_tower", System.StringComparison.OrdinalIgnoreCase)) { src = tr; break; }
                if (!src) return;

                const float x = -21f, z = 150.5f, scale = 1.15f;
                src.localScale = Vector3.one * scale;
                src.rotation = Quaternion.Euler(0f, 20f, 0f);
                float y = t.SampleHeight(new Vector3(x, 0f, z)) + t.transform.position.y;
                src.position = new Vector3(x, y - 0.18f, z);
                foreach (var mr in src.GetComponentsInChildren<Renderer>(true))
                {
                    mr.gameObject.layer = 8;
                    mr.shadowCastingMode = ShadowCastingMode.On;
                    mr.receiveShadows = true;
                }
                Debug.Log($"[LANDMARK] Observatory unified at ({x:F1}, {y:F1}, {z:F1}), scale={scale:F2}; no duplicate giant clone.");
            }

            static Material MakeMountainMat(string name, Color rockTint, float triScale, float mossMix)
            {
                var sh = Shader.Find("Echo/RockTriplanarLit");
                if (sh)
                {
                    var mat = new Material(sh) { name = name };
                    var cd = Resources.Load<Texture2D>("EchoGround/cliff_d");
                    var cn = Resources.Load<Texture2D>("EchoGround/cliff_n");
                    var bd = Resources.Load<Texture2D>("EchoGround/boulder_d");
                    var bn = Resources.Load<Texture2D>("EchoGround/boulder_n");
                    var md = Resources.Load<Texture2D>("EchoGround/moss_d");
                    var mn = Resources.Load<Texture2D>("EchoGround/moss_n");
                    // Snow peaks use isotropic fractured rock on every axis: the cliff photo's horizontal bedding
                    // otherwise repeats by world height and makes the whole mountain look stacked.
                    if (bd)
                    {
                        EchoGroundTiles.Smooth(bd);
                        mat.SetTexture("_CliffMap", bd);
                        mat.SetTexture("_TopMap", bd);
                    }
                    else if (cd)
                    {
                        EchoGroundTiles.Smooth(cd);
                        mat.SetTexture("_CliffMap", cd);
                    }
                    if (bn)
                    {
                        EchoGroundTiles.Smooth(bn);
                        mat.SetTexture("_CliffBump", bn);
                        mat.SetTexture("_TopBump", bn);
                    }
                    else if (cn)
                    {
                        EchoGroundTiles.Smooth(cn);
                        mat.SetTexture("_CliffBump", cn);
                    }
                    if (md) { EchoGroundTiles.Smooth(md); mat.SetTexture("_MossMap", md); }
                    if (mn) { EchoGroundTiles.Smooth(mn); mat.SetTexture("_MossBump", mn); }
                    mat.SetColor("_Color", rockTint);
                    mat.SetFloat("_Scale", triScale);
                    mat.SetFloat("_BumpStrength", 0.62f);
                    mat.SetFloat("_AntiTiling", 1f);
                    mat.SetFloat("_MossMix", mossMix);
                    return mat;
                }
                var urp = Shader.Find("Universal Render Pipeline/Lit");
                var fb = new Material(urp) { name = name };
                fb.SetColor("_BaseColor", rockTint);
                fb.SetFloat("_Smoothness", 0f);
                fb.SetFloat("_SpecularHighlights", 0f);
                fb.SetFloat("_EnvironmentReflections", 0f);
                return fb;
            }

            static void AddTri(List<Vector3> v, List<Vector3> n, List<int> tris, Vector3 a, Vector3 b, Vector3 c, Vector3 faceHint)
            {
                Vector3 nrm = Vector3.Cross(b - a, c - a);
                if (nrm.sqrMagnitude < 1e-6f) return;
                nrm.Normalize();
                if (Vector3.Dot(nrm, faceHint) < 0f)
                {
                    var tmp = b; b = c; c = tmp;
                    nrm = -nrm;
                }
                int idx = v.Count;
                v.Add(a); v.Add(b); v.Add(c);
                n.Add(nrm); n.Add(nrm); n.Add(nrm);
                tris.Add(idx); tris.Add(idx + 1); tris.Add(idx + 2);
            }

            static float RidgeProfile(float u, int layerIdx)
            {
                float x = u * 300f;
                float phase = layerIdx * 2.15f;
                float r1 = 1f - Mathf.Abs(Mathf.Sin(u * 4.4f + phase));
                float r2 = 1f - Mathf.Abs(Mathf.Sin(u * 9.3f - phase * 1.35f));
                float r3 = 1f - Mathf.Abs(Mathf.Sin(u * 17.5f + phase * 0.7f));
                float crag = r1 * r1 * 0.58f + r2 * 0.28f + r3 * 0.14f;
                // Subtle OT2 stratified cliff terrace quantization on flanks
                float stepped = Mathf.Lerp(crag, Mathf.Floor(crag * 5.5f) / 5.5f, 0.28f);
                float wingTaper = 1f - 0.35f * Mathf.SmoothStep(0.75f, 1.0f, Mathf.Abs(u));

                if (layerIdx == 0)
                {
                    // Near Ridge (Z ~ 408m): the observatory saddle stays in the silhouette, safely beyond the playable terrain.
                    float citadelSaddle = 1f - 0.48f * Mathf.Exp(-Mathf.Pow((x + 22f) / 26f, 2f));
                    return (18f + 44f * stepped) * wingTaper * citadelSaddle;
                }
                if (layerIdx == 1)
                {
                    // Mid Alpine Massif (Z ~ 448m): interlocked taller peaks behind Layer 1 saddles
                    return (26f + 60f * stepped) * wingTaper;
                }
                // Far Horizon Summits (Z ~ 488m): soaring misty alpine peaks catching EchoHaze aerial perspective
                return (36f + 78f * stepped) * wingTaper;
            }

            static void BuildHorizonMountainRing(Transform parent)
            {
                var specs = new (string name, float baseZ, float spanX, float wingCurveZ, float spurDepth, Color tint, float scale, float moss)[]
                {
                    // The playable terrain ends at Z=315. Keep the complete front slopes north of it:
                    // the old 198/238/278 bases put huge dark facets between the real snowy peaks.
                    ("OT2_HorizonRidge_Near", 408f, 275f, 56f, 22f, new Color(0.66f, 0.60f, 0.54f), 14f, 0.14f),
                    ("OT2_HorizonRidge_Mid",  448f, 305f, 64f, 28f, new Color(0.57f, 0.56f, 0.60f), 19f, 0.05f),
                    ("OT2_HorizonRidge_Far",  488f, 340f, 72f, 34f, new Color(0.49f, 0.53f, 0.63f), 25f, 0.00f),
                };

                const int segs = 68;
                const float yFoot = -8f;
                int totalVerts = 0;

                for (int li = 0; li < specs.Length; li++)
                {
                    var sp = specs[li];
                    var v = new List<Vector3>(segs * 16);
                    var n = new List<Vector3>(segs * 16);
                    var tris = new List<int>(segs * 18);

                    var crest = new Vector3[segs + 1];
                    var footFront = new Vector3[segs + 1];
                    var footBack = new Vector3[segs + 1];

                    for (int i = 0; i <= segs; i++)
                    {
                        float u = (i / (float)segs) * 2f - 1f; // -1 .. +1
                        float x = u * sp.spanX;
                        float z = sp.baseZ - sp.wingCurveZ * u * u + Mathf.Sin(u * 7.1f + li * 1.9f) * 6.5f;
                        float yPeak = RidgeProfile(u, li);
                        crest[i] = new Vector3(x, yPeak, z);
                        footFront[i] = new Vector3(x * 0.96f, yFoot, z - sp.spurDepth);
                        footBack[i] = new Vector3(x * 1.03f, yFoot, z + sp.spurDepth * 0.95f);
                    }

                    for (int i = 0; i < segs; i++)
                    {
                        Vector3 c0 = crest[i], c1 = crest[i + 1];
                        Vector3 f0 = footFront[i], f1 = footFront[i + 1];
                        Vector3 b0 = footBack[i], b1 = footBack[i + 1];

                        // Real terrain owns the entire central northern view. Do not emit even a flattened
                        // floor there: it is visible through the saddle as a rectangular card below the sky.
                        if (Mathf.Abs((c0.x + c1.x) * 0.5f) < 260f) continue;

                        // Chiseled protruding rock spur facet between c0, c1, f0, f1 so east/west mountain planes catch distinct sun & shadow
                        float spurJitter = 0.38f + 0.24f * Mathf.Sin(i * 2.37f + li * 3.1f);
                        Vector3 spurMid = Vector3.Lerp((c0 + c1) * 0.5f, (f0 + f1) * 0.5f, 0.48f)
                                        + new Vector3((spurJitter - 0.5f) * 5.5f, 3.5f * spurJitter, -sp.spurDepth * 0.34f);

                        Vector3 frontHint = new Vector3(0f, 0.45f, -1f).normalized;
                        AddTri(v, n, tris, c0, c1, spurMid, frontHint);
                        AddTri(v, n, tris, c0, spurMid, f0, (frontHint + Vector3.left * 0.35f).normalized);
                        AddTri(v, n, tris, spurMid, c1, f1, (frontHint + Vector3.right * 0.35f).normalized);
                        AddTri(v, n, tris, f0, spurMid, f1, frontHint);

                        // Back slope closing silhouette volume cleanly
                        Vector3 backHint = new Vector3(0f, 0.45f, 1f).normalized;
                        AddTri(v, n, tris, c1, c0, b0, backHint);
                        AddTri(v, n, tris, c1, b0, b1, backHint);
                    }

                    // No central fortress miniatures: the real valley and sky remain open.

                    var go = new GameObject(sp.name);
                    go.layer = 8;
                    go.transform.SetParent(parent, false);
                    var mesh = new Mesh { name = sp.name, indexFormat = IndexFormat.UInt32 };
                    mesh.SetVertices(v);
                    mesh.SetNormals(n);
                    mesh.SetTriangles(tris, 0);
                    mesh.RecalculateBounds();
                    go.AddComponent<MeshFilter>().sharedMesh = mesh;
                    var mr = go.AddComponent<MeshRenderer>();
                    mr.sharedMaterial = MakeMountainMat(sp.name + "_Mat", sp.tint, sp.scale, sp.moss);
                    mr.shadowCastingMode = ShadowCastingMode.Off;
                    mr.receiveShadows = false;
                    totalVerts += v.Count;
                }

                Debug.Log($"[LANDMARK] Built 3-layer OT2 lateral horizon wings ({totalVerts} verts across Z=408..488m; central valley open, all front slopes north of playable Z=315m)");
            }
        }
    }
}
