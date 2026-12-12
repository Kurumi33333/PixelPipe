using System.Collections.Generic;
using UnityEngine;

namespace EchoDemo
{
    /// <summary>§426: a real (if small) water simulation under the river shader. A 512 x 512 height field covers 48 m and wraps around the
    /// world (uv = frac(world / 48)), so it follows the player without ever being re-centred. Each 1/30 s the 2D wave equation advances one step
    /// on the GPU (ping-pong render textures). Waves are started by characters wading through the river and by the occasional drop (fish,
    /// insects); they spread and die out in about two seconds. The river shader reads the height and its slope (`_EchoWaterTex`) and bends
    /// the surface normal and the foam with it. `-nowatersim` switches it off.</summary>
    public static class EchoWaterSim
    {
        public static void Boot()
        {
            if (GameObject.Find("WaterSim")) return;
            if (System.Array.IndexOf(System.Environment.GetCommandLineArgs(), "-nowatersim") >= 0) return;
            if (System.Array.IndexOf(System.Environment.GetCommandLineArgs(), "-nolook2") >= 0) return;
            new GameObject("WaterSim").AddComponent<Runner>();
        }

        class Runner : MonoBehaviour
        {
            const int N = 512; const float Size = 48f, Step = 1f / 30f;
            RenderTexture a, b; Material sim; float acc, dropT, scanT;
            readonly List<Vector3> pts = new();
            readonly List<Vector4> imp = new();
            readonly Dictionary<Transform, Vector3> last = new();
            readonly Vector4[] arr = new Vector4[8];
            EchoPlayer player;

            void Start() { DontDestroyOnLoad(gameObject); }

            void Scan()
            {
                pts.Clear();
                foreach (var mf in FindObjectsByType<MeshFilter>(FindObjectsSortMode.None))
                {
                    var r = mf.GetComponent<MeshRenderer>();
                    if (!r || !r.sharedMaterial || !r.sharedMaterial.shader || r.sharedMaterial.shader.name != "Echo/River" || !mf.sharedMesh) continue;
                    var vs = mf.sharedMesh.vertices; var m = mf.transform.localToWorldMatrix;
                    for (int i = 0; i < vs.Length; i++) pts.Add(m.MultiplyPoint3x4(vs[i]));
                }
            }

            bool Init()
            {
                var sh = Resources.Load<Shader>("Shaders/EchoWaterSim");
                if (!sh || !sh.isSupported) return false;
                sim = new Material(sh);
                a = Make(); b = Make();
                Shader.SetGlobalTexture("_EchoWaterTex", a); Shader.SetGlobalFloat("_EchoWaterSize", Size); Shader.SetGlobalFloat("_EchoWaterOn", 1f);
                Debug.Log($"[WaterSim] {N}x{N} over {Size} m, river points {pts.Count}");
                return true;
            }

            static RenderTexture Make()
            {
                var t = new RenderTexture(N, N, 0, RenderTextureFormat.RGFloat) { wrapMode = TextureWrapMode.Repeat, filterMode = FilterMode.Bilinear, useMipMap = false };
                t.Create();
                var prev = RenderTexture.active; RenderTexture.active = t; GL.Clear(false, true, Color.clear); RenderTexture.active = prev;
                return t;
            }

            void Add(Vector3 w, float radiusM, float strength)
            {
                if (imp.Count >= 8) return;
                imp.Add(new Vector4(Mathf.Repeat(w.x / Size, 1f), Mathf.Repeat(w.z / Size, 1f), radiusM / Size, strength));
            }

            void Update()
            {
                if (!player) player = FindFirstObjectByType<EchoPlayer>();
                scanT -= Time.unscaledDeltaTime;
                if (pts.Count == 0 && scanT <= 0f) { scanT = 2f; Scan(); }
                if (pts.Count == 0 || !player) return;
                if (!a && !Init()) { enabled = false; return; }

                Vector3 pp = player.transform.position;
                foreach (var t in Walkers())
                {
                    if (!t) continue;
                    var p = t.position; last.TryGetValue(t, out var q); last[t] = p;
                    if ((p - pp).sqrMagnitude > 30f * 30f || (p - q).sqrMagnitude < 0.0004f) continue;
                    if (NearRiver(p, 1.2f)) Add(p, 0.8f, 0.05f * (Random.value > 0.35f ? 1f : -1f));
                }
                dropT -= Time.deltaTime;
                if (dropT <= 0f)
                {
                    dropT = Random.Range(0.25f, 0.7f);
                    for (int tries = 0; tries < 12; tries++)
                    {
                        var p = pts[Random.Range(0, pts.Count)];
                        if ((p - pp).sqrMagnitude < 18f * 18f)
                        {
                            Add(p + new Vector3(Random.Range(-0.5f, 0.5f), 0, Random.Range(-0.5f, 0.5f)), Random.Range(0.35f, 0.6f), -Random.Range(0.03f, 0.06f));
                            break;
                        }
                    }
                }
                acc += Time.deltaTime; int steps = 0;
                while (acc >= Step && steps < 2) { acc -= Step; steps++; StepOnce(); }
                acc = Mathf.Min(acc, Step);
                Shader.SetGlobalTexture("_EchoWaterTex", a);
            }

            IEnumerable<Transform> Walkers()
            {
                yield return player.transform;
                foreach (var n in FindObjectsByType<EchoNpc>(FindObjectsSortMode.None)) yield return n.transform;
            }

            bool NearRiver(Vector3 p, float r)
            {
                float r2 = r * r;
                for (int i = 0; i < pts.Count; i++)
                {
                    var d = pts[i] - p;
                    if (d.x * d.x + d.z * d.z < r2 && Mathf.Abs(d.y) < 1.5f) return true;
                }
                return false;
            }

            void StepOnce()
            {
                for (int i = 0; i < 8; i++) arr[i] = i < imp.Count ? imp[i] : Vector4.zero;
                sim.SetVectorArray("_Imp", arr); sim.SetFloat("_ImpN", imp.Count); sim.SetFloat("_Damp", 0.985f);
                imp.Clear();
                Graphics.Blit(a, b, sim); (a, b) = (b, a);
            }

            void OnDestroy()
            {
                if (a) { if (RenderTexture.active == a) RenderTexture.active = null; a.Release(); Destroy(a); a = null; }
                if (b) { if (RenderTexture.active == b) RenderTexture.active = null; b.Release(); Destroy(b); b = null; }
                if (sim) { Destroy(sim); sim = null; }
            }
        }
    }
}
