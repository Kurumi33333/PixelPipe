using UnityEngine;

namespace EchoDemo
{
    /// <summary>Little dust puffs kicked up at the player's feet while running. Uses the soft mote material, tinted earth-brown.</summary>
    public class EchoDust : MonoBehaviour
    {
        public Material mat; ParticleSystem ps; EchoPlayer pl;

        void Start()
        {
            pl = GetComponent<EchoPlayer>();
            var o = new GameObject("dust"); o.transform.SetParent(transform, false); o.transform.localPosition = new Vector3(0, 0.08f, 0);
            ps = o.AddComponent<ParticleSystem>(); ps.Stop();
            var m = ps.main; m.loop = true; m.startLifetime = new ParticleSystem.MinMaxCurve(0.35f, 0.65f); m.startSpeed = 0.5f; m.startSize = new ParticleSystem.MinMaxCurve(0.45f, 0.75f);
            m.startColor = new Color(0.7f, 0.55f, 0.38f, 0.85f); m.simulationSpace = ParticleSystemSimulationSpace.World; m.gravityModifier = -0.15f; m.maxParticles = 60;
            var em = ps.emission; em.rateOverTime = 22;
            var sh = ps.shape; sh.shapeType = ParticleSystemShapeType.Circle; sh.radius = 0.18f; sh.rotation = new Vector3(-90, 0, 0);
            var sz = ps.sizeOverLifetime; sz.enabled = true; sz.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(new Keyframe(0, 0.5f), new Keyframe(1, 1.6f)));
            var col = ps.colorOverLifetime; col.enabled = true;
            var g = new Gradient(); g.SetKeys(new[] { new GradientColorKey(Color.white, 0), new GradientColorKey(Color.white, 1) }, new[] { new GradientAlphaKey(0, 0), new GradientAlphaKey(1, 0.15f), new GradientAlphaKey(0, 1) });
            col.color = g;
            var r = o.GetComponent<ParticleSystemRenderer>(); r.sharedMaterial = mat; r.renderMode = ParticleSystemRenderMode.Billboard;
        }

        void Update()
        {
            if (!pl || !ps) return;
            bool on = pl.Running;
            if (on && !ps.isPlaying) ps.Play(); else if (!on && ps.isPlaying) ps.Stop(false, ParticleSystemStopBehavior.StopEmitting);
        }
    }
}
