using UnityEngine;

namespace EchoDemo
{
    /// <summary>Sunlit dust motes drifting around the player (handbook §571). They are small, bright, depth-writing 3D specks in the
    /// world, so the Bokeh depth of field (EchoDof) turns the ones out of focus into soft discs by itself, with the right size for
    /// their distance. Nothing is drawn over the screen. `-nomotes` turns them off.</summary>
    public sealed class EchoMotes : MonoBehaviour
    {
        public static float Boost;   // 1 on the title screen (a dense shower), 0 in play (a few specks)
        Transform player; ParticleSystem ps;

        public static void Boot()
        {
            if (FindFirstObjectByType<EchoMotes>()) return;
            if (UnityEngine.SceneManagement.SceneManager.GetActiveScene().name == "FxLab") return; if (System.Array.IndexOf(System.Environment.GetCommandLineArgs(), "-nomotes") >= 0) return;
            var go = new GameObject("EchoMotes"); DontDestroyOnLoad(go); go.AddComponent<EchoMotes>();
        }

        void Start()
        {
            var prim = GameObject.CreatePrimitive(PrimitiveType.Sphere); var mesh = prim.GetComponent<MeshFilter>().sharedMesh; Destroy(prim);
            var mat = new Material(Shader.Find("Universal Render Pipeline/Unlit")) { name = "EchoMote" };
            mat.SetColor("_BaseColor", new Color(4f, 3.5f, 2.6f, 1f));   // above 1: a real highlight, it keeps its brightness when spread into a disc
            ps = gameObject.AddComponent<ParticleSystem>();
            var r = ps.GetComponent<ParticleSystemRenderer>(); r.renderMode = ParticleSystemRenderMode.Mesh; r.mesh = mesh; r.sharedMaterial = mat;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off; r.receiveShadows = false;
            var m = ps.main; m.loop = true; m.playOnAwake = false; m.simulationSpace = ParticleSystemSimulationSpace.World; m.startLifetime = new ParticleSystem.MinMaxCurve(3f, 5f);
            m.startSize = new ParticleSystem.MinMaxCurve(.006f, .014f); m.startSpeed = 0f; m.maxParticles = 120; m.gravityModifier = 0f;
            var e = ps.emission; e.rateOverTime = 20f;
            var sh = ps.shape; sh.shapeType = ParticleSystemShapeType.Box; sh.scale = new Vector3(14f, 7f, .25f);   // a thin sheet facing the lens, laid on the focal plane each frame
            var v = ps.velocityOverLifetime; v.enabled = true; v.space = ParticleSystemSimulationSpace.Local;   // the sheet's own axes: drift only across the picture, never towards or away from the lens
            v.x = new ParticleSystem.MinMaxCurve(-.15f, .15f); v.y = new ParticleSystem.MinMaxCurve(.03f, .2f); v.z = new ParticleSystem.MinMaxCurve(0f, 0f);
            var n = ps.noise; n.enabled = true; n.separateAxes = true; n.strengthX = .25f; n.strengthY = .25f; n.strengthZ = 0f; n.frequency = .25f;
            var s = ps.sizeOverLifetime; s.enabled = true;
            var c = new AnimationCurve(new Keyframe(0, 0), new Keyframe(.2f, 1), new Keyframe(.8f, 1), new Keyframe(1, 0)); s.size = new ParticleSystem.MinMaxCurve(1f, c);
            ps.Play();
        }

        void LateUpdate()
        {
            if (!ps) return;
            if (!player) { var p = FindFirstObjectByType<EchoPlayer>(); if (p) player = p.transform; else return; }
            var cam = Camera.main; if (!cam) return;
            // the sheet stands square to the lens exactly on the depth-of-field focal plane (the same distance EchoDof focuses at), so every
            // speck is in focus and stays a real tiny point; off the plane the bokeh would blow each one up into a big disc
            var ct = cam.transform; var fp = (EchoDof.Focus ? EchoDof.Focus.position : player.position) + Vector3.up * .8f;
            float fd = Mathf.Max(.5f, Vector3.Dot(fp - ct.position, ct.forward));
            transform.rotation = ct.rotation; transform.position = ct.position + ct.forward * fd;
            var m = ps.main; m.startColor = Color.Lerp(new Color(.15f, .15f, .15f, 1f), new Color(.3f, .3f, .3f, 1f), Boost);   // the size stays the 6-14 mm of Start: never touch startSizeMultiplier, it rescales the whole curve (1 = a one metre ball)
            var e = ps.emission; e.rateOverTime = Boost > .5f ? 0f : 9f;   // subtle focal-plane dust motes in daylight stage light
            if (wasHigh && Boost < .5f) Dissolve();   // login: the title shower must clear fast, not hang for 7-12 s
            wasHigh = Boost >= .5f;
        }

        bool wasHigh; ParticleSystem.Particle[] buf;
        void Dissolve()
        {
            if (buf == null) buf = new ParticleSystem.Particle[ps.main.maxParticles];
            int n = ps.GetParticles(buf);
            for (int i = 0; i < n; i++) buf[i].remainingLifetime = Mathf.Min(buf[i].remainingLifetime, Random.Range(.3f, 1.2f));
            ps.SetParticles(buf, n);
        }
    }
}
