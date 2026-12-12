using System.Collections.Generic;
using UnityEngine;

namespace EchoDemo
{
    /// <summary>Makes the river answer what stands in it. Whatever pierces the water surface becomes a ripple source for Echo/River (the twelve nearest the player each moment);
    /// the moored boat, which the map left under the surface, floats and rocks; the water wheel throws spray where its paddles come up.</summary>
    public class EchoWaterLife : MonoBehaviour
    {
        const float WaterY = -0.55f;
        public static void Boot()
        {
            if (FindFirstObjectByType<EchoWaterLife>()) return;
            if (System.Array.IndexOf(System.Environment.GetCommandLineArgs(), "-nowaterlife") >= 0) return;
            new GameObject("EchoWaterLife").AddComponent<EchoWaterLife>();
        }

        static readonly int RipplesId = Shader.PropertyToID("_EchoRipples"), CountId = Shader.PropertyToID("_EchoRippleCount");
        readonly List<Vector4> sources = new();
        readonly Vector4[] near = new Vector4[12];
        Transform boat; Vector3 boatRest; Quaternion boatRestRot; Transform player;
        float next;

        System.Collections.IEnumerator Start()
        {
            Shader.SetGlobalFloat(CountId, 0);
            Shader.SetGlobalVectorArray(RipplesId, near);
            yield return new WaitForSeconds(12f);   // the dressing and clones are in place by now
            foreach (var r in FindObjectsByType<MeshRenderer>(FindObjectsSortMode.None))
            {
                if (!r || r.name.Contains("(Clone)") && !r.enabled) continue;
                if (r.name.StartsWith("21_小木船")) { boat = r.transform; continue; }
                if (r.name.StartsWith("22_水车"))
                {
                    var c = r.bounds.center; float reach = Mathf.Min(r.bounds.size.y, r.bounds.size.z) * 0.31f;
                    sources.Add(new Vector4(c.x, c.z - reach, 0.4f, 1.2f)); sources.Add(new Vector4(c.x, c.z + reach, 0.4f, 1.2f));
                    EchoDroplets.Make(r.transform, new Vector3(c.x, WaterY + 0.06f, c.z - reach), new Vector3(0.7f, 0.05f, 1.0f), 34f, 1.5f, 0.6f);
                    EchoDroplets.Make(r.transform, new Vector3(c.x, WaterY + 0.06f, c.z + reach), new Vector3(0.7f, 0.05f, 1.0f), 34f, 1.5f, 0.6f);
                    continue;
                }
                var b = r.bounds;
                if (b.min.y > WaterY - 0.03f || b.max.y < WaterY + 0.03f || b.size.x > 7f || b.size.z > 7f) continue;
                if (!EchoTerrain.Active || EchoTerrain.Ground(b.center.x, b.center.z) > WaterY - 0.08f) continue;
                var sh = r.sharedMaterial ? r.sharedMaterial.shader.name : "";
                if (sh == "Echo/River" || sh == "Echo/Foliage") continue;
                sources.Add(new Vector4(b.center.x, b.center.z, Mathf.Clamp(Mathf.Min(b.size.x, b.size.z) * 0.32f, 0.12f, 1.2f), r.name.StartsWith("23") ? 0.65f : 1f));
            }
            if (boat)
            {
                var r = boat.GetComponent<Renderer>();
                // Respect user Scene-edited boat Y/rotation in baked Valley.unity; only auto-sink on legacy unbaked scenes.
                if (!EchoValleySceneManifest.IsAnyLoadedValleyBaked() && r)
                    boat.position += Vector3.up * (WaterY - 0.32f - r.bounds.min.y);
                boatRest = boat.position;
                boatRestRot = boat.rotation;
                sources.Add(new Vector4(boatRest.x, boatRest.z, 1.2f, 0.8f));
            }
            Debug.Log($"[WaterLife] {sources.Count} ripple sources");
        }

        void Update()
        {
            if (boat)
            {
                float t = Time.time;
                boat.position = boatRest + Vector3.up * Mathf.Sin(t * 0.8f) * 0.035f;
                boat.rotation = boatRestRot * Quaternion.Euler(Mathf.Sin(t * 0.55f) * 1.3f, 0f, Mathf.Sin(t * 0.8f + 1f) * 1.6f);
            }
            if (Time.time < next || sources.Count == 0) return;
            next = Time.time + 0.2f;
            if (!player) { var p = FindFirstObjectByType<EchoPlayer>(); if (!p) return; player = p.transform; }
            var at = new Vector2(player.position.x, player.position.z);
            sources.Sort((a, b) => (new Vector2(a.x, a.y) - at).sqrMagnitude.CompareTo((new Vector2(b.x, b.y) - at).sqrMagnitude));
            int n = Mathf.Min(near.Length, sources.Count);
            for (int i = 0; i < n; i++) near[i] = sources[i];
            Shader.SetGlobalVectorArray(RipplesId, near); Shader.SetGlobalFloat(CountId, n);
        }
    }

    /// <summary>A small burst of falling droplets, for spray at the wheel and where the fountain lands. Small and pale, so they read as water, not as sparks; dimmed with the sun.</summary>
    public static class EchoDroplets
    {
        public static ParticleSystem Make(Transform parent, Vector3 world, Vector3 box, float rate, float speed, float life, float circleRadius = 0f)
        {
            var shader = Shader.Find("Sprites/Default"); if (!shader) return null;
            var go = new GameObject("Droplets"); go.transform.SetParent(parent, true); go.transform.position = world; go.transform.rotation = Quaternion.identity;
            var ps = go.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var m = ps.main; m.loop = true; m.startLifetime = new ParticleSystem.MinMaxCurve(life * 0.6f, life); m.startSpeed = new ParticleSystem.MinMaxCurve(speed * 0.5f, speed);
            m.startSize = new ParticleSystem.MinMaxCurve(0.03f, 0.075f); m.startColor = new Color(0.86f, 0.94f, 0.97f, 0.75f); m.gravityModifier = 0.55f;
            m.simulationSpace = ParticleSystemSimulationSpace.World; m.maxParticles = Mathf.CeilToInt(rate * life * 1.3f); m.playOnAwake = true;
            var e = ps.emission; e.rateOverTime = rate;
            var s = ps.shape; s.enabled = true;
            if (circleRadius > 0) { s.shapeType = ParticleSystemShapeType.Circle; s.radius = circleRadius; s.radiusThickness = 0.08f; s.rotation = new Vector3(-90, 0, 0); }
            else { s.shapeType = ParticleSystemShapeType.Box; s.scale = box; }
            var ve = ps.velocityOverLifetime; ve.enabled = false;
            var cl = ps.colorOverLifetime; cl.enabled = true;
            var g = new Gradient(); g.SetKeys(new[] { new GradientColorKey(Color.white, 0), new GradientColorKey(Color.white, 1) }, new[] { new GradientAlphaKey(1, 0), new GradientAlphaKey(0.8f, 0.6f), new GradientAlphaKey(0, 1) }); cl.color = g;
            var r = go.GetComponent<ParticleSystemRenderer>(); r.material = new Material(shader); r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off; r.receiveShadows = false;
            r.renderMode = ParticleSystemRenderMode.Billboard; r.sortingFudge = 0;
            ps.Play();
            return ps;
        }
    }
}
