using System.Collections.Generic;
using UnityEngine;

namespace EchoDemo
{
    /// <summary>A campfire: flames, smoke and a flickering light. Water magic puts it out (quest flag fire_out); it catches again after a while.</summary>
    public class EchoFire : MonoBehaviour
    {
        public static readonly List<EchoFire> All = new(); public float relight = 25f;
        ParticleSystem flame, smoke; Light lamp; bool lit = true; float outAt; GameObject torch;

        void OnEnable() { All.Add(this); }
        void OnDisable() { All.Remove(this); }

        void Start()
        {
            flame = EchoFx.Emitter(transform, Vector3.up * 0.25f, new Color(1f, 0.55f, 0.18f, 1f), 26, 0.7f, 0.9f, 0.55f, -0.3f, 0.18f, 10);
            smoke = EchoFx.Emitter(transform, Vector3.up * 0.9f, new Color(0.4f, 0.4f, 0.42f, 0.5f), 5, 2.2f, 0.6f, 0.9f, -0.05f, 0.2f, 14);
            var l = new GameObject("fire-light"); l.transform.SetParent(transform, false); l.transform.localPosition = Vector3.up * 0.9f;
            lamp = l.AddComponent<Light>(); lamp.type = LightType.Point; lamp.color = new Color(1f, 0.62f, 0.28f); lamp.range = 7f; lamp.intensity = 2.2f; lamp.shadows = LightShadows.None;
            flame.Play(); smoke.Play();
            torch = new GameObject("TorchFx"); torch.transform.SetParent(transform, false); torch.transform.localPosition = Vector3.up * 0.7f;
            torch.AddComponent<SpriteRenderer>();
            var tfx = EchoPixelFx.Attach(torch, "torch", 3.6f, true, false, 0f, false, 71);
            if (tfx == null) Destroy(torch); else tfx.Occlude(0.8f);   // a building in front hides the flame (§569): the pixel sprite skips depth by default
        }

        void Update()
        {
            if (lit) { if (lamp) lamp.intensity = 2.0f + Mathf.PerlinNoise(Time.time * 6f, 0f) * 0.9f; }
            else if (Time.time > outAt + relight) Ignite();
        }

        public void Extinguish()
        {
            if (!lit) return; Debug.Log("[Magic] fire put out"); lit = false; outAt = Time.time; flame.Stop(false, ParticleSystemStopBehavior.StopEmitting); if (lamp) lamp.intensity = 0; if (torch) torch.SetActive(false);
            EchoFx.Burst(transform.position + Vector3.up * 0.4f, new Color(0.75f, 0.75f, 0.78f, 0.7f), 18, 1.2f, 1.0f, 1.6f, -0.15f, 1.0f);
            smoke.Stop(false, ParticleSystemStopBehavior.StopEmitting); EchoStory.Fire("fire_out");
        }

        /// <summary>Fire magic lights (or feeds) the campfire.</summary>
        public void Light() { if (!lit) Ignite(); EchoStory.Fire("fire_lit"); }
        void Ignite() { lit = true; if (torch) torch.SetActive(true); flame.Play(); smoke.Play(); EchoFx.Burst(transform.position + Vector3.up * 0.4f, new Color(1f, 0.7f, 0.3f, 0.9f), 12, 1.5f, 0.35f, 0.5f, -0.2f, 1f); }
    }
}
